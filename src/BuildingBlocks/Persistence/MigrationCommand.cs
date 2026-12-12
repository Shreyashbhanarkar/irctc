using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace RailBook.BuildingBlocks.Persistence;

/// <summary>Applies schema changes. Runs before seeders.</summary>
public interface IDatabaseInitializer
{
    Task InitializeAsync(CancellationToken cancellationToken);
}

/// <summary>Idempotent reference-data loader, run with <c>migrate --seed</c>.</summary>
public interface ISeeder
{
    Task SeedAsync(CancellationToken cancellationToken);
}

internal sealed class MigrateDatabase<TContext>(TContext db) : IDatabaseInitializer
    where TContext : DbContext
{
    public Task InitializeAsync(CancellationToken cancellationToken) => db.Database.MigrateAsync(cancellationToken);
}

/// <summary>
/// <c>dotnet Service.dll migrate [--seed]</c> applies migrations (and seed data)
/// then exits. Kubernetes runs this as a pre-upgrade Job and compose as a
/// one-shot container, so app pods never race each other on startup.
/// </summary>
public static partial class MigrationCommand
{
    public static bool IsRequested(string[] args) =>
        args.Length > 0 && string.Equals(args[0], "migrate", StringComparison.OrdinalIgnoreCase);

    public static async Task<int> RunAsync(IHost host, string[] args)
    {
        var seed = args.Contains("--seed", StringComparer.OrdinalIgnoreCase);
        var logger = host.Services.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(MigrationCommand));
        using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(10));

        try
        {
            await using var scope = host.Services.CreateAsyncScope();
            foreach (var initializer in scope.ServiceProvider.GetServices<IDatabaseInitializer>())
            {
                LogStep(logger, initializer.GetType().Name);
                await initializer.InitializeAsync(cts.Token);
            }

            if (seed)
            {
                foreach (var seeder in scope.ServiceProvider.GetServices<ISeeder>())
                {
                    LogStep(logger, seeder.GetType().Name);
                    await seeder.SeedAsync(cts.Token);
                }
            }

            LogDone(logger);
            return 0;
        }
#pragma warning disable CA1031 // Any failure must turn into a non-zero exit code for the Job.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            LogFailed(logger, ex);
            return 1;
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Running {Step}")]
    private static partial void LogStep(ILogger logger, string step);

    [LoggerMessage(Level = LogLevel.Information, Message = "Database is up to date")]
    private static partial void LogDone(ILogger logger);

    [LoggerMessage(Level = LogLevel.Critical, Message = "Migration failed")]
    private static partial void LogFailed(ILogger logger, Exception exception);
}
