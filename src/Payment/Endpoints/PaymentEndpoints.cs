using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;
using RailBook.BuildingBlocks.Auth;
using RailBook.BuildingBlocks.Errors;
using RailBook.Payment.Gateway;
using RailBook.Payment.Payments;

namespace RailBook.Payment.Endpoints;

public sealed record StartPaymentRequest(string Pnr);

/// <summary>Everything Razorpay Checkout needs in the browser. The key id is public by design.</summary>
public sealed record RazorpayCheckoutInfo(string KeyId, string OrderId, long Amount, string Currency, string Name, string Email);

public sealed record PaymentResponse(Guid Id, string Pnr, decimal Amount, decimal RefundedAmount, string Currency, string Status, string Provider, string? CheckoutUrl, RazorpayCheckoutInfo? Razorpay, string? FailureReason, DateTimeOffset CreatedAt, DateTimeOffset? PaidAt, DateTimeOffset? RefundedAt)
{
    public static PaymentResponse Of(Data.Payment p, PaymentProvider provider)
    {
        var open = p.Status == Data.PaymentStatus.Created;
        return new(
            p.Id, p.Pnr, p.Amount, p.RefundedAmount, p.Currency, p.Status, provider.Name,
            open && !provider.IsRazorpay ? $"/pay/{p.GatewayOrderId}" : null,
            open && provider.IsRazorpay
                ? new RazorpayCheckoutInfo(provider.PublicKey!, p.GatewayOrderId, RazorpayGateway.ToPaise(p.Amount), provider.Currency, p.ContactName, p.ContactEmail)
                : null,
            p.FailureReason, p.CreatedAt, p.PaidAt, p.RefundedAt);
    }
}

public static class PaymentEndpoints
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static IEndpointRouteBuilder MapPaymentEndpoints(this IEndpointRouteBuilder app)
    {
        var payments = app.MapGroup("/api/payments").WithTags("Payments");
        payments.MapPost("/", Start).RequireAuthorization();
        payments.MapGet("/{id:guid}", Get).RequireAuthorization();
        payments.MapPost("/webhook", Webhook).AllowAnonymous();
        payments.MapPost("/{id:guid}/razorpay/verify", VerifyRazorpay).RequireAuthorization();
        payments.MapPost("/razorpay/webhook", RazorpayWebhook).AllowAnonymous();
        return app;
    }

    private static async Task<IResult> Start(StartPaymentRequest request, PaymentService payments, PaymentProvider provider, HttpContext http, CancellationToken ct)
    {
        if (request.Pnr is not { Length: 10 } || !request.Pnr.All(char.IsAsciiDigit))
        {
            throw AppException.Validation("invalid_pnr", "A PNR is 10 digits.");
        }
        var payment = await payments.StartAsync(http.User.UserId(), request.Pnr, ct);
        return Results.Ok(PaymentResponse.Of(payment, provider));
    }

    private static async Task<IResult> Get(Guid id, PaymentService payments, PaymentProvider provider, HttpContext http, CancellationToken ct) =>
        Results.Ok(PaymentResponse.Of(await payments.GetAsync(id, http.User.UserId(), ct), provider));

    /// <summary>Razorpay Checkout's success handler result, checked server-side before anything is trusted.</summary>
    private static async Task<IResult> VerifyRazorpay(Guid id, RazorpayVerifyRequest request, PaymentProvider provider, IServiceProvider services, HttpContext http, CancellationToken ct)
    {
        if (!provider.IsRazorpay)
        {
            throw AppException.NotFound("provider_disabled", "Razorpay is not enabled.");
        }
        var payment = await services.GetRequiredService<RazorpayCheckout>().VerifyAsync(id, http.User.UserId(), request, ct);
        return Results.Ok(PaymentResponse.Of(payment, provider));
    }

    /// <summary>Razorpay dashboard webhook (payment.captured / payment.failed / order.paid).</summary>
    private static async Task<IResult> RazorpayWebhook(HttpRequest request, PaymentProvider provider, IServiceProvider services, IOptions<RazorpayOptions> options, CancellationToken ct)
    {
        using var reader = new StreamReader(request.Body, Encoding.UTF8);
        var body = await reader.ReadToEndAsync(ct);
        if (!provider.IsRazorpay || !RazorpaySignature.IsValidWebhook(body, request.Headers[RazorpaySignature.WebhookHeader].ToString(), options.Value.WebhookSecret))
        {
            throw AppException.Unauthorized("invalid_signature", "Webhook signature is missing or invalid.");
        }
        await services.GetRequiredService<RazorpayCheckout>().ApplyWebhookAsync(body, ct);
        return Results.Ok();
    }

    /// <summary>
    /// Provider callback. The raw body is verified against the signature
    /// before it is parsed, so nothing unauthenticated reaches the domain.
    /// </summary>
    private static async Task<IResult> Webhook(HttpRequest request, PaymentService payments, IOptions<GatewayOptions> options, TimeProvider clock, CancellationToken ct)
    {
        using var reader = new StreamReader(request.Body, Encoding.UTF8);
        var body = await reader.ReadToEndAsync(ct);
        var signature = request.Headers[WebhookSignature.Header].ToString();
        if (!WebhookSignature.IsValid(signature, options.Value.WebhookSecret, body, clock.GetUtcNow(), TimeSpan.FromSeconds(options.Value.WebhookToleranceSeconds)))
        {
            throw AppException.Unauthorized("invalid_signature", "Webhook signature is missing, invalid or too old.");
        }

        var webhook = JsonSerializer.Deserialize<WebhookEvent>(body, Json)
            ?? throw AppException.Validation("invalid_body", "Empty webhook body.");
        await payments.ApplyWebhookAsync(webhook, ct);
        return Results.Ok();
    }
}
