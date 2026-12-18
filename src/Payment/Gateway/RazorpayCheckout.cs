using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using RailBook.BuildingBlocks.Errors;
using RailBook.Payment.Data;
using RailBook.Payment.Payments;

namespace RailBook.Payment.Gateway;

/// <summary>What the browser posts back from Razorpay Checkout's success handler.</summary>
public sealed record RazorpayVerifyRequest(string RazorpayOrderId, string RazorpayPaymentId, string RazorpaySignature);

/// <summary>
/// Turns Razorpay results (Checkout callbacks and webhooks) into the same
/// <see cref="WebhookEvent"/> the rest of the service already handles, so
/// capture, idempotency and the PaymentSucceeded event stay in one place.
/// </summary>
public sealed class RazorpayCheckout(
    PaymentDb db,
    RazorpayGateway razorpay,
    PaymentService payments,
    IOptions<RazorpayOptions> options,
    TimeProvider clock)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>
    /// Checkout reported success. The signature proves the ids came from
    /// Razorpay; the payment is then re-read from Razorpay (and captured if
    /// only authorised) so amount and status come from the source of truth.
    /// </summary>
    public async Task<Data.Payment> VerifyAsync(Guid paymentId, Guid userId, RazorpayVerifyRequest request, CancellationToken ct)
    {
        var payment = await db.Payments.AsNoTracking().FirstOrDefaultAsync(p => p.Id == paymentId && p.UserId == userId, ct)
            ?? throw AppException.NotFound("payment_not_found", "No such payment.");

        if (request.RazorpayOrderId != payment.GatewayOrderId
            || !RazorpaySignature.IsValidCheckout(request.RazorpayOrderId, request.RazorpayPaymentId, request.RazorpaySignature, options.Value.KeySecret))
        {
            throw AppException.Validation("invalid_signature", "The payment confirmation could not be verified.");
        }

        var remote = await razorpay.GetPaymentAsync(request.RazorpayPaymentId, ct);
        if (remote.OrderId != payment.GatewayOrderId)
        {
            throw AppException.Validation("order_mismatch", "This payment belongs to a different order.");
        }
        if (remote.Status == "authorized")
        {
            remote = await razorpay.CaptureAsync(remote.Id, remote.Amount, ct);
        }

        await ApplyAsync(remote, ct);
        return await db.Payments.AsNoTracking().FirstAsync(p => p.Id == paymentId, ct);
    }

    /// <summary>Applies a verified Razorpay webhook. Events for orders RailBook doesn't know are acknowledged and ignored.</summary>
    public async Task ApplyWebhookAsync(string body, CancellationToken ct)
    {
        var envelope = JsonSerializer.Deserialize<Envelope>(body, Json);
        var entity = envelope?.Payload?.Payment?.Entity;
        if (entity?.OrderId is null || envelope!.Event is not ("payment.captured" or "payment.failed" or "order.paid"))
        {
            return;
        }
        if (!await db.Payments.AnyAsync(p => p.GatewayOrderId == entity.OrderId, ct))
        {
            return;
        }
        await ApplyAsync(entity, ct);
    }

    private Task ApplyAsync(RazorpayPayment remote, CancellationToken ct) => remote.Status switch
    {
        "captured" => payments.ApplyWebhookAsync(new WebhookEvent(
            WebhookEvent.Captured, remote.OrderId!, remote.Id, RazorpayGateway.FromPaise(remote.Amount), remote.Method, null, clock.GetUtcNow()), ct),
        "failed" => payments.ApplyWebhookAsync(new WebhookEvent(
            WebhookEvent.Failed, remote.OrderId!, null, RazorpayGateway.FromPaise(remote.Amount), remote.Method,
            remote.ErrorDescription ?? "Payment failed at Razorpay.", clock.GetUtcNow()), ct),
        _ => throw AppException.Conflict("payment_pending", $"Razorpay reports this payment as '{remote.Status}'. Please try again shortly."),
    };

    private sealed record Envelope(
        [property: JsonPropertyName("event")] string Event,
        [property: JsonPropertyName("payload")] EnvelopePayload? Payload);

    private sealed record EnvelopePayload([property: JsonPropertyName("payment")] EntityWrapper? Payment);

    private sealed record EntityWrapper([property: JsonPropertyName("entity")] RazorpayPayment? Entity);
}

/// <summary>Which provider is live, and what the browser needs to open its checkout.</summary>
public sealed record PaymentProvider(string Name, string? PublicKey, string Currency)
{
    public const string Mock = "mock";
    public const string Razorpay = "razorpay";

    public bool IsRazorpay => Name == Razorpay;
}
