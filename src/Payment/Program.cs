using RailBook.BuildingBlocks;
using RailBook.BuildingBlocks.Auth;
using RailBook.BuildingBlocks.Persistence;
using RailBook.Messaging;
using RailBook.Payment.Data;
using RailBook.Payment.Endpoints;
using RailBook.Payment.Gateway;
using RailBook.Payment.Payments;

var builder = WebApplication.CreateBuilder(args);
var migrating = MigrationCommand.IsRequested(args);

builder.AddServiceDefaults("payment");
builder.AddServiceDatabase<PaymentDb>(PaymentDb.Schema);
builder.AddRailBookAuthentication();
builder.Services.AddValidation();
builder.AddMessaging<PaymentDb>("payment", bus =>
{
    bus.AddConsumer<BookingPaymentRejectedConsumer>();
    bus.AddConsumer<BookingCancelledConsumer>();
});

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.Configure<GatewayOptions>(builder.Configuration.GetSection(GatewayOptions.Section));
builder.Services.AddScoped<PaymentService>();
builder.Services.AddHttpClient<IBookingClient, BookingClient>(http =>
    http.BaseAddress = new Uri(builder.Configuration["Services:Booking"]
        ?? throw new InvalidOperationException("Services:Booking is not configured.")));

// Provider "auto" (the default) uses Razorpay when its keys are present and
// the built-in mock otherwise, so local runs and tests need no account.
var gateway = builder.Configuration.GetSection(GatewayOptions.Section).Get<GatewayOptions>() ?? new GatewayOptions();
var razorpay = builder.Configuration.GetSection(RazorpayOptions.Section).Get<RazorpayOptions>() ?? new RazorpayOptions();
builder.Services.Configure<RazorpayOptions>(builder.Configuration.GetSection(RazorpayOptions.Section));
var providerName = gateway.Provider switch
{
    "auto" => razorpay.IsConfigured ? PaymentProvider.Razorpay : PaymentProvider.Mock,
    PaymentProvider.Mock or PaymentProvider.Razorpay => gateway.Provider,
    _ => throw new InvalidOperationException($"Unknown payment provider '{gateway.Provider}'."),
};

if (providerName == PaymentProvider.Razorpay)
{
    if (!razorpay.IsConfigured)
    {
        throw new InvalidOperationException("PaymentGateway:Razorpay:KeyId and KeySecret must be set.");
    }
    builder.Services.AddSingleton(new PaymentProvider(PaymentProvider.Razorpay, razorpay.KeyId, razorpay.Currency));
    builder.Services.AddHttpClient<RazorpayGateway>(http => RazorpayGateway.Configure(http, razorpay));
    builder.Services.AddScoped<IPaymentGateway>(sp => sp.GetRequiredService<RazorpayGateway>());
    builder.Services.AddScoped<RazorpayCheckout>();
}
else
{
    if (!migrating && string.IsNullOrWhiteSpace(gateway.WebhookSecret))
    {
        throw new InvalidOperationException("PaymentGateway:WebhookSecret must be set.");
    }
    builder.Services.AddSingleton(new PaymentProvider(PaymentProvider.Mock, null, "INR"));
    builder.Services.AddScoped<IPaymentGateway, MockPaymentGateway>();
    builder.Services.AddHttpClient<IWebhookSender, HttpWebhookSender>();
}

var app = builder.Build();

if (migrating)
{
    return await MigrationCommand.RunAsync(app, args);
}

app.UseServiceDefaults();
app.UseAuthentication();
app.UseAuthorization();

app.MapDefaultEndpoints();
app.MapPaymentEndpoints();
app.MapAdminEndpoints();
if (providerName == PaymentProvider.Mock)
{
    app.MapMockGatewayEndpoints();
}

await app.RunAsync();
return 0;

public partial class Program;
