using RailBook.Booking.Bookings;
using RailBook.Booking.Catalog;
using RailBook.Booking.Data;
using RailBook.Booking.Endpoints;
using RailBook.Booking.Inventory;
using RailBook.BuildingBlocks;
using RailBook.BuildingBlocks.Auth;
using RailBook.BuildingBlocks.Persistence;
using RailBook.Messaging;

var builder = WebApplication.CreateBuilder(args);
var migrating = MigrationCommand.IsRequested(args);

builder.AddServiceDefaults("booking");
builder.AddServiceDatabase<BookingDb>(BookingDb.Schema);
builder.AddRailBookAuthentication();
builder.Services.AddValidation();
builder.AddMessaging<BookingDb>("booking", bus => bus.AddConsumer<PaymentSucceededConsumer>());

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.Configure<BookingOptions>(builder.Configuration.GetSection(BookingOptions.Section));
builder.Services.Configure<InventoryOptions>(builder.Configuration.GetSection(InventoryOptions.Section));
builder.Services.AddScoped<InventoryStore>();
builder.Services.AddScoped<BookingService>();

builder.Services.AddHttpClient<ITrainCatalog, CatalogClient>(http =>
    http.BaseAddress = new Uri(builder.Configuration["Services:Catalog"]
        ?? throw new InvalidOperationException("Services:Catalog is not configured.")));

builder.Services.AddSingleton<HoldSweeper>();
if (!migrating)
{
    builder.Services.AddHostedService(sp => sp.GetRequiredService<HoldSweeper>());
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
app.MapBookingEndpoints();

await app.RunAsync();
return 0;

public partial class Program;
