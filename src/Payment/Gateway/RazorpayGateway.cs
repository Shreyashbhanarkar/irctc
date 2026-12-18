using System.Globalization;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Options;

namespace RailBook.Payment.Gateway;

public sealed class RazorpayOptions
{
    public const string Section = "PaymentGateway:Razorpay";

    /// <summary>Public key id (rzp_test_… / rzp_live_…); the browser needs it to open Checkout.</summary>
    public string KeyId { get; set; } = "";

    /// <summary>API secret: signs Checkout results and authenticates API calls. Never leaves the server.</summary>
    public string KeySecret { get; set; } = "";

    /// <summary>Secret set on the Razorpay dashboard webhook. Optional: without it the webhook route rejects everything.</summary>
    public string WebhookSecret { get; set; } = "";

    public string Currency { get; set; } = "INR";

    public string ApiBaseUrl { get; set; } = "https://api.razorpay.com/";

    public bool IsConfigured => !string.IsNullOrWhiteSpace(KeyId) && !string.IsNullOrWhiteSpace(KeySecret);
}

/// <summary>A Razorpay payment as its API reports it (amounts in paise).</summary>
public sealed record RazorpayPayment(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("order_id")] string? OrderId,
    [property: JsonPropertyName("amount")] long Amount,
    [property: JsonPropertyName("currency")] string Currency,
    [property: JsonPropertyName("status")] string Status,
    [property: JsonPropertyName("method")] string? Method,
    [property: JsonPropertyName("error_description")] string? ErrorDescription);

/// <summary>
/// Razorpay Orders + Checkout. RailBook creates an order server-side, the
/// browser pays it in Razorpay's own Checkout, and the result is trusted only
/// after its signature checks out and the payment is re-read from Razorpay.
/// </summary>
public sealed class RazorpayGateway(HttpClient http, IOptions<RazorpayOptions> options) : IPaymentGateway
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<GatewayOrder> CreateOrderAsync(decimal amount, string reference, string returnUrl, CancellationToken ct)
    {
        var body = new { amount = ToPaise(amount), currency = options.Value.Currency, receipt = reference, notes = new { pnr = reference } };
        using var response = await http.PostAsJsonAsync("v1/orders", body, Json, ct);
        var order = await ReadAsync<OrderResponse>(response, ct);
        return new GatewayOrder(order.Id, returnUrl);
    }

    public async Task<RazorpayPayment> GetPaymentAsync(string paymentId, CancellationToken ct)
    {
        using var response = await http.GetAsync(new Uri($"v1/payments/{Uri.EscapeDataString(paymentId)}", UriKind.Relative), ct);
        return await ReadAsync<RazorpayPayment>(response, ct);
    }

    /// <summary>Captures an authorised payment (accounts without auto-capture).</summary>
    public async Task<RazorpayPayment> CaptureAsync(string paymentId, long amountPaise, CancellationToken ct)
    {
        var body = new { amount = amountPaise, currency = options.Value.Currency };
        using var response = await http.PostAsJsonAsync($"v1/payments/{Uri.EscapeDataString(paymentId)}/capture", body, Json, ct);
        return await ReadAsync<RazorpayPayment>(response, ct);
    }

    public async Task<string> RefundAsync(string transactionId, decimal amount, string idempotencyKey, CancellationToken ct)
    {
        // The caller locks the payment and records the refund under the key in one
        // transaction; the key also travels in notes for reconciliation.
        var body = new { amount = ToPaise(amount), speed = "normal", notes = new { key = idempotencyKey } };
        using var response = await http.PostAsJsonAsync($"v1/payments/{Uri.EscapeDataString(transactionId)}/refund", body, Json, ct);
        return (await ReadAsync<RefundResponse>(response, ct)).Id;
    }

    public static long ToPaise(decimal amount) => (long)decimal.Round(amount * 100m, 0, MidpointRounding.AwayFromZero);

    public static decimal FromPaise(long paise) => paise / 100m;

    /// <summary>Basic auth with key id and secret, as every Razorpay API call needs.</summary>
    public static void Configure(HttpClient client, RazorpayOptions options)
    {
        client.BaseAddress = new Uri(options.ApiBaseUrl);
        var token = Convert.ToBase64String(Encoding.ASCII.GetBytes($"{options.KeyId}:{options.KeySecret}"));
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Basic", token);
        client.Timeout = TimeSpan.FromSeconds(15);
    }

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response, CancellationToken ct)
    {
        if (!response.IsSuccessStatusCode)
        {
            var error = await response.Content.ReadAsStringAsync(ct);
            throw new RazorpayException((int)response.StatusCode, error);
        }
        return await response.Content.ReadFromJsonAsync<T>(Json, ct)
            ?? throw new RazorpayException((int)response.StatusCode, "Empty response from Razorpay.");
    }

    private sealed record OrderResponse([property: JsonPropertyName("id")] string Id);

    private sealed record RefundResponse([property: JsonPropertyName("id")] string Id);
}

public sealed class RazorpayException(int status, string body)
    : Exception(string.Create(CultureInfo.InvariantCulture, $"Razorpay API returned {status}: {body}"))
{
    public int Status { get; } = status;
}

/// <summary>Razorpay's signatures: hex HMAC-SHA256 with the key secret (Checkout) or webhook secret (webhooks).</summary>
public static class RazorpaySignature
{
    public const string WebhookHeader = "X-Razorpay-Signature";

    /// <summary>Checkout success handler: HMAC(order_id + "|" + payment_id, key_secret).</summary>
    public static bool IsValidCheckout(string orderId, string paymentId, string signature, string keySecret) =>
        Matches($"{orderId}|{paymentId}", signature, keySecret);

    /// <summary>Webhook: HMAC(raw body, webhook_secret).</summary>
    public static bool IsValidWebhook(string body, string? signature, string webhookSecret) =>
        !string.IsNullOrEmpty(webhookSecret) && Matches(body, signature, webhookSecret);

    public static string Compute(string payload, string secret) =>
        Convert.ToHexStringLower(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes(payload)));

    private static bool Matches(string payload, string? signature, string secret)
    {
        if (string.IsNullOrEmpty(signature) || string.IsNullOrEmpty(secret))
        {
            return false;
        }
        var expected = Encoding.ASCII.GetBytes(Compute(payload, secret));
        return CryptographicOperations.FixedTimeEquals(expected, Encoding.ASCII.GetBytes(signature.ToLowerInvariant()));
    }
}
