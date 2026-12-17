using RailBook.BuildingBlocks;
using RailBook.BuildingBlocks.Auth;
using RailBook.BuildingBlocks.WaitingRoom;
using RailBook.WaitingRoom.Queue;
using StackExchange.Redis;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults("waitingroom");
builder.AddRailBookAuthentication();

builder.Services.AddOptions<WaitingRoomOptions>()
    .Bind(builder.Configuration.GetSection(WaitingRoomOptions.Section))
    .Validate(o => !string.IsNullOrWhiteSpace(o.PassSecret), "WaitingRoom:PassSecret is required.")
    .Validate(o => o.AdmitPerSecond > 0 && o.PassMinutes > 0, "WaitingRoom:AdmitPerSecond and PassMinutes must be positive.")
    .ValidateOnStart();
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<IConnectionMultiplexer>(_ => ConnectionMultiplexer.Connect(
    builder.Configuration.GetConnectionString("Valkey") ?? throw new InvalidOperationException("ConnectionStrings:Valkey is not configured.")));
builder.Services.AddSingleton<QueueStore>();
builder.Services.AddSingleton<WaitingRoomMetrics>();
builder.Services.AddHostedService<AdmissionTicker>();

var app = builder.Build();

app.UseServiceDefaults();
app.UseAuthentication();
app.UseAuthorization();

app.MapDefaultEndpoints();
app.MapQueueEndpoints();

await app.RunAsync();

public partial class Program;
