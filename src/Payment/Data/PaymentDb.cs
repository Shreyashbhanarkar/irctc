using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using RailBook.BuildingBlocks.Persistence;
using RailBook.Messaging;

namespace RailBook.Payment.Data;

/// <summary>One attempt to pay for one booking through the gateway.</summary>
public sealed class Payment
{
    public Guid Id { get; init; } = Guid.CreateVersion7();
    public Guid BookingId { get; init; }
    public required string Pnr { get; init; }
    public Guid UserId { get; init; }
    public decimal Amount { get; init; }
    public string Currency { get; init; } = "INR";
    public required string Status { get; set; }
    public required string GatewayOrderId { get; init; }
    public string? TransactionId { get; set; }

    /// <summary>Total given back so far (cancellations can refund part of a payment).</summary>
    public decimal RefundedAmount { get; set; }

    public string? FailureReason { get; set; }
    public required string ContactName { get; init; }
    public required string ContactEmail { get; init; }
    public DateTimeOffset CreatedAt { get; init; }
    public DateTimeOffset HoldExpiresAt { get; init; }
    public DateTimeOffset? PaidAt { get; set; }
    public DateTimeOffset? RefundedAt { get; set; }
}

/// <summary>Money given back for one reason. <see cref="Key"/> makes each refund happen once.</summary>
public sealed class Refund
{
    public Guid Id { get; init; } = Guid.CreateVersion7();
    public Guid PaymentId { get; init; }
    public required string Key { get; init; }
    public decimal Amount { get; init; }
    public required string GatewayRefundId { get; init; }
    public required string Reason { get; init; }
    public DateTimeOffset CreatedAt { get; init; }
}

public static class PaymentStatus
{
    public const string Created = "CREATED";
    public const string Succeeded = "SUCCEEDED";
    public const string Failed = "FAILED";
    public const string PartiallyRefunded = "PARTIALLY_REFUNDED";
    public const string Refunded = "REFUNDED";
}

/// <summary>
/// State of the simulated payment provider. In production this lives at the
/// provider; it shares this database only because the mock runs in-process.
/// </summary>
public sealed class MockGatewayOrder
{
    public required string Id { get; init; }
    public decimal Amount { get; init; }
    public required string Reference { get; init; }
    public required string ReturnUrl { get; init; }
    public required string Status { get; set; }
    public string? TransactionId { get; set; }
    public string? Method { get; set; }
    public decimal RefundedAmount { get; set; }
    public DateTimeOffset CreatedAt { get; init; }
    public DateTimeOffset? CompletedAt { get; set; }
}

public sealed class PaymentDb(DbContextOptions<PaymentDb> options) : DbContext(options)
{
    public const string Schema = "payment";

    public DbSet<Payment> Payments => Set<Payment>();
    public DbSet<Refund> Refunds => Set<Refund>();
    public DbSet<MockGatewayOrder> MockGatewayOrders => Set<MockGatewayOrder>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);
        modelBuilder.AddMessagingTables();

        modelBuilder.Entity<Payment>(e =>
        {
            e.ToTable("payments");
            e.Property(x => x.Pnr).HasMaxLength(10).IsFixedLength();
            e.Property(x => x.Amount).HasPrecision(10, 2);
            e.Property(x => x.Currency).HasMaxLength(3);
            e.Property(x => x.Status).HasMaxLength(20);
            e.Property(x => x.GatewayOrderId).HasMaxLength(40);
            e.Property(x => x.TransactionId).HasMaxLength(40);
            e.Property(x => x.RefundedAmount).HasPrecision(10, 2);
            e.Property(x => x.FailureReason).HasMaxLength(200);
            e.Property(x => x.ContactName).HasMaxLength(100);
            e.Property(x => x.ContactEmail).HasMaxLength(254);
            e.HasIndex(x => x.GatewayOrderId).IsUnique();
            // The gateway's transaction id is the idempotency key for captures.
            e.HasIndex(x => x.TransactionId).IsUnique();
            e.HasIndex(x => x.BookingId);
        });

        modelBuilder.Entity<Refund>(e =>
        {
            e.ToTable("refunds");
            e.Property(x => x.Key).HasMaxLength(60);
            e.HasIndex(x => x.Key).IsUnique();
            e.Property(x => x.Amount).HasPrecision(10, 2);
            e.Property(x => x.GatewayRefundId).HasMaxLength(40);
            e.Property(x => x.Reason).HasMaxLength(200);
            e.HasOne<Payment>().WithMany().HasForeignKey(x => x.PaymentId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<MockGatewayOrder>(e =>
        {
            e.ToTable("mock_gateway_orders");
            e.Property(x => x.Id).HasMaxLength(40);
            e.Property(x => x.Amount).HasPrecision(10, 2);
            e.Property(x => x.Reference).HasMaxLength(40);
            e.Property(x => x.ReturnUrl).HasMaxLength(200);
            e.Property(x => x.Status).HasMaxLength(20);
            e.Property(x => x.TransactionId).HasMaxLength(40);
            e.Property(x => x.Method).HasMaxLength(12);
            e.Property(x => x.RefundedAmount).HasPrecision(10, 2);
        });
    }
}

/// <summary>Lets <c>dotnet ef migrations add</c> build the model without the app host.</summary>
internal sealed class PaymentDbDesignTimeFactory : IDesignTimeDbContextFactory<PaymentDb>
{
    public PaymentDb CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<PaymentDb>();
        PersistenceExtensions.Configure(options, "Host=localhost;Database=design_time", PaymentDb.Schema);
        return new PaymentDb(options.Options);
    }
}
