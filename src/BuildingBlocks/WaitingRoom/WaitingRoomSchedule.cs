using RailBook.BuildingBlocks.Time;

namespace RailBook.BuildingBlocks.WaitingRoom;

/// <summary>An open waiting room: <see cref="Id"/> names one window on one day ("tatkal-ac:2026-12-13").</summary>
public sealed record ActiveWindow(string Id, string Name, DateTimeOffset OpensAt, DateTimeOffset ClosesAt);

public static class WaitingRoomSchedule
{
    public const string AlwaysOnName = "always-on";

    /// <summary>The window open at <paramref name="now"/>, or null when bookings flow freely.</summary>
    public static ActiveWindow? Active(WaitingRoomOptions options, DateTimeOffset now)
    {
        if (!options.Enabled)
        {
            return null;
        }

        var ist = now.ToOffset(IndianTime.Offset);
        var today = DateOnly.FromDateTime(ist.DateTime);

        foreach (var window in options.EffectiveWindows)
        {
            var opens = new DateTimeOffset(today.ToDateTime(window.Opens), IndianTime.Offset);
            var start = opens.AddMinutes(-window.LeadMinutes);
            var end = opens.AddMinutes(window.DurationMinutes);
            if (ist >= start && ist < end)
            {
                return new ActiveWindow($"{window.Name}:{today:yyyy-MM-dd}", window.Name, opens, end);
            }
        }

        if (options.AlwaysOn)
        {
            var midnight = new DateTimeOffset(today.ToDateTime(TimeOnly.MinValue), IndianTime.Offset);
            return new ActiveWindow($"{AlwaysOnName}:{today:yyyy-MM-dd}", AlwaysOnName, midnight, midnight.AddDays(1));
        }

        return null;
    }

    /// <summary>The next window to open after <paramref name="now"/> (for "the queue opens at ..." messages).</summary>
    public static DateTimeOffset? NextOpening(WaitingRoomOptions options, DateTimeOffset now)
    {
        if (!options.Enabled)
        {
            return null;
        }

        var ist = now.ToOffset(IndianTime.Offset);
        var today = DateOnly.FromDateTime(ist.DateTime);
        return options.EffectiveWindows
            .SelectMany(w => new[] { today, today.AddDays(1) }
                .Select(d => new DateTimeOffset(d.ToDateTime(w.Opens), IndianTime.Offset).AddMinutes(-w.LeadMinutes)))
            .Where(start => start > ist)
            .Order()
            .Cast<DateTimeOffset?>()
            .FirstOrDefault();
    }
}
