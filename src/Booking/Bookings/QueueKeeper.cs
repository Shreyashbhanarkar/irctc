using Microsoft.Extensions.Options;

namespace RailBook.Booking.Bookings;

/// <summary>
/// Keeps waiting queues moving: prepares charts (waitlisted passengers close
/// to departure are cancelled and refunded) and re-runs promotion for queues
/// that still have someone waiting, which catches berths a promotion skipped
/// because another booking had them locked at that moment.
/// </summary>
public sealed partial class QueueKeeper(
    IServiceScopeFactory scopes,
    IOptions<BookingOptions> options,
    TimeProvider clock,
    ILogger<QueueKeeper> logger) : BackgroundService
{
    private const int BatchSize = 100;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(Math.Max(options.Value.SweepSeconds * 2, 5)), clock);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await RunAsync(stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LogFailed(logger, ex);
            }
        }
    }

    public async Task<(int Charted, int Promoted)> RunAsync(CancellationToken ct)
    {
        var charted = 0;
        int batch;
        do
        {
            await using var scope = scopes.CreateAsyncScope();
            batch = await scope.ServiceProvider.GetRequiredService<BookingService>().PrepareChartsAsync(BatchSize, ct);
            charted += batch;
        }
        while (batch == BatchSize);

        await using (var scope = scopes.CreateAsyncScope())
        {
            var promoted = await scope.ServiceProvider.GetRequiredService<BookingService>().PromoteWaitingAsync(BatchSize, ct);
            if (charted > 0 || promoted > 0)
            {
                LogRan(logger, charted, promoted);
            }
            return (charted, promoted);
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Charted {Charted} booking(s), promoted {Promoted} waiting passenger(s)")]
    private static partial void LogRan(ILogger logger, int charted, int promoted);

    [LoggerMessage(Level = LogLevel.Error, Message = "Queue keeping failed")]
    private static partial void LogFailed(ILogger logger, Exception exception);
}
