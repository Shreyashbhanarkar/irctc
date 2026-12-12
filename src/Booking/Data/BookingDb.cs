using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using RailBook.BuildingBlocks.Persistence;
using RailBook.Messaging;

namespace RailBook.Booking.Data;

/// <summary>One run of one train, identified by the date it leaves its origin.</summary>
public sealed class Journey
{
    public Guid Id { get; init; }
    public required string TrainNumber { get; init; }
    public DateOnly RunDate { get; init; }
    public short Segments { get; init; }
    public DateTimeOffset CreatedAt { get; init; }
}

/// <summary>
/// One berth or seat on one journey. Bit <c>i</c> of <see cref="BookedMask"/>
/// is set while the segment from stop <c>i</c> to stop <c>i+1</c> is sold or held,
/// so the same berth can be resold on legs that do not overlap.
/// </summary>
public sealed class Seat
{
    public Guid JourneyId { get; init; }
    public required string Coach { get; init; }
    public short SeatNo { get; init; }
    public short CoachOrder { get; init; }
    public required string Class { get; init; }
    public required string Quota { get; init; }
    public required string Berth { get; init; }

    /// <summary>0 for a whole berth; 1 or 2 for the two halves of a RAC berth (quota <see cref="Inventory.Quotas.Rac"/>).</summary>
    public short Share { get; init; }

    public long BookedMask { get; set; }
}

public sealed class Reservation
{
    public Guid Id { get; init; } = Guid.CreateVersion7();
    public required string Pnr { get; init; }
    public Guid UserId { get; init; }

    /// <summary>Who gets the e-ticket; copied from the account at booking time.</summary>
    public string ContactName { get; init; } = "";

    public string ContactEmail { get; init; } = "";
    public required string IdempotencyKey { get; init; }
    public required string RequestHash { get; init; }

    public Guid JourneyId { get; init; }
    public required string TrainNumber { get; init; }
    public required string TrainName { get; init; }
    public DateOnly RunDate { get; init; }
    public required string FromCode { get; init; }
    public required string FromName { get; init; }
    public required string ToCode { get; init; }
    public required string ToName { get; init; }
    public DateTime Departure { get; init; }
    public DateTime Arrival { get; init; }
    public short FromIndex { get; init; }
    public short ToIndex { get; init; }
    public long SegmentMask { get; init; }
    public int DistanceKm { get; init; }

    public required string TravelClass { get; init; }
    public required string Quota { get; init; }
    public required string Status { get; set; }

    public decimal BaseFare { get; init; }
    public decimal TatkalCharge { get; init; }
    public decimal TotalFare { get; init; }

    public DateTimeOffset CreatedAt { get; init; }
    public DateTimeOffset HoldExpiresAt { get; init; }
    public DateTimeOffset? ConfirmedAt { get; set; }

    /// <summary>The payment that confirmed this booking.</summary>
    public Guid? PaymentId { get; set; }
    public DateTimeOffset? ClosedAt { get; set; }

    /// <summary>Total refunded so far through cancellations.</summary>
    public decimal RefundedAmount { get; set; }

    public List<Passenger> Passengers { get; init; } = [];
    public List<Cancellation> Cancellations { get; init; } = [];
}

public sealed class Passenger
{
    public Guid BookingId { get; init; }
    public short Index { get; init; }
    public required string Name { get; init; }
    public short Age { get; init; }
    public required string Gender { get; init; }
    public string? BerthPreference { get; init; }
    public string? Coach { get; set; }
    public short? SeatNo { get; set; }
    public string? Berth { get; set; }

    /// <summary>RAC half (1 or 2) when the passenger holds a shared berth; 0 for a whole berth.</summary>
    public short Share { get; set; }

    /// <summary>Current status: CNF, RAC, WL, or CAN / REL once off the train.</summary>
    public required string Status { get; set; }

    /// <summary>Current RAC or WL number (RAC 3, WL 12); null when confirmed.</summary>
    public int? Position { get; set; }

    /// <summary>Status at booking time, printed on the ticket ("booking status").</summary>
    public required string BookedStatus { get; init; }

    public int? BookedPosition { get; init; }

    /// <summary>Place in the journey's queue: earlier numbers are promoted first.</summary>
    public long? QueueNo { get; set; }
}

/// <summary>One cancellation request: which passengers, what was charged and refunded.</summary>
public sealed class Cancellation
{
    public Guid Id { get; init; } = Guid.CreateVersion7();
    public Guid BookingId { get; init; }
    public required int[] Passengers { get; init; }
    public decimal Charge { get; init; }
    public decimal Refund { get; init; }
    public required string Reason { get; init; }
    public DateTimeOffset CreatedAt { get; init; }
}

public static class BookingStatus
{
    public const string PendingPayment = "PENDING_PAYMENT";
    public const string Confirmed = "CONFIRMED";
    public const string Expired = "EXPIRED";
    public const string Released = "RELEASED";

    /// <summary>Every passenger cancelled after payment.</summary>
    public const string Cancelled = "CANCELLED";
}

public static class PassengerStatus
{
    public const string Confirmed = "CNF";
    public const string Rac = "RAC";
    public const string Waitlisted = "WL";
    public const string Cancelled = "CAN";
    public const string Released = "REL";

    /// <summary>Still travelling or waiting to (not cancelled or released).</summary>
    public static readonly string[] Active = [Confirmed, Rac, Waitlisted];

