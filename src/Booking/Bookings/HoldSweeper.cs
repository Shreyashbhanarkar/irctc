using Microsoft.Extensions.Options;

namespace RailBook.Booking.Bookings;

/// <summary>
/// Releases seats from holds that ran out without payment. Runs on every
/// replica; row locks with SKIP LOCKED keep them from doing the same work.
/// </summary>
public sealed partial class HoldSweeper(
    IServiceScopeFactory scopes,
    IOptions<BookingOptions> options,
    TimeProvider clock,
    ILogger<HoldSweeper> logger) : BackgroundService
{
    private const int BatchSize = 200;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(options.Value.SweepSeconds), clock);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await SweepAsync(stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LogSweepFailed(logger, ex);
            }
        }
    }

    public async Task<int> SweepAsync(CancellationToken ct)
    {
        var total = 0;
        int expired;
        do
        {
            await using var scope = scopes.CreateAsyncScope();
            var bookings = scope.ServiceProvider.GetRequiredService<BookingService>();
            expired = await bookings.ExpireHoldsAsync(BatchSize, ct);
            total += expired;
        }
        while (expired == BatchSize);

        if (total > 0)
        {
            LogExpired(logger, total);
        }
        return total;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Expired {Count} unpaid hold(s)")]
    private static partial void LogExpired(ILogger logger, int count);

    [LoggerMessage(Level = LogLevel.Error, Message = "Hold sweep failed")]
    private static partial void LogSweepFailed(ILogger logger, Exception exception);
}
