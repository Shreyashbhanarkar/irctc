using RailBook.Booking.Catalog;
using RailBook.BuildingBlocks.Errors;

namespace RailBook.Booking.Tests;

/// <summary>
/// Two daily test trains over five stations (four segments):
/// 10001 leaves AAA at 06:00, 10002 leaves two hours from "now" (for same-day Tatkal).
/// </summary>
internal sealed class FakeCatalog(TimeProvider clock) : ITrainCatalog
{
    public static readonly string[] Stops = ["AAA", "BBB", "CCC", "DDD", "EEE"];
    public const decimal SleeperFare = 500;
    public const decimal ThreeTierFare = 1200;

    /// <summary>Origin departure of train 10002: two hours from now, IST.</summary>
    public static DateTime SameDayDeparture(TimeProvider clock) =>
        clock.GetUtcNow().ToOffset(TimeSpan.FromHours(5.5)).DateTime.AddHours(2);

    public Task<JourneyQuote> QuoteAsync(string train, string origin, string destination, DateOnly boardingDate, string travelClass, CancellationToken ct)
    {
        if (train is not ("10001" or "10002"))
        {
            throw AppException.NotFound("train_not_found", $"No train with number '{train}'.");
        }
        var from = Array.IndexOf(Stops, origin.ToUpperInvariant());
        var to = Array.IndexOf(Stops, destination.ToUpperInvariant());
        if (from < 0 || to <= from)
        {
            throw AppException.Validation("not_on_route", "Not on route.");
        }
        var fare = travelClass switch
        {
            "SL" => SleeperFare,
            "3A" => ThreeTierFare,
            _ => throw AppException.Validation("class_not_offered", $"No {travelClass} class."),
        };

        var start = train == "10002" ? SameDayDeparture(clock) : boardingDate.ToDateTime(new TimeOnly(6, 0));
        var departure = start.AddHours(from);

        return Task.FromResult(new JourneyQuote(
            train, $"Test Express {train}", "Superfast", boardingDate, ["SL", "3A"], Stops.Length - 1,
            new StationRef(Stops[from], $"Station {Stops[from]}", "City"),
            new StationRef(Stops[to], $"Station {Stops[to]}", "City"),
            from, to, departure, departure.AddHours(to - from), (to - from) * 100,
            travelClass, travelClass == "SL" ? "Sleeper" : "AC 3 Tier", travelClass == "3A", fare));
    }
}
