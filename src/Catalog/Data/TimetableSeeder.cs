using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using RailBook.BuildingBlocks.Persistence;

namespace RailBook.Catalog.Data;

/// <summary>
/// Loads the sample timetable (embedded JSON) into the catalog schema.
/// Idempotent: stations upsert by code, trains by number (stops replaced).
/// Times are approximate and for demonstration only.
/// </summary>
internal sealed partial class TimetableSeeder(CatalogDb db, ILogger<TimetableSeeder> logger) : ISeeder
{
    private static readonly string[] DayNames = ["Sun", "Mon", "Tue", "Wed", "Thu", "Fri", "Sat"];

    public async Task SeedAsync(CancellationToken cancellationToken)
    {
        var stationRows = await ReadAsync<string[][]>("stations.json", cancellationToken);
        var trainRows = await ReadAsync<TrainRow[]>("trains.json", cancellationToken);

        var stations = await db.Stations.ToDictionaryAsync(s => s.Code, cancellationToken);
        foreach (var row in stationRows)
        {
            if (!stations.TryGetValue(row[0], out var station))
            {
                station = new Station { Code = row[0], Name = row[1], City = row[2], State = row[3], Zone = row[4] };
                db.Stations.Add(station);
                stations[row[0]] = station;
            }
            else
            {
                (station.Name, station.City, station.State, station.Zone) = (row[1], row[2], row[3], row[4]);
            }
        }
        await db.SaveChangesAsync(cancellationToken);

        var trains = await db.Trains.Include(t => t.Stops).ToDictionaryAsync(t => t.Number, cancellationToken);
        foreach (var row in trainRows)
        {
            if (!trains.TryGetValue(row.Number, out var train))
            {
                train = new Train { Number = row.Number, Name = row.Name, Type = row.Type };
                db.Trains.Add(train);
            }

            train.Name = row.Name;
            train.Type = row.Type;
            train.Classes = row.Classes;
            train.RunDays = ParseDays(row.Days);
            train.Stops.Clear();
            for (short seq = 0; seq < row.Stops.Length; seq++)
            {
                train.Stops.Add(ToStop(row.Stops[seq], seq, stations));
            }
        }
        await db.SaveChangesAsync(cancellationToken);

        LogSeeded(logger, stationRows.Length, trainRows.Length);
    }

    private static TrainStop ToStop(JsonElement[] row, short seq, Dictionary<string, Station> stations)
    {
        var code = row[0].GetString()!;
        var arrival = ParseTime(row[1]);
        var departure = ParseTime(row[2]);
        var day = row[3].GetInt16();

        // The day offset in the data is for arrival (or departure at origin).
        // A departure earlier on the clock than the arrival happened after midnight.
        var departureDay = arrival is { } a && departure is { } d && d < a ? (short)(day + 1) : day;

        return new TrainStop
        {
            Seq = seq,
            StationId = stations.TryGetValue(code, out var s) ? s.Id : throw new InvalidOperationException($"Unknown station {code}"),
            Arrival = arrival,
            Departure = departure,
            ArrivalDay = day,
            DepartureDay = departureDay,
            DistanceKm = row[4].GetInt32(),
        };
    }

    private static TimeOnly? ParseTime(JsonElement value) =>
        value.ValueKind == JsonValueKind.Null ? null : TimeOnly.ParseExact(value.GetString()!, "HH:mm", CultureInfo.InvariantCulture);

    internal static short ParseDays(string days)
    {
        if (string.Equals(days, "Daily", StringComparison.OrdinalIgnoreCase))
        {
            return 0b111_1111;
        }

        short mask = 0;
        foreach (var name in days.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            var index = Array.FindIndex(DayNames, d => string.Equals(d, name, StringComparison.OrdinalIgnoreCase));
            if (index < 0)
            {
                throw new FormatException($"Unknown day '{name}'");
            }
            mask |= (short)(1 << index);
        }
        return mask;
    }

    private static async Task<T> ReadAsync<T>(string file, CancellationToken ct)
    {
        await using var stream = typeof(TimetableSeeder).Assembly.GetManifestResourceStream($"RailBook.Catalog.Data.Seed.{file}")
            ?? throw new InvalidOperationException($"Seed file {file} not embedded");
        return await JsonSerializer.DeserializeAsync<T>(stream, JsonSerializerOptions.Web, ct)
            ?? throw new InvalidOperationException($"Seed file {file} is empty");
    }

    private sealed record TrainRow(string Number, string Name, string Type, string Days, string[] Classes, JsonElement[][] Stops);

    [LoggerMessage(Level = LogLevel.Information, Message = "Seeded {Stations} stations and {Trains} trains")]
    private static partial void LogSeeded(ILogger logger, int stations, int trains);
}
