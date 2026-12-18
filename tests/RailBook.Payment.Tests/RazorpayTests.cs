using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using RailBook.Payment.Gateway;
using RailBook.Payment.Payments;

namespace RailBook.Payment.Tests;

public sealed class RazorpaySignatureTests
{
    // Reference values computed independently (Python hmac/hashlib).
    [Fact]
    public void Checkout_signature_is_hmac_of_order_and_payment_ids() =>
        Assert.True(RazorpaySignature.IsValidCheckout("order_ABC", "pay_XYZ",
            "15656b40fea6f2159b578efa459e969de9f5e223fb8a08393e274ac578d9d005", "test_secret"));

    [Theory]
    [InlineData("order_ABD", "pay_XYZ", "test_secret")]
    [InlineData("order_ABC", "pay_XYZ", "other_secret")]
    [InlineData("order_ABC", "pay_XYA", "test_secret")]
    public void Checkout_signature_rejects_any_change(string order, string payment, string secret) =>
        Assert.False(RazorpaySignature.IsValidCheckout(order, payment,
            "15656b40fea6f2159b578efa459e969de9f5e223fb8a08393e274ac578d9d005", secret));

    [Fact]
    public void Webhook_signature_is_hmac_of_the_raw_body() =>
        Assert.True(RazorpaySignature.IsValidWebhook("""{"event":"payment.captured"}""",
            "016023acef0ec9b7de72e60947e71c4db59259047a0e7345b5f7b848cd84e0bf", "wh_secret"));

    [Theory]
    [InlineData(null, "wh_secret")]
    [InlineData("", "wh_secret")]
    [InlineData("016023acef0ec9b7de72e60947e71c4db59259047a0e7345b5f7b848cd84e0bf", "")]
    public void Webhook_without_signature_or_secret_is_rejected(string? signature, string secret) =>
        Assert.False(RazorpaySignature.IsValidWebhook("""{"event":"payment.captured"}""", signature, secret));

    [Theory]
    [InlineData("1180", 118000)]
    [InlineData("1180.5", 118050)]
    [InlineData("0.005", 1)]
    public void Amounts_convert_to_paise(string rupees, long paise) =>
        Assert.Equal(paise, RazorpayGateway.ToPaise(decimal.Parse(rupees, System.Globalization.CultureInfo.InvariantCulture)));
}

/// <summary>Payment service wired to Razorpay, with Razorpay's API faked at the HTTP boundary.</summary>
public sealed class RazorpayApiFactory : PaymentApiFactory
{
    public const string KeySecret = "rzp_test_secret";
    public const string RazorpayWebhookSecret = "rzp_webhook_secret";

    public FakeRazorpay Razorpay { get; } = new();

    protected override void ConfigureProvider(IWebHostBuilder builder)
    {
        builder.UseSetting("PaymentGateway:Provider", "auto");
        builder.UseSetting("PaymentGateway:Razorpay:KeyId", "rzp_test_key");
        builder.UseSetting("PaymentGateway:Razorpay:KeySecret", KeySecret);
        builder.UseSetting("PaymentGateway:Razorpay:WebhookSecret", RazorpayWebhookSecret);
    }

    protected override void ConfigureProvider(IServiceCollection services) =>
        services.AddHttpClient<RazorpayGateway>().ConfigurePrimaryHttpMessageHandler(() => Razorpay);
}

/// <summary>Just enough of api.razorpay.com: orders, payment lookup, capture and refunds.</summary>
public sealed class FakeRazorpay : HttpMessageHandler
{
    private int _seq;

    public ConcurrentDictionary<string, long> Orders { get; } = new();
    public ConcurrentDictionary<string, (string OrderId, long Amount, string Status)> Payments { get; } = new();
    public ConcurrentQueue<long> Refunds { get; } = new();

