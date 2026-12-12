namespace RailBook.BuildingBlocks.WaitingRoom;

/// <summary>
/// Shared by the gateway (which enforces admission) and the waiting-room
/// service (which hands out passes), so both agree on when the room is open.
/// </summary>
public sealed class WaitingRoomOptions
{
    public const string Section = "WaitingRoom";

    private static readonly SaleWindow[] TatkalWindows =
    [
        new() { Name = "tatkal-ac", Opens = new TimeOnly(10, 0) },
        new() { Name = "tatkal-non-ac", Opens = new TimeOnly(11, 0) },
    ];

    /// <summary>Turns the waiting room off entirely.</summary>
    public bool Enabled { get; init; } = true;

    /// <summary>
    /// Daily sale openings that get a waiting room. Unset means the Tatkal openings,
    /// 10:00 (AC) and 11:00 (non-AC) IST. (A null default, because the configuration
    /// binder appends to a pre-filled list instead of replacing it.)
    /// </summary>
    public List<SaleWindow>? Windows { get; init; }

    public IReadOnlyList<SaleWindow> EffectiveWindows => Windows is { Count: > 0 } ? Windows : TatkalWindows;

    /// <summary>Keeps the room open all day (load tests, demos).</summary>
    public bool AlwaysOn { get; init; }

    /// <summary>HMAC key for admission passes. Must be the same in the gateway and the waiting room.</summary>
    public string PassSecret { get; init; } = "";

    /// <summary>How long an admission pass lets its holder create bookings.</summary>
    public int PassMinutes { get; init; } = 10;

    /// <summary>Users let through per second across all replicas.</summary>
    public int AdmitPerSecond { get; init; } = 50;
}

public sealed class SaleWindow
{
    public string Name { get; init; } = "";

    /// <summary>Opening time, IST.</summary>
    public TimeOnly Opens { get; init; }

    /// <summary>The room opens this many minutes early so arrivals before the opening queue fairly.</summary>
    public int LeadMinutes { get; init; } = 5;

    /// <summary>How long after opening the room stays up.</summary>
    public int DurationMinutes { get; init; } = 30;
}
