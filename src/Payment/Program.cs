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

var gateway = builder.Configuration.GetSection(GatewayOptions.Section).Get<GatewayOptions>() ?? new GatewayOptions();
if (gateway.Provider != "mock")
{
    throw new InvalidOperationException($"Unknown payment provider '{gateway.Provider}'.");
}
if (!migrating && string.IsNullOrWhiteSpace(gateway.WebhookSecret))
{
    throw new InvalidOperationException("PaymentGateway:WebhookSecret must be set.");
}
builder.Services.AddScoped<IPaymentGateway, MockPaymentGateway>();
builder.Services.AddHttpClient<IWebhookSender, HttpWebhookSender>();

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
app.MapMockGatewayEndpoints();

await app.RunAsync();
return 0;

public partial class Program;
