using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using RailBook.BuildingBlocks.Persistence;
using RailBook.Catalog.Data;
using Testcontainers.PostgreSql;

namespace RailBook.Catalog.Tests;

/// <summary>Catalog API on a real Postgres, migrated and seeded with the sample timetable.</summary>
public sealed class CatalogApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:17-alpine").Build();

    public async ValueTask InitializeAsync()
    {
        await _postgres.StartAsync();

        var options = new DbContextOptionsBuilder<CatalogDb>();
        PersistenceExtensions.Configure(options, _postgres.GetConnectionString(), CatalogDb.Schema);
        await using var db = new CatalogDb(options.Options);
        await db.Database.MigrateAsync();
        await new TimetableSeeder(db, NullLogger<TimetableSeeder>.Instance).SeedAsync(CancellationToken.None);
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder) =>
        builder.UseSetting("ConnectionStrings:Postgres", _postgres.GetConnectionString());

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        await _postgres.DisposeAsync();
        GC.SuppressFinalize(this);
    }
}
