using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using RailBook.BuildingBlocks.Persistence;

namespace RailBook.Catalog.Data;

public sealed class Station
{
    public int Id { get; init; }
    public required string Code { get; set; }
    public required string Name { get; set; }
    public required string City { get; set; }
    public required string State { get; set; }
    public required string Zone { get; set; }
}

public sealed class Train
{
    public int Id { get; init; }
    public required string Number { get; set; }
    public required string Name { get; set; }
    public required string Type { get; set; }

    /// <summary>Bit 0 = Sunday ... bit 6 = Saturday, for the day the train leaves its origin.</summary>
    public short RunDays { get; set; }

    public string[] Classes { get; set; } = [];
    public List<TrainStop> Stops { get; init; } = [];
}

public sealed class TrainStop
{
    public int TrainId { get; init; }
    public short Seq { get; init; }
    public int StationId { get; init; }
    public Station Station { get; init; } = null!;
    public TimeOnly? Arrival { get; init; }
    public TimeOnly? Departure { get; init; }

    /// <summary>Days after the origin departure date (0 = same day).</summary>
    public short ArrivalDay { get; init; }

    public short DepartureDay { get; init; }
    public int DistanceKm { get; init; }
}

public sealed class CatalogDb(DbContextOptions<CatalogDb> options) : DbContext(options)
{
    public const string Schema = "catalog";

    public DbSet<Station> Stations => Set<Station>();
    public DbSet<Train> Trains => Set<Train>();
    public DbSet<TrainStop> TrainStops => Set<TrainStop>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);

        modelBuilder.Entity<Station>(e =>
        {
            e.Property(x => x.Code).HasMaxLength(8);
            e.Property(x => x.Name).HasMaxLength(100);
            e.Property(x => x.City).HasMaxLength(60);
            e.Property(x => x.State).HasMaxLength(60);
            e.Property(x => x.Zone).HasMaxLength(8);
            e.HasIndex(x => x.Code).IsUnique();
        });

        modelBuilder.Entity<Train>(e =>
        {
            e.Property(x => x.Number).HasMaxLength(5);
            e.Property(x => x.Name).HasMaxLength(120);
            e.Property(x => x.Type).HasMaxLength(30);
            e.HasIndex(x => x.Number).IsUnique();
            e.HasMany(x => x.Stops).WithOne().HasForeignKey(x => x.TrainId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<TrainStop>(e =>
        {
            e.HasKey(x => new { x.TrainId, x.Seq });
            e.HasIndex(x => x.StationId);
            e.HasOne(x => x.Station).WithMany().HasForeignKey(x => x.StationId).OnDelete(DeleteBehavior.Restrict);
        });
    }
}

/// <summary>Used only by <c>dotnet ef</c> to generate migrations.</summary>
internal sealed class CatalogDbDesignTimeFactory : IDesignTimeDbContextFactory<CatalogDb>
{
    public CatalogDb CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<CatalogDb>();
        PersistenceExtensions.Configure(options, "Host=localhost;Database=design_time", CatalogDb.Schema);
        return new CatalogDb(options.Options);
    }
}
