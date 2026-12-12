using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using MassTransit;
using Microsoft.EntityFrameworkCore;
using RailBook.Messaging.Contracts;
using RailBook.Payment.Gateway;
using RailBook.Payment.Payments;

namespace RailBook.Payment.Tests;

public sealed class PaymentApiTests(PaymentApiFactory factory) : IClassFixture<PaymentApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static readonly JsonSerializerOptions WebJson = new(JsonSerializerDefaults.Web);

    private static int _pnrSeed = Random.Shared.Next(1_000_000, 9_000_000);

    private BookingSummary Held(Guid userId, decimal fare = 1180m, string status = "PENDING_PAYMENT", TimeSpan? holdLeft = null)
    {
        var pnr = $"9{Interlocked.Increment(ref _pnrSeed):D9}"[..10];
        return factory.Bookings.Add(new BookingSummary(Guid.CreateVersion7(), pnr, userId, status, fare,
            factory.Clock.GetUtcNow() + (holdLeft ?? TimeSpan.FromMinutes(10)), "Asha Verma", "asha@example.com"));
    }

    private static async Task<JsonElement> Json(HttpResponseMessage response) =>
        await response.Content.ReadFromJsonAsync<JsonElement>(Ct);

    private static async Task<string?> Code(HttpResponseMessage response) =>
        (await Json(response)).TryGetProperty("code", out var c) ? c.GetString() : null;

    private static async Task<JsonElement> Start(HttpClient client, string pnr)
    {
        using var response = await client.PostAsJsonAsync("/api/payments", new { pnr }, Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await Json(response);
    }

    private static string OrderId(JsonElement payment) => payment.GetProperty("checkoutUrl").GetString()!["/pay/".Length..];

    private async Task<HttpResponseMessage> PayAtGateway(string orderId, string outcome)
    {
        using var anonymous = factory.CreateClient();
        return await anonymous.PostAsJsonAsync($"/api/mock-gateway/orders/{orderId}/pay", new { outcome, method = "upi" }, Ct);
    }

    private static async Task WaitUntil(Func<bool> condition)
    {
        for (var i = 0; i < 100 && !condition(); i++)
        {
            await Task.Delay(100, Ct);
        }
        Assert.True(condition());
    }

    [Fact]
    public async Task Starting_payment_opens_one_order_and_asking_again_resumes_it()
    {
        var userId = Guid.CreateVersion7();
        var booking = Held(userId);
        using var client = factory.ClientFor(userId);

        var first = await Start(client, booking.Pnr);
        var again = await Start(client, booking.Pnr);

        Assert.Equal("CREATED", first.GetProperty("status").GetString());
        Assert.Equal(1180m, first.GetProperty("amount").GetDecimal());
        Assert.Equal(first.GetProperty("id").GetGuid(), again.GetProperty("id").GetGuid());

        using var anonymous = factory.CreateClient();
        var order = await anonymous.GetFromJsonAsync<JsonElement>($"/api/mock-gateway/orders/{OrderId(first)}", Ct);
        Assert.Equal(booking.Pnr, order.GetProperty("reference").GetString());
        Assert.Equal($"/bookings/{booking.Pnr}?payment={first.GetProperty("id").GetGuid()}", order.GetProperty("returnUrl").GetString());
    }

    [Fact]
    public async Task Only_your_own_held_booking_can_be_paid_for()
    {
        var owner = Guid.CreateVersion7();
        using var client = factory.ClientFor(owner);
        using var stranger = factory.ClientFor(Guid.CreateVersion7());

        using var notYours = await stranger.PostAsJsonAsync("/api/payments", new { pnr = Held(owner).Pnr }, Ct);
        Assert.Equal(HttpStatusCode.NotFound, notYours.StatusCode);

        using var confirmed = await client.PostAsJsonAsync("/api/payments", new { pnr = Held(owner, status: "CONFIRMED").Pnr }, Ct);
        Assert.Equal(HttpStatusCode.Conflict, confirmed.StatusCode);
        Assert.Equal("not_payable", await Code(confirmed));

        using var expired = await client.PostAsJsonAsync("/api/payments", new { pnr = Held(owner, holdLeft: TimeSpan.FromSeconds(-1)).Pnr }, Ct);
        Assert.Equal(HttpStatusCode.Conflict, expired.StatusCode);
        Assert.Equal("hold_expired", await Code(expired));

        using var badPnr = await client.PostAsJsonAsync("/api/payments", new { pnr = "12AB" }, Ct);
        Assert.Equal(HttpStatusCode.BadRequest, badPnr.StatusCode);

        using var anonymous = factory.CreateClient();
        using var noToken = await anonymous.PostAsJsonAsync("/api/payments", new { pnr = Held(owner).Pnr }, Ct);
        Assert.Equal(HttpStatusCode.Unauthorized, noToken.StatusCode);
    }

    [Fact]
    public async Task A_captured_payment_is_published_once_and_cannot_be_started_again()
    {
        var events = await factory.EventsAsync();
        var userId = Guid.CreateVersion7();
        var booking = Held(userId);
        using var client = factory.ClientFor(userId);
        var payment = await Start(client, booking.Pnr);
        var id = payment.GetProperty("id").GetGuid();

        using var paid = await PayAtGateway(OrderId(payment), "success");
        Assert.Equal(HttpStatusCode.OK, paid.StatusCode);
        Assert.Equal($"/bookings/{booking.Pnr}?payment={id}", (await Json(paid)).GetProperty("returnUrl").GetString());

        await WaitUntil(() => events.Succeeded.Any(e => e.PaymentId == id));
        var succeeded = events.Succeeded.Single(e => e.PaymentId == id);
        Assert.Equal(booking.Id, succeeded.BookingId);
        Assert.Equal(1180m, succeeded.Amount);
        Assert.StartsWith("pay_", succeeded.TransactionId, StringComparison.Ordinal);

        var status = await client.GetFromJsonAsync<JsonElement>($"/api/payments/{id}", Ct);
        Assert.Equal("SUCCEEDED", status.GetProperty("status").GetString());
        Assert.Equal(JsonValueKind.Null, status.GetProperty("checkoutUrl").ValueKind);

        using var twice = await PayAtGateway(OrderId(payment), "success");
        Assert.Equal(HttpStatusCode.Conflict, twice.StatusCode);
        using var restart = await client.PostAsJsonAsync("/api/payments", new { pnr = booking.Pnr }, Ct);
        Assert.Equal("already_paid", await Code(restart));
    }

    [Fact]
    public async Task A_declined_payment_can_be_retried_with_a_new_order()
    {
        var userId = Guid.CreateVersion7();
        var booking = Held(userId);
        using var client = factory.ClientFor(userId);
        var first = await Start(client, booking.Pnr);

        using var declined = await PayAtGateway(OrderId(first), "failure");
        Assert.Equal(HttpStatusCode.OK, declined.StatusCode);

        var status = await client.GetFromJsonAsync<JsonElement>($"/api/payments/{first.GetProperty("id").GetGuid()}", Ct);
        Assert.Equal("FAILED", status.GetProperty("status").GetString());
        Assert.False(string.IsNullOrEmpty(status.GetProperty("failureReason").GetString()));

        var retry = await Start(client, booking.Pnr);
        Assert.NotEqual(first.GetProperty("id").GetGuid(), retry.GetProperty("id").GetGuid());
        Assert.NotEqual(OrderId(first), OrderId(retry));
    }

    [Fact]
    public async Task Webhooks_must_be_signed_and_replays_change_nothing()
    {
        var events = await factory.EventsAsync();
        var userId = Guid.CreateVersion7();
        var booking = Held(userId);
        using var client = factory.ClientFor(userId);
        var payment = await Start(client, booking.Pnr);
        var id = payment.GetProperty("id").GetGuid();

        var body = JsonSerializer.Serialize(
            new WebhookEvent(WebhookEvent.Captured, OrderId(payment), "pay_forged", 1180m, "upi", null, factory.Clock.GetUtcNow()),
            WebJson);

        using var anonymous = factory.CreateClient();
        async Task<HttpResponseMessage> Send(string signature)
        {
            using var content = new StringContent(body, System.Text.Encoding.UTF8, "application/json");
            using var request = new HttpRequestMessage(HttpMethod.Post, "/api/payments/webhook") { Content = content };
            request.Headers.Add(WebhookSignature.Header, signature);
            return await anonymous.SendAsync(request, Ct);
        }

        using var forged = await Send(WebhookSignature.Create("wrong-secret", factory.Clock.GetUtcNow(), body));
        Assert.Equal(HttpStatusCode.Unauthorized, forged.StatusCode);
        Assert.Equal("CREATED", (await client.GetFromJsonAsync<JsonElement>($"/api/payments/{id}", Ct)).GetProperty("status").GetString());

        var signature = WebhookSignature.Create(PaymentApiFactory.WebhookSecret, factory.Clock.GetUtcNow(), body);
        using var genuine = await Send(signature);
        using var replay = await Send(signature);
        Assert.Equal(HttpStatusCode.OK, genuine.StatusCode);
        Assert.Equal(HttpStatusCode.OK, replay.StatusCode);

        await WaitUntil(() => events.Succeeded.Any(e => e.PaymentId == id));
        await Task.Delay(TimeSpan.FromSeconds(2), Ct);
        Assert.Single(events.Succeeded, e => e.PaymentId == id);
    }

    [Fact]
    public async Task A_payment_booking_could_not_use_is_refunded_once()
    {
        var events = await factory.EventsAsync();
        var userId = Guid.CreateVersion7();
        var booking = Held(userId);
        using var client = factory.ClientFor(userId);
        var payment = await Start(client, booking.Pnr);
        var id = payment.GetProperty("id").GetGuid();
        using var paid = await PayAtGateway(OrderId(payment), "success");
        await WaitUntil(() => events.Succeeded.Any(e => e.PaymentId == id));

        var rejected = new BookingPaymentRejected(id, booking.Id, booking.Pnr, "The hold had ended.");
        await factory.Harness.Bus.Publish(rejected, Ct);
        await factory.Harness.Bus.Publish(rejected, Ct);

        await WaitUntil(() => events.Refunded.Any(e => e.PaymentId == id));
        await Task.Delay(TimeSpan.FromSeconds(2), Ct);
        var refund = Assert.Single(events.Refunded, e => e.PaymentId == id);
        Assert.Equal(1180m, refund.Amount);
        Assert.Equal("asha@example.com", refund.ContactEmail);
        Assert.StartsWith("rfnd_", refund.RefundId, StringComparison.Ordinal);
        Assert.Null(refund.CancellationId);

        var status = await client.GetFromJsonAsync<JsonElement>($"/api/payments/{id}", Ct);
        Assert.Equal("REFUNDED", status.GetProperty("status").GetString());

        await using var db = factory.NewDb();
        var order = await db.MockGatewayOrders.SingleAsync(o => o.Id == OrderId(payment), Ct);
        Assert.Equal(MockOrderStatus.Refunded, order.Status);
    }

    [Fact]
    public async Task Cancellations_refund_part_of_a_payment_once_each_and_never_more_than_was_paid()
    {
        var events = await factory.EventsAsync();
        var userId = Guid.CreateVersion7();
        var booking = Held(userId);
        using var client = factory.ClientFor(userId);
        var payment = await Start(client, booking.Pnr);
        var id = payment.GetProperty("id").GetGuid();
        using var paid = await PayAtGateway(OrderId(payment), "success");
        await WaitUntil(() => events.Succeeded.Any(e => e.PaymentId == id));

        BookingCancelled Cancelled(decimal refund) => new(
            Guid.CreateVersion7(), booking.Id, booking.Pnr, id, refund, 120m, "Cancelled by the customer.", false, [1],
            "Asha Verma", "asha@example.com", "12345", "Test Express", new DateTime(2027, 1, 1, 6, 0, 0));

        var first = Cancelled(470m);
        await factory.Harness.Bus.Publish(first, Ct);
        await factory.Harness.Bus.Publish(first, Ct); // redelivered
        await WaitUntil(() => events.Refunded.Any(e => e.CancellationId == first.CancellationId));

        var partly = await client.GetFromJsonAsync<JsonElement>($"/api/payments/{id}", Ct);
        Assert.Equal("PARTIALLY_REFUNDED", partly.GetProperty("status").GetString());
        Assert.Equal(470m, partly.GetProperty("refundedAmount").GetDecimal());

        // A later cancellation asking for more than is left gets only what is left.
        var second = Cancelled(1000m);
        await factory.Harness.Bus.Publish(second, Ct);
        await WaitUntil(() => events.Refunded.Any(e => e.CancellationId == second.CancellationId));
        await Task.Delay(TimeSpan.FromSeconds(1), Ct);

        Assert.Single(events.Refunded, e => e.CancellationId == first.CancellationId);
        Assert.Equal(710m, events.Refunded.Single(e => e.CancellationId == second.CancellationId).Amount);
        var full = await client.GetFromJsonAsync<JsonElement>($"/api/payments/{id}", Ct);
        Assert.Equal("REFUNDED", full.GetProperty("status").GetString());
        Assert.Equal(1180m, full.GetProperty("refundedAmount").GetDecimal());

        await using var db = factory.NewDb();
        Assert.Equal(2, await db.Refunds.CountAsync(r => r.PaymentId == id, Ct));
        var order = await db.MockGatewayOrders.SingleAsync(o => o.Id == OrderId(payment), Ct);
        Assert.Equal(1180m, order.RefundedAmount);
    }

    [Fact]
    public async Task A_cancellation_with_nothing_to_refund_leaves_the_payment_alone()
    {
        var events = await factory.EventsAsync();
        var userId = Guid.CreateVersion7();
        var booking = Held(userId);
        using var client = factory.ClientFor(userId);
        var payment = await Start(client, booking.Pnr);
        var id = payment.GetProperty("id").GetGuid();
        using var paid = await PayAtGateway(OrderId(payment), "success");
        await WaitUntil(() => events.Succeeded.Any(e => e.PaymentId == id));

        await factory.Harness.Bus.Publish(new BookingCancelled(
            Guid.CreateVersion7(), booking.Id, booking.Pnr, id, 0m, 1180m, "Tatkal: no refund.", true, [1],
            "Asha Verma", "asha@example.com", "12345", "Test Express", new DateTime(2027, 1, 1, 6, 0, 0)), Ct);
        await Task.Delay(TimeSpan.FromSeconds(2), Ct);

        Assert.DoesNotContain(events.Refunded, e => e.PaymentId == id);
        Assert.Equal("SUCCEEDED", (await client.GetFromJsonAsync<JsonElement>($"/api/payments/{id}", Ct)).GetProperty("status").GetString());
    }
}
