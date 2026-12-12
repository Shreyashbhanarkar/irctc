using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;
using RailBook.BuildingBlocks.Auth;
using RailBook.BuildingBlocks.Errors;
using RailBook.Payment.Gateway;
using RailBook.Payment.Payments;

namespace RailBook.Payment.Endpoints;

public sealed record StartPaymentRequest(string Pnr);

public sealed record PaymentResponse(Guid Id, string Pnr, decimal Amount, decimal RefundedAmount, string Currency, string Status, string? CheckoutUrl, string? FailureReason, DateTimeOffset CreatedAt, DateTimeOffset? PaidAt, DateTimeOffset? RefundedAt)
{
    public static PaymentResponse Of(Data.Payment p) => new(
        p.Id, p.Pnr, p.Amount, p.RefundedAmount, p.Currency, p.Status,
        p.Status == Data.PaymentStatus.Created ? $"/pay/{p.GatewayOrderId}" : null,
        p.FailureReason, p.CreatedAt, p.PaidAt, p.RefundedAt);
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
        return app;
    }

    private static async Task<IResult> Start(StartPaymentRequest request, PaymentService payments, HttpContext http, CancellationToken ct)
    {
        if (request.Pnr is not { Length: 10 } || !request.Pnr.All(char.IsAsciiDigit))
        {
            throw AppException.Validation("invalid_pnr", "A PNR is 10 digits.");
        }
        var payment = await payments.StartAsync(http.User.UserId(), request.Pnr, ct);
        return Results.Ok(PaymentResponse.Of(payment));
    }

    private static async Task<IResult> Get(Guid id, PaymentService payments, HttpContext http, CancellationToken ct) =>
        Results.Ok(PaymentResponse.Of(await payments.GetAsync(id, http.User.UserId(), ct)));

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