    /// <summary>Shown (never stored) while the booking awaits payment: the berth is allocated but not yet sold.</summary>
    public const string Held = "HELD";
}

public sealed class BookingDb(DbContextOptions<BookingDb> options) : DbContext(options)
{
    public const string Schema = "booking";

    public DbSet<Journey> Journeys => Set<Journey>();
    public DbSet<Seat> Seats => Set<Seat>();
    public DbSet<Reservation> Bookings => Set<Reservation>();
    public DbSet<Cancellation> Cancellations => Set<Cancellation>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);
        modelBuilder.AddMessagingTables();

        modelBuilder.Entity<Journey>(e =>
        {
            e.ToTable("journeys");
            e.Property(x => x.TrainNumber).HasMaxLength(5);
            e.HasIndex(x => new { x.TrainNumber, x.RunDate }).IsUnique();
        });

        modelBuilder.Entity<Seat>(e =>
        {
            e.ToTable("seat_inventory");
            e.HasKey(x => new { x.JourneyId, x.Coach, x.SeatNo, x.Share });
            e.Property(x => x.Coach).HasMaxLength(4);
            e.Property(x => x.Class).HasMaxLength(2);
            e.Property(x => x.Quota).HasMaxLength(2);
            e.Property(x => x.Berth).HasMaxLength(2);
            e.HasIndex(x => new { x.JourneyId, x.Class, x.Quota });
            e.HasOne<Journey>().WithMany().HasForeignKey(x => x.JourneyId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<Reservation>(e =>
        {
            e.ToTable("bookings");
            e.Property(x => x.Pnr).HasMaxLength(10).IsFixedLength();
            e.HasIndex(x => x.Pnr).IsUnique();
            e.Property(x => x.IdempotencyKey).HasMaxLength(64);
            e.Property(x => x.RequestHash).HasMaxLength(64);
            e.HasIndex(x => new { x.UserId, x.IdempotencyKey }).IsUnique();
            e.HasIndex(x => new { x.UserId, x.CreatedAt });
            // Partial index keeps the hold sweeper's scan tiny.
            e.HasIndex(x => x.HoldExpiresAt).HasFilter($"status = '{BookingStatus.PendingPayment}'");
            e.Property(x => x.TrainNumber).HasMaxLength(5);
            // Wall-clock times as printed on the ticket (IST), not instants.
            e.Property(x => x.Departure).HasColumnType("timestamp without time zone");
            e.Property(x => x.Arrival).HasColumnType("timestamp without time zone");
            e.Property(x => x.TrainName).HasMaxLength(100);
            e.Property(x => x.ContactName).HasMaxLength(100);
            e.Property(x => x.ContactEmail).HasMaxLength(254);
            e.Property(x => x.FromCode).HasMaxLength(6);
            e.Property(x => x.ToCode).HasMaxLength(6);
            e.Property(x => x.FromName).HasMaxLength(100);
            e.Property(x => x.ToName).HasMaxLength(100);
            e.Property(x => x.TravelClass).HasMaxLength(2);
            e.Property(x => x.Quota).HasMaxLength(2);
            e.Property(x => x.Status).HasMaxLength(20);
            e.Property(x => x.BaseFare).HasPrecision(10, 2);
            e.Property(x => x.TatkalCharge).HasPrecision(10, 2);
            e.Property(x => x.TotalFare).HasPrecision(10, 2);
            e.Property(x => x.RefundedAmount).HasPrecision(10, 2);
            e.HasIndex(x => new { x.JourneyId, x.TravelClass });
            e.HasOne<Journey>().WithMany().HasForeignKey(x => x.JourneyId).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(x => x.Passengers).WithOne().HasForeignKey(x => x.BookingId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(x => x.Cancellations).WithOne().HasForeignKey(x => x.BookingId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<Cancellation>(e =>
        {
            e.ToTable("cancellations");
            e.Property(x => x.Charge).HasPrecision(10, 2);
            e.Property(x => x.Refund).HasPrecision(10, 2);
            e.Property(x => x.Reason).HasMaxLength(200);
        });

        modelBuilder.Entity<Passenger>(e =>
        {
            e.ToTable("booking_passengers");
            e.HasKey(x => new { x.BookingId, x.Index });
            e.Property(x => x.Name).HasMaxLength(50);
            e.Property(x => x.Gender).HasMaxLength(1);
            e.Property(x => x.BerthPreference).HasMaxLength(2);
            e.Property(x => x.Coach).HasMaxLength(4);
            e.Property(x => x.Berth).HasMaxLength(2);
            e.Property(x => x.Status).HasMaxLength(4);
            e.Property(x => x.BookedStatus).HasMaxLength(4);
            // The waiting queue of a journey is read in this order on every promotion.
            e.HasIndex(x => x.QueueNo).HasFilter("status IN ('RAC', 'WL')");
        });

        modelBuilder.HasSequence<long>("waitlist_queue");
    }
}

/// <summary>Lets <c>dotnet ef migrations add</c> build the model without the app host.</summary>
internal sealed class BookingDbDesignTimeFactory : IDesignTimeDbContextFactory<BookingDb>
{
    public BookingDb CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<BookingDb>();
        PersistenceExtensions.Configure(options, "Host=localhost;Database=railbook;Username=booking_svc", BookingDb.Schema);
        return new BookingDb(options.Options);
    }
}
