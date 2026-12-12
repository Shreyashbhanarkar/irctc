using RailBook.BuildingBlocks;
using RailBook.Messaging;
using RailBook.Notification.Email;
using StackExchange.Redis;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults("notification");
builder.AddMessaging("notification", bus =>
{
    bus.AddConsumer<BookingConfirmedConsumer>();
    bus.AddConsumer<PaymentRefundedConsumer>();
    bus.AddConsumer<BookingCancelledConsumer>();
    bus.AddConsumer<BookingStatusChangedConsumer>();
});

builder.Services.Configure<EmailOptions>(builder.Configuration.GetSection(EmailOptions.Section));
builder.Services.AddSingleton<IEmailSender, SmtpEmailSender>();
builder.Services.AddScoped<Mailer>();
builder.Services.AddSingleton<IConnectionMultiplexer>(_ => ConnectionMultiplexer.Connect(
    builder.Configuration.GetConnectionString("Valkey") ?? throw new InvalidOperationException("ConnectionStrings:Valkey is not configured.")));
builder.Services.AddSingleton<ISentLog, ValkeySentLog>();

var app = builder.Build();

app.UseServiceDefaults();
app.MapDefaultEndpoints();

await app.RunAsync();

public partial class Program;
