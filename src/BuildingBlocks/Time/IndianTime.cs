namespace RailBook.BuildingBlocks.Time;

/// <summary>
/// Railway times are Indian Standard Time. IST has a fixed +05:30 offset and
/// no DST, so a fixed offset is exact and avoids needing tzdata in the
/// (chiseled) container images.
/// </summary>
public static class IndianTime
{
    public static readonly TimeSpan Offset = TimeSpan.FromHours(5.5);

    public static DateTimeOffset Now(TimeProvider clock) => clock.GetUtcNow().ToOffset(Offset);

    public static DateOnly Today(TimeProvider clock) => DateOnly.FromDateTime(Now(clock).DateTime);
}
