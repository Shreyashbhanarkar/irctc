using System.Collections.Frozen;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using RailBook.Catalog.Data;

namespace RailBook.Catalog.Search;

public sealed class SearchOptions
{
    public const string Section = "Search";
    public int AdvanceReservationDays { get; set; } = 120;
    public int SnapshotRefreshMinutes { get; set; } = 5;
}

/// <summary>Immutable in-memory copy of the timetable, indexed for search.</summary>
public sealed class TimetableSnapshot
{
    public static readonly TimetableSnapshot Empty = new([], []);

    public TimetableSnapshot(IReadOnlyList<Station> stations, IReadOnlyList<Train> trains)
    {
        Stations = stations;
        Trains = trains;
        StationsByCode = stations.ToFrozenDictionary(s => s.Code, StringComparer.OrdinalIgnoreCase);
        TrainsByNumber = trains.ToFrozenDictionary(t => t.Number, StringComparer.Ordinal);
        CallsByStation = trains
            .SelectMany(t => t.Stops.Select(s => (s.StationId, Call: new TrainCall(t, s))))
            .GroupBy(x => x.StationId)
            .ToFrozenDictionary(g => g.Key, g => (IReadOnlyList<TrainCall>)g.Select(x => x.Call).ToList());
    }

    public IReadOnlyList<Station> Stations { get; }
    public IReadOnlyList<Train> Trains { get; }
    public FrozenDictionary<string, Station> StationsByCode { get; }
    public FrozenDictionary<string, Train> TrainsByNumber { get; }

    /// <summary>Every train stop at a given station.</summary>
    public FrozenDictionary<int, IReadOnlyList<TrainCall>> CallsByStation { get; }

    public bool IsLoaded => Stations.Count > 0;

    public sealed record TrainCall(Train Train, TrainStop Stop);
}

/// <summary>
/// Holds the current <see cref="TimetableSnapshot"/> and reloads it from
/// Postgres periodically. Searches never touch the database, so catalog pods
/// scale horizontally with no DB load on the hot path.
/// </summary>
public sealed partial class Timetable(
    IServiceScopeFactory scopes,
    IOptions<SearchOptions> options,
    TimeProvider clock,
    ILogger<Timetable> logger) : BackgroundService
{
    private volatile TimetableSnapshot _current = TimetableSnapshot.Empty;

    public TimetableSnapshot Current => _current;

    public override async Task StartAsync(CancellationToken cancellationToken)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                await ReloadAsync(cancellationToken);
                break;
            }
            catch (Exception ex) when (attempt < 10 && ex is not OperationCanceledException)
            {
                LogRetry(logger, ex, attempt);
                await Task.Delay(TimeSpan.FromSeconds(3), clock, cancellationToken);
            }
        }
        await base.StartAsync(cancellationToken);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(options.Value.SnapshotRefreshMinutes), clock);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await ReloadAsync(stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LogReloadFailed(logger, ex);
            }
        }
    }

    public async Task ReloadAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<CatalogDb>();

        var stations = await db.Stations.AsNoTracking().OrderBy(s => s.Code).ToListAsync(cancellationToken);
        var trains = await db.Trains.AsNoTracking()
            .Include(t => t.Stops.OrderBy(s => s.Seq)).ThenInclude(s => s.Station)
            .AsSplitQuery()
            .ToListAsync(cancellationToken);

        _current = new TimetableSnapshot(stations, trains);
        LogLoaded(logger, stations.Count, trains.Count);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Timetable loaded: {Stations} stations, {Trains} trains")]
    private static partial void LogLoaded(ILogger logger, int stations, int trains);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Timetable not loaded (attempt {Attempt}), retrying")]
    private static partial void LogRetry(ILogger logger, Exception exception, int attempt);

    [LoggerMessage(Level = LogLevel.Error, Message = "Timetable reload failed; serving previous snapshot")]
    private static partial void LogReloadFailed(ILogger logger, Exception exception);
}
