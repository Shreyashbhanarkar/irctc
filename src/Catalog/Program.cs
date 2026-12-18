using Microsoft.Extensions.Diagnostics.HealthChecks;
using RailBook.BuildingBlocks;
using RailBook.BuildingBlocks.Auth;
using RailBook.BuildingBlocks.Persistence;
using RailBook.Catalog.Data;
using RailBook.Catalog.Endpoints;
using RailBook.Catalog.Search;

var builder = WebApplication.CreateBuilder(args);
var migrating = MigrationCommand.IsRequested(args);

builder.AddServiceDefaults("catalog");
builder.AddServiceDatabase<CatalogDb>(CatalogDb.Schema);
builder.Services.AddSeeder<TimetableSeeder>();
builder.AddRailBookAuthentication();

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.Configure<SearchOptions>(builder.Configuration.GetSection(SearchOptions.Section));
builder.Services.AddSingleton<Timetable>();
if (!migrating)
{
    builder.Services.AddHostedService(sp => sp.GetRequiredService<Timetable>());
}

builder.Services.AddHealthChecks().AddCheck<TimetableHealthCheck>("timetable", tags: [ServiceDefaults.ReadyTag]);

var app = builder.Build();

if (migrating)
{
    return await MigrationCommand.RunAsync(app, args);
}

app.UseServiceDefaults();
app.UseAuthentication();
app.UseAuthorization();
app.MapDefaultEndpoints();
app.MapCatalogEndpoints();
app.MapAdminEndpoints();

await app.RunAsync();
return 0;

internal sealed class TimetableHealthCheck(Timetable timetable) : IHealthCheck
{
    public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default) =>
        Task.FromResult(timetable.Current.IsLoaded
            ? HealthCheckResult.Healthy()
            : HealthCheckResult.Unhealthy("Timetable not loaded"));
}

public partial class Program;
