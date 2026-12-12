using RailBook.Catalog.Data;

namespace RailBook.Catalog.Search;

public sealed record StationRef(string Code, string Name, string City);

public sealed record ClassFare(string Code, string Name, decimal Fare);

public sealed record TrainResult(
    string Number,
    string Name,
    string Type,
    IReadOnlyList<string> RunDays,
    StationRef From,
    StationRef To,
    DateTime Departure,
    DateTime Arrival,
    int DurationMinutes,
    int DistanceKm,
    IReadOnlyList<ClassFare> Classes);

public sealed record StopResult(int Seq, StationRef Station, string? Arrival, string? Departure, int Day, int DistanceKm, int? HaltMinutes);

public sealed record TrainDetails(string Number, string Name, string Type, IReadOnlyList<string> RunDays, IReadOnlyList<ClassFare> Classes, IReadOnlyList<StopResult> Stops);

/// <summary>Pure search logic over a snapshot; no I/O, easy to unit test.</summary>
public static class TrainSearch
{
    private static readonly string[] DayNames = ["Sun", "Mon", "Tue", "Wed", "Thu", "Fri", "Sat"];

    public static IReadOnlyList<Station> FindStations(TimetableSnapshot snapshot, string query, int limit)
    {
        var q = query.Trim();
        if (q.Length == 0)
        {
            return [];
        }

        // Rank: exact code, code prefix, name prefix, city prefix, word prefix, contains.
        return snapshot.Stations
            .Select(s => (Station: s, Rank: Rank(s, q)))
            .Where(x => x.Rank < int.MaxValue)
            .OrderBy(x => x.Rank).ThenBy(x => x.Station.Name, StringComparer.Ordinal)
            .Take(limit)
            .Select(x => x.Station)
            .ToList();
    }

    private static int Rank(Station s, string q)
    {
        if (s.Code.Equals(q, StringComparison.OrdinalIgnoreCase)) return 0;
        if (s.Code.StartsWith(q, StringComparison.OrdinalIgnoreCase)) return 1;
        if (s.Name.StartsWith(q, StringComparison.OrdinalIgnoreCase)) return 2;
        if (s.City.StartsWith(q, StringComparison.OrdinalIgnoreCase)) return 3;
        if (s.Name.Split(' ', '-', '.').Any(w => w.StartsWith(q, StringComparison.OrdinalIgnoreCase))) return 4;
        if (s.Name.Contains(q, StringComparison.OrdinalIgnoreCase) || s.City.Contains(q, StringComparison.OrdinalIgnoreCase)) return 5;
        return int.MaxValue;
    }

    /// <summary>
    /// Trains that call at <paramref name="from"/> and later at <paramref name="to"/>,
    /// departing <paramref name="from"/> on <paramref name="date"/> (IST).
    /// </summary>
    public static IReadOnlyList<TrainResult> Find(TimetableSnapshot snapshot, Station from, Station to, DateOnly date, string? classCode)
    {
        if (!snapshot.CallsByStation.TryGetValue(from.Id, out var boardings))
        {
            return [];
        }

        var results = new List<TrainResult>();
        foreach (var (train, board) in boardings)
        {
            if (board.Departure is not { } departureTime)
            {
                continue; // terminates here
            }

            var alight = train.Stops.FirstOrDefault(s => s.Seq > board.Seq && s.StationId == to.Id);
            if (alight?.Arrival is not { } arrivalTime)
            {
                continue;
            }

            // The train must have left its origin on (date - days already travelled).
            var originDate = date.AddDays(-board.DepartureDay);
            if ((train.RunDays & (1 << (int)originDate.DayOfWeek)) == 0)
            {
                continue;
            }

            if (classCode is not null && !train.Classes.Contains(classCode, StringComparer.OrdinalIgnoreCase))
            {
                continue;
            }

            var departure = date.ToDateTime(departureTime);
            var arrival = originDate.AddDays(alight.ArrivalDay).ToDateTime(arrivalTime);
            var distance = alight.DistanceKm - board.DistanceKm;

            results.Add(new TrainResult(
                train.Number,
                train.Name,
                train.Type,
                RunDayNames(train.RunDays),
                ToRef(board.Station),
                ToRef(alight.Station),
                departure,
                arrival,
                (int)(arrival - departure).TotalMinutes,
                distance,
                ClassFares(train, distance)));
        }

        return results.OrderBy(r => r.Departure).ThenBy(r => r.Number, StringComparer.Ordinal).ToList();
    }

    public static TrainDetails Details(Train train)
    {
        var stops = train.Stops.Select(s => new StopResult(
            s.Seq,
            ToRef(s.Station),
            s.Arrival?.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture),
            s.Departure?.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture),
            s.ArrivalDay + 1,
            s.DistanceKm,
            s is { Arrival: { } a, Departure: { } d }
                ? (int)((d.ToTimeSpan() - a.ToTimeSpan() + TimeSpan.FromDays(1)).TotalMinutes % (24 * 60))
                : null)).ToList();

        var total = train.Stops.Count > 0 ? train.Stops[^1].DistanceKm : 0;
        return new TrainDetails(train.Number, train.Name, train.Type, RunDayNames(train.RunDays), ClassFares(train, total), stops);
    }

    public static StationRef ToRef(Station s) => new(s.Code, s.Name, s.City);

    private static List<ClassFare> ClassFares(Train train, int distanceKm) =>
        train.Classes
            .Where(Fares.Classes.ContainsKey)
            .Select(c => new ClassFare(c, Fares.Classes[c].Name, Fares.Calculate(c, train.Type, distanceKm)))
            .ToList();

    private static List<string> RunDayNames(short mask) =>
        Enumerable.Range(0, 7)
            .Select(i => (i + 1) % 7) // Monday first
            .Where(i => (mask & (1 << i)) != 0)
            .Select(i => DayNames[i])
            .ToList();
}
