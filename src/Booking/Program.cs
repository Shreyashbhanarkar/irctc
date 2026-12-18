using RailBook.Booking;
using RailBook.Booking.Endpoints;
using RailBook.BuildingBlocks;
using RailBook.BuildingBlocks.Auth;
using RailBook.BuildingBlocks.Persistence;

var builder = WebApplication.CreateBuilder(args);
var migrating = MigrationCommand.IsRequested(args);

builder.AddServiceDefaults("booking");
builder.AddBookingCore(consumers: true);
builder.AddRailBookAuthentication();
builder.Services.AddValidation();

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
app.MapAdminEndpoints();

await app.RunAsync();
return 0;

public partial class Program;
