using Microsoft.Extensions.Options;
using RailBook.BuildingBlocks.WaitingRoom;

namespace RailBook.WaitingRoom.Queue;

/// <summary>
/// Moves the admission watermark forward once a second while a window is open.
/// Runs on every replica; the store makes each second count once.
/// </summary>
public sealed partial class AdmissionTicker(
    QueueStore store,
    WaitingRoomMetrics metrics,
    IOptionsMonitor<WaitingRoomOptions> options,
    TimeProvider clock,
    ILogger<AdmissionTicker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(250), clock);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await TickAsync();
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LogTickFailed(logger, ex);
            }
        }
    }

    internal async Task<long> TickAsync()
    {
        var current = options.CurrentValue;
        var now = clock.GetUtcNow();
        var window = WaitingRoomSchedule.Active(current, now);
        // Early arrivals queue during the lead-in; nobody is let through before the opening.
        if (window is null)
        {
            metrics.Depth(0, 0);
            return 0;
        }
        if (now < window.OpensAt)
        {
            var (issuedEarly, _) = await store.CountsAsync(window.Id);
            metrics.Depth(issuedEarly, 0);
            return 0;
        }

        var moved = await store.AdmitAsync(window.Id, now.ToUnixTimeSeconds(), current.AdmitPerSecond);
        if (moved > 0)
        {
            metrics.Admitted(moved);
            LogAdmitted(logger, moved, window.Id);
        }
        var (issued, admitted) = await store.CountsAsync(window.Id);
        metrics.Depth(issued, admitted);
        return moved;
    }

    [LoggerMessage(Level = LogLevel.Debug, Message = "Admitted {Count} from {Window}")]
    private static partial void LogAdmitted(ILogger logger, long count, string window);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Admission tick failed")]
    private static partial void LogTickFailed(ILogger logger, Exception exception);
}