    /// <summary>The customer pays an order in Checkout; returns the payment id.</summary>
    public string Pay(string orderId, string status = "captured", long? amount = null)
    {
        var id = $"pay_{Interlocked.Increment(ref _seq):D6}";
        Payments[id] = (orderId, amount ?? Orders[orderId], status);
        return id;
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var path = request.RequestUri!.AbsolutePath;
        var body = request.Content is null ? default : JsonDocument.Parse(await request.Content.ReadAsStringAsync(cancellationToken)).RootElement;

        if (request.Method == HttpMethod.Post && path == "/v1/orders")
        {
            var id = $"order_{Interlocked.Increment(ref _seq):D6}";
            Orders[id] = body.GetProperty("amount").GetInt64();
            return Json(new { id, amount = Orders[id], currency = "INR", status = "created" });
        }

        var parts = path.Split('/', StringSplitOptions.RemoveEmptyEntries); // v1, payments, {id}, [action]
        if (parts is ["v1", "payments", var paymentId, ..] && Payments.TryGetValue(paymentId, out var p))
        {
            if (parts.Length == 4 && parts[3] == "capture")
            {
                p = Payments[paymentId] = (p.OrderId, p.Amount, "captured");
            }
            else if (parts.Length == 4 && parts[3] == "refund")
            {
                Refunds.Enqueue(body.GetProperty("amount").GetInt64());
                return Json(new { id = $"rfnd_{Interlocked.Increment(ref _seq):D6}" });
            }
            return Json(new { id = paymentId, order_id = p.OrderId, amount = p.Amount, currency = "INR", status = p.Status, method = "upi" });
        }

        return new HttpResponseMessage(HttpStatusCode.NotFound) { Content = new StringContent("""{"error":{"description":"not found"}}""") };
    }

    private static HttpResponseMessage Json(object value) =>
        new(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(value), Encoding.UTF8, "application/json") };
}

