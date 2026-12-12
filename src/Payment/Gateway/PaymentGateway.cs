using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace RailBook.Payment.Gateway;

public sealed class GatewayOptions
{
    public const string Section = "PaymentGateway";

    /// <summary>Only "mock" exists today; a real provider plugs in behind <see cref="IPaymentGateway"/>.</summary>
    public string Provider { get; set; } = "mock";

    /// <summary>Shared secret for webhook signatures. Must come from a secret store outside local development.</summary>
    public string WebhookSecret { get; set; } = "";

    /// <summary>Where the (mock) provider delivers webhooks.</summary>
    public string WebhookUrl { get; set; } = "";

    /// <summary>Webhooks older than this are rejected, which stops captured requests being replayed later.</summary>
    public int WebhookToleranceSeconds { get; set; } = 300;
}

public sealed record GatewayOrder(string OrderId, string CheckoutUrl);

/// <summary>What the payment service needs from a provider.</summary>
public interface IPaymentGateway
{
    Task<GatewayOrder> CreateOrderAsync(decimal amount, string reference, string returnUrl, CancellationToken ct);

    /// <summary>
    /// Gives back <paramref name="amount"/> (all or part) of a captured payment.
    /// <paramref name="idempotencyKey"/> is sent to the provider so a retried
    /// call cannot refund twice.
    /// </summary>
    /// <returns>The provider's refund id.</returns>
    Task<string> RefundAsync(string transactionId, decimal amount, string idempotencyKey, CancellationToken ct);
}

/// <summary>Body of a provider webhook.</summary>
public sealed record WebhookEvent(string Event, string OrderId, string? TransactionId, decimal Amount, string? Method, string? FailureReason, DateTimeOffset OccurredAt)
{
    public const string Captured = "payment.captured";
    public const string Failed = "payment.failed";
}

/// <summary>
/// <c>X-RailPay-Signature: t=&lt;unix seconds&gt;,v1=&lt;hex HMAC-SHA256(secret, "t.body")&gt;</c>,
/// the same shape Stripe and Razorpay use: the timestamp is signed too, so an
/// old webhook cannot be replayed with a fresh timestamp.
/// </summary>
public static class WebhookSignature
{
    public const string Header = "X-RailPay-Signature";

    public static string Create(string secret, DateTimeOffset timestamp, string body)
    {
        var t = timestamp.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
        return $"t={t},v1={Compute(secret, t, body)}";
    }

    public static bool IsValid(string? header, string secret, string body, DateTimeOffset now, TimeSpan tolerance)
    {
        if (string.IsNullOrEmpty(header) || string.IsNullOrEmpty(secret))
        {
            return false;
        }

        string? t = null, v1 = null;
        foreach (var part in header.Split(','))
        {
            var kv = part.Split('=', 2);
            if (kv.Length != 2) continue;
            if (kv[0] == "t") t = kv[1];
            if (kv[0] == "v1") v1 = kv[1];
        }
        if (t is null || v1 is null || !long.TryParse(t, NumberStyles.None, CultureInfo.InvariantCulture, out var seconds))
        {
            return false;
        }
        if ((now - DateTimeOffset.FromUnixTimeSeconds(seconds)).Duration() > tolerance)
        {
            return false;
        }

        var expected = Encoding.ASCII.GetBytes(Compute(secret, t, body));
        return CryptographicOperations.FixedTimeEquals(expected, Encoding.ASCII.GetBytes(v1));
    }

    private static string Compute(string secret, string timestamp, string body) =>
        Convert.ToHexStringLower(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes($"{timestamp}.{body}")));
}
