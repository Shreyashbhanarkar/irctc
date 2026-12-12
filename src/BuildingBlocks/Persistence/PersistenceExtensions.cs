using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace RailBook.BuildingBlocks.Persistence;

public static class PersistenceExtensions
{
    public const string ConnectionStringName = "Postgres";

    /// <summary>
    /// Registers a pooled EF Core context for a service that owns one Postgres
    /// schema: snake_case names, migrations history inside that schema, and a
    /// readiness health check.
    /// </summary>
    public static IHostApplicationBuilder AddServiceDatabase<TContext>(this IHostApplicationBuilder builder, string schema)
        where TContext : DbContext
    {
        var connectionString = builder.Configuration.GetConnectionString(ConnectionStringName)
            ?? throw new InvalidOperationException($"Connection string '{ConnectionStringName}' is not configured.");

        builder.Services.AddDbContextPool<TContext>(options => Configure(options, connectionString, schema));
        builder.Services.AddHealthChecks().AddDbContextCheck<TContext>("postgres", tags: [ServiceDefaults.ReadyTag]);
        builder.Services.AddDatabaseInitializer<MigrateDatabase<TContext>>();

        return builder;
    }

    public static DbContextOptionsBuilder Configure(DbContextOptionsBuilder options, string connectionString, string schema) =>
        options
            .UseNpgsql(connectionString, npgsql => npgsql.MigrationsHistoryTable("__ef_migrations", schema))
            .UseSnakeCaseNamingConvention();

    public static IServiceCollection AddDatabaseInitializer<T>(this IServiceCollection services)
        where T : class, IDatabaseInitializer =>
        services.AddScoped<IDatabaseInitializer, T>();

    public static IServiceCollection AddSeeder<T>(this IServiceCollection services)
        where T : class, ISeeder =>
        services.AddScoped<ISeeder, T>();
}