public sealed class RazorpayApiTests(RazorpayApiFactory factory) : IClassFixture<RazorpayApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static int _pnrSeed = Random.Shared.Next(1_000_000, 9_000_000);

    private BookingSummary Held(Guid userId, decimal fare = 1180m)
    {
        var pnr = $"8{Interlocked.Increment(ref _pnrSeed):D9}"[..10];
        return factory.Bookings.Add(new BookingSummary(Guid.CreateVersion7(), pnr, userId, "PENDING_PAYMENT", fare,
            factory.Clock.GetUtcNow() + TimeSpan.FromMinutes(10), "Asha Verma", "asha@example.com"));
    }

    private static async Task<JsonElement> Json(HttpResponseMessage response) =>
        await response.Content.ReadFromJsonAsync<JsonElement>(Ct);

    private async Task<(HttpClient Client, JsonElement Payment)> StartAsync(decimal fare = 1180m)
    {
        var userId = Guid.CreateVersion7();
        var client = factory.ClientFor(userId);
        using var response = await client.PostAsJsonAsync("/api/payments", new { pnr = Held(userId, fare).Pnr }, Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (client, await Json(response));
    }

    private static Task<HttpResponseMessage> Verify(HttpClient client, JsonElement payment, string orderId, string paymentId, string? signature = null) =>
        client.PostAsJsonAsync($"/api/payments/{payment.GetProperty("id").GetGuid()}/razorpay/verify", new
        {
            razorpayOrderId = orderId,
            razorpayPaymentId = paymentId,
            razorpaySignature = signature ?? RazorpaySignature.Compute($"{orderId}|{paymentId}", RazorpayApiFactory.KeySecret),
        }, Ct);

    [Fact]
    public async Task Starting_payment_returns_what_checkout_needs_and_no_hosted_page()
    {
        var (client, payment) = await StartAsync(1180.5m);
        using var _ = client;

        Assert.Equal("razorpay", payment.GetProperty("provider").GetString());
        Assert.Equal(JsonValueKind.Null, payment.GetProperty("checkoutUrl").ValueKind);
        var checkout = payment.GetProperty("razorpay");
        Assert.Equal("rzp_test_key", checkout.GetProperty("keyId").GetString());
        Assert.Equal(118050, checkout.GetProperty("amount").GetInt64());
        Assert.Equal(118050, factory.Razorpay.Orders[checkout.GetProperty("orderId").GetString()!]);
    }

    [Fact]
    public async Task A_verified_checkout_captures_once_and_publishes_success()
    {
        var events = await factory.EventsAsync();
        var (client, payment) = await StartAsync();
        using var _ = client;
        var orderId = payment.GetProperty("razorpay").GetProperty("orderId").GetString()!;
        var paymentId = factory.Razorpay.Pay(orderId, status: "authorized");

        using var first = await Verify(client, payment, orderId, paymentId);
        using var again = await Verify(client, payment, orderId, paymentId);

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal("SUCCEEDED", (await Json(first)).GetProperty("status").GetString());
        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        Assert.Equal("captured", factory.Razorpay.Payments[paymentId].Status);
        for (var i = 0; i < 50 && !events.Succeeded.Any(e => e.TransactionId == paymentId); i++)
        {
            await Task.Delay(100, Ct);
        }
        Assert.Single(events.Succeeded, e => e.TransactionId == paymentId);
    }

    [Fact]
    public async Task A_forged_signature_or_someone_elses_order_is_rejected()
    {
        var (client, payment) = await StartAsync();
        using var _ = client;
        var orderId = payment.GetProperty("razorpay").GetProperty("orderId").GetString()!;
        var paymentId = factory.Razorpay.Pay(orderId);

        using var forged = await Verify(client, payment, orderId, paymentId, signature: new string('0', 64));
        var (other, otherPayment) = await StartAsync();
        using var __ = other;
        var otherOrder = otherPayment.GetProperty("razorpay").GetProperty("orderId").GetString()!;
        var otherPaid = factory.Razorpay.Pay(otherOrder);
        using var swapped = await Verify(client, payment, otherOrder, otherPaid);

        Assert.Equal(HttpStatusCode.BadRequest, forged.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, swapped.StatusCode);
    }

    [Fact]
    public async Task A_signed_webhook_captures_and_an_unsigned_one_is_refused()
    {
        var (client, payment) = await StartAsync();
        using var _ = client;
        var orderId = payment.GetProperty("razorpay").GetProperty("orderId").GetString()!;
        var paymentId = factory.Razorpay.Pay(orderId);
        var body = JsonSerializer.Serialize(new
        {
            @event = "payment.captured",
            payload = new { payment = new { entity = new { id = paymentId, order_id = orderId, amount = 118000, currency = "INR", status = "captured", method = "card" } } },
        });

        using var anonymous = factory.CreateClient();
        using var unsigned = await anonymous.PostAsync("/api/payments/razorpay/webhook", new StringContent(body, Encoding.UTF8, "application/json"), Ct);
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/payments/razorpay/webhook") { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        request.Headers.Add(RazorpaySignature.WebhookHeader, RazorpaySignature.Compute(body, RazorpayApiFactory.RazorpayWebhookSecret));
        using var signed = await anonymous.SendAsync(request, Ct);
        using var status = await client.GetAsync($"/api/payments/{payment.GetProperty("id").GetGuid()}", Ct);

        Assert.Equal(HttpStatusCode.Unauthorized, unsigned.StatusCode);
        Assert.Equal(HttpStatusCode.OK, signed.StatusCode);
        Assert.Equal("SUCCEEDED", (await Json(status)).GetProperty("status").GetString());
    }

    [Fact]
    public async Task Refunds_go_to_razorpay_in_paise()
    {
        var (client, payment) = await StartAsync();
        using var _ = client;
        var orderId = payment.GetProperty("razorpay").GetProperty("orderId").GetString()!;
        var paymentId = factory.Razorpay.Pay(orderId);
        using var verified = await Verify(client, payment, orderId, paymentId);
        Assert.Equal(HttpStatusCode.OK, verified.StatusCode);

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<Data.PaymentDb>();
            await using var tx = await db.Database.BeginTransactionAsync(Ct);
            await scope.ServiceProvider.GetRequiredService<PaymentService>()
                .RefundAsync(payment.GetProperty("id").GetGuid(), 590m, $"test:{paymentId}", "Test refund", null, Ct);
            await tx.CommitAsync(Ct);
        }

        Assert.Contains(59000L, factory.Razorpay.Refunds);
    }

    [Fact]
    public async Task Admin_summary_reports_the_live_provider_and_needs_the_admin_role()
    {
        using var user = factory.ClientFor(Guid.CreateVersion7());
        using var admin = factory.ClientFor(Guid.CreateVersion7(), role: "admin");

        using var denied = await user.GetAsync("/api/admin/payments/summary", Ct);
        using var allowed = await admin.GetAsync("/api/admin/payments/summary", Ct);

        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        Assert.Equal("razorpay", (await Json(allowed)).GetProperty("provider").GetString());
    }
}
