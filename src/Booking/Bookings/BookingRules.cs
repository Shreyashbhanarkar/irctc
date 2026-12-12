using System.Security.Cryptography;
using RailBook.Booking.Catalog;
using RailBook.Booking.Endpoints;
using RailBook.Booking.Inventory;
using RailBook.BuildingBlocks.Errors;

namespace RailBook.Booking.Bookings;

public sealed class BookingOptions
{
    public const string Section = "Booking";
    public int HoldMinutes { get; set; } = 10;
    public int SweepSeconds { get; set; } = 15;

    /// <summary>Longest waiting list per journey, class and quota; beyond it the answer is "regret".</summary>
    public int WaitlistLimit { get; set; } = 200;

    /// <summary>The reservation chart is prepared this long before the train leaves the boarding station.</summary>
    public int ChartHours { get; set; } = 4;
}

public static class BookingRules
{
    public const int MaxPassengers = 6;
    public const int MaxTatkalPassengers = 4;
    public const int MaxSeniorPassengers = 2;

    private static readonly TimeSpan Ist = TimeSpan.FromHours(5.5);

    /// <summary>Tatkal: (share of base fare, minimum, maximum) per passenger.</summary>
    private static readonly Dictionary<string, (decimal Share, decimal Min, decimal Max)> TatkalCharges = new(StringComparer.OrdinalIgnoreCase)
    {
        ["2S"] = (0.10m, 10, 15),
        ["SL"] = (0.30m, 100, 200),
        ["CC"] = (0.30m, 125, 225),
        ["3E"] = (0.30m, 275, 375),
        ["3A"] = (0.30m, 300, 400),
        ["2A"] = (0.30m, 400, 500),
        ["EC"] = (0.30m, 400, 500),
    };

    public static DateTimeOffset AsIst(DateTime local) => new(DateTime.SpecifyKind(local, DateTimeKind.Unspecified), Ist);

    /// <summary>Tatkal opens the day before the train leaves its origin: 10:00 for AC, 11:00 for non-AC.</summary>
    public static DateTimeOffset TatkalOpensAt(JourneyQuote quote) =>
        new(quote.RunDate.AddDays(-1).ToDateTime(new TimeOnly(quote.IsAc ? 10 : 11, 0)), Ist);

    public static decimal TatkalCharge(string travelClass, decimal baseFare)
    {
        if (!TatkalCharges.TryGetValue(travelClass, out var rule))
        {
            return 0;
        }
        var charge = Math.Clamp(baseFare * rule.Share, rule.Min, rule.Max);
        return Math.Ceiling(charge / 5m) * 5m;
    }

    /// <summary>Checks that depend on the journey (class, timings) and on passengers as a group.</summary>
    public static void Validate(CreateBookingRequest request, JourneyQuote quote, DateTimeOffset now)
    {
        if (AsIst(quote.Departure) <= now)
        {
            throw AppException.Validation("departed", "This train has already left the boarding station.");
        }

        var quota = request.Quota;
        if (!CoachLayouts.Offers(quote.TravelClass, quota))
        {
            throw AppException.Validation("quota_not_offered", $"{Quotas.Names[quota]} quota is not available in {quote.TravelClass}.");
        }

        var passengers = request.Passengers;
        switch (quota)
        {
            case Quotas.Tatkal:
                if (passengers.Count > MaxTatkalPassengers)
                {
                    throw AppException.Validation("too_many_passengers", $"Tatkal allows up to {MaxTatkalPassengers} passengers per booking.");
                }
                var opens = TatkalOpensAt(quote);
                if (now < opens)
                {
                    throw AppException.Validation("tatkal_not_open",
                        $"Tatkal booking for this train opens on {opens:dd MMM} at {opens:HH:mm} IST.");
                }
                break;

            case Quotas.Ladies:
                if (passengers.Any(p => p.Gender != "F"))
                {
                    throw AppException.Validation("ladies_quota", "Ladies quota is for female passengers only.");
                }
                break;

            case Quotas.Senior:
                if (passengers.Count > MaxSeniorPassengers)
                {
                    throw AppException.Validation("too_many_passengers", $"Senior citizen quota allows up to {MaxSeniorPassengers} passengers per booking.");
                }
                if (passengers.Any(p => p.Age < (p.Gender == "F" ? 58 : 60)))
                {
                    throw AppException.Validation("senior_quota", "Senior citizen quota is for women aged 58+ and men aged 60+.");
                }
                break;
        }

        var layout = CoachLayouts.ByClass[quote.TravelClass];
        var invalid = passengers.FirstOrDefault(p => p.BerthPreference is { } pref && !layout.Pattern.Contains(pref));
        if (invalid is not null)
        {
            throw AppException.Validation("invalid_preference",
                $"{Berths.Names.GetValueOrDefault(invalid.BerthPreference!, invalid.BerthPreference!)} berth is not available in {quote.TravelClass}.");
        }
    }
}

public static class Pnr
{
    /// <summary>10 digits, never starting with 0. Uniqueness is enforced by the database.</summary>
    public static string Next() =>
        $"{RandomNumberGenerator.GetInt32(1, 10)}{RandomNumberGenerator.GetInt32(0, 1_000_000_000):D9}";
}
