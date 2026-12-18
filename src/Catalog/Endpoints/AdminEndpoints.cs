using RailBook.BuildingBlocks.Auth;
using RailBook.Catalog.Search;

namespace RailBook.Catalog.Endpoints;

/// <summary>Timetable views for the admin panel (read-only: the timetable is seeded data).</summary>
public static class AdminEndpoints
{
    private static readonly string[] Days = ["Sun", "Mon", "Tue", "Wed", "Thu", "Fri", "Sat"];

    public static IEndpointRouteBuilder MapAdminEndpoints(this IEndpointRouteBuilder app)
    {
        var admin = app.MapGroup("/api/admin").WithTags("Admin").RequireAuthorization(RailBookPolicies.Admin);
        admin.MapGet("/trains", Trains);
        admin.MapGet("/catalog/summary", Summary);
        return app;
    }

    private static IResult Trains(Timetable timetable, string? q)
    {
        var term = q?.Trim() ?? "";
        var trains = timetable.Current.Trains
            .Where(t => term.Length == 0
                || t.Number.Contains(term, StringComparison.OrdinalIgnoreCase)
                || t.Name.Contains(term, StringComparison.OrdinalIgnoreCase))
            .OrderBy(t => t.Number, StringComparer.Ordinal)
            .Select(t =>
            {
                var first = t.Stops[0];
                var last = t.Stops[^1];
                return new
                {
                    t.Number,
                    t.Name,
                    t.Type,
                    From = first.Station.Code,
                    To = last.Station.Code,
                    Departure = first.Departure,
                    Arrival = last.Arrival,
                    Days = Days.Where((_, i) => (t.RunDays & (1 << i)) != 0).ToArray(),
                    Stops = t.Stops.Count,
                    DistanceKm = last.DistanceKm,
                    t.Classes,
                };
            });
        return Results.Ok(trains);
    }

    private static IResult Summary(Timetable timetable)
    {
        var snapshot = timetable.Current;
        return Results.Ok(new
        {
            stations = snapshot.Stations.Count,
            trains = snapshot.Trains.Count,
            byType = snapshot.Trains.GroupBy(t => t.Type).Select(g => new { Type = g.Key, Count = g.Count() }).OrderByDescending(g => g.Count),
        });
    }
}
