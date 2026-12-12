using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using RailBook.BuildingBlocks.Errors;
using RailBook.Payment.Data;

namespace RailBook.Payment.Gateway;

public static class MockOrderStatus
{
    public const string Created = "created";
    public const string Paid = "paid";
    public const string Failed = "failed";
    public const string PartiallyRefunded = "partially_refunded";
    public const string Refunded = "refunded";
}

/// <summary>
/// In-process stand-in for a payment provider (think Razorpay test mode).
/// It owns its own orders, serves a hosted-checkout API for the browser, and
/// reports outcomes only through signed webhooks, exactly as a real provider
/// would, so the rest of the payment service cannot tell the difference.
/// </summary>
public sealed class MockPaymentGateway(PaymentDb db, TimeProvider clock) : IPaymentGateway
{
    public async Task<GatewayOrder> CreateOrderAsync(decimal amount, string reference, string returnUrl, CancellationToken ct)
    {
        var order = new MockGatewayOrder
        {
            Id = NewId("order"),
            Amount = amount,
            Reference = reference,
            ReturnUrl = returnUrl,
            Status = MockOrderStatus.Created,
            CreatedAt = clock.GetUtcNow(),
        };
        db.MockGatewayOrders.Add(order);
        await db.SaveChangesAsync(ct);
        return new GatewayOrder(order.Id, $"/pay/{order.Id}");
    }

    public async Task<string> RefundAsync(string transactionId, decimal amount, string idempotencyKey, CancellationToken ct)
    {
        // The caller holds a lock on its payment and records the refund under
        // idempotencyKey in the same transaction, so the mock needn't track keys.
        var order = await db.MockGatewayOrders.FirstOrDefaultAsync(o => o.TransactionId == transactionId, ct)
            ?? throw new InvalidOperationException($"Unknown transaction {transactionId}.");
        if (amount <= 0 || order.RefundedAmount + amount > order.Amount)
        {
            throw new InvalidOperationException($"Refund of {amount} exceeds what is left of {transactionId}.");
        }
        order.RefundedAmount += amount;
        order.Status = order.RefundedAmount == order.Amount ? MockOrderStatus.Refunded : MockOrderStatus.PartiallyRefunded;
        await db.SaveChangesAsync(ct);
        return NewId("rfnd");
    }

    internal static string NewId(string prefix) =>
        $"{prefix}_{Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(10))}";
}

/// <summary>Delivers webhooks to the payment service. Swapped out in tests.</summary>
public interface IWebhookSender
{
    Task SendAsync(string body, string signature, CancellationToken ct);
}

internal sealed class HttpWebhookSender(HttpClient http, IOptions<GatewayOptions> options) : IWebhookSender
{
    public async Task SendAsync(string body, string signature, CancellationToken ct)
    {
        using var content = new StringContent(body, Encoding.UTF8, new MediaTypeHeaderValue("application/json"));
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(options.Value.WebhookUrl)) { Content = content };
        request.Headers.Add(WebhookSignature.Header, signature);
        using var response = await http.SendAsync(request, ct);
        response.EnsureSuccessStatusCode();
    }
}

public sealed record MockPayRequest(string Outcome, string? Method);

public static class MockGatewayEndpoints
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly string[] Methods = ["upi", "card", "netbanking"];

    /// <summary>The provider's hosted-checkout API, called by the browser on /pay/{orderId}.</summary>
    public static IEndpointRouteBuilder MapMockGatewayEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/mock-gateway/orders").WithTags("Mock gateway");
        group.MapGet("/{orderId}", GetOrder);
        group.MapPost("/{orderId}/pay", Pay);
        return app;
    }

    private static async Task<IResult> GetOrder(string orderId, PaymentDb db, CancellationToken ct)
    {
        var order = await Find(db, orderId, ct);
        return Results.Ok(new { order.Id, order.Amount, Currency = "INR", order.Reference, order.Status, Merchant = "RailBook", order.ReturnUrl });
    }

    /// <summary>The customer completes (or fails) payment; the provider tells the merchant by webhook.</summary>
    private static async Task<IResult> Pay(
        string orderId,
        [FromBody] MockPayRequest request,
        PaymentDb db,
        IWebhookSender webhooks,
        IOptions<GatewayOptions> options,
        TimeProvider clock,
        CancellationToken ct)
    {
        var method = request.Method?.ToLowerInvariant() ?? "upi";
        if (request.Outcome is not ("success" or "failure") || !Methods.Contains(method))
        {
            throw AppException.Validation("invalid_outcome", "Outcome must be 'success' or 'failure', method one of upi, card, netbanking.");
        }

        var order = await Find(db, orderId, ct);
        if (order.Status != MockOrderStatus.Created)
        {
            throw AppException.Conflict("order_closed", "This order has already been paid or closed.");
        }

        var now = clock.GetUtcNow();
        var success = request.Outcome == "success";
        order.Status = success ? MockOrderStatus.Paid : MockOrderStatus.Failed;
        order.Method = method;
        order.CompletedAt = now;
        order.TransactionId = success ? MockPaymentGateway.NewId("pay") : null;
        await db.SaveChangesAsync(ct);

        var payload = new WebhookEvent(
            success ? WebhookEvent.Captured : WebhookEvent.Failed,
            order.Id,
            order.TransactionId,
            order.Amount,
            method,
            success ? null : "Payment declined by the bank (simulated).",
            now);
        var body = JsonSerializer.Serialize(payload, Json);
        await webhooks.SendAsync(body, WebhookSignature.Create(options.Value.WebhookSecret, now, body), ct);

        return Results.Ok(new { order.Status, order.ReturnUrl });
    }

    private static async Task<MockGatewayOrder> Find(PaymentDb db, string orderId, CancellationToken ct) =>
        await db.MockGatewayOrders.FirstOrDefaultAsync(o => o.Id == orderId, ct)
            ?? throw AppException.NotFound("order_not_found", "No such payment order.");
}
