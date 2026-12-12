namespace RailBook.Catalog.Search;

public sealed record TravelClass(string Code, string Name, decimal PerKm, int MinKm, decimal Reservation, decimal Superfast, bool IsAc);

/// <summary>
/// Approximate fare model shaped like Indian Railways' published structure:
/// per-km base with a minimum chargeable distance, reservation charge,
/// superfast surcharge, 5% GST on AC classes, rounded up to the next ₹5.
/// Not the official fare table.
/// </summary>
public static class Fares
{
    public static readonly IReadOnlyDictionary<string, TravelClass> Classes = new[]
    {
        new TravelClass("1A", "AC First Class", 3.55m, 300, 60, 75, true),
        new TravelClass("2A", "AC 2 Tier", 2.10m, 300, 50, 45, true),
        new TravelClass("3A", "AC 3 Tier", 1.45m, 300, 40, 45, true),
        new TravelClass("3E", "AC 3 Economy", 1.30m, 300, 40, 45, true),
        new TravelClass("EC", "Executive Chair Car", 2.30m, 100, 60, 75, true),
        new TravelClass("CC", "AC Chair Car", 1.10m, 100, 40, 45, true),
        new TravelClass("SL", "Sleeper", 0.55m, 200, 20, 30, false),
        new TravelClass("2S", "Second Sitting", 0.30m, 50, 15, 15, false),
    }.ToDictionary(c => c.Code, StringComparer.OrdinalIgnoreCase);

    /// <summary>Premium trains include catering and carry a higher base.</summary>
    private static readonly HashSet<string> PremiumTypes = new(StringComparer.OrdinalIgnoreCase) { "Rajdhani", "Shatabdi", "Duronto", "Vande Bharat" };

    private static readonly HashSet<string> SuperfastTypes = new(StringComparer.OrdinalIgnoreCase) { "Rajdhani", "Shatabdi", "Duronto", "Vande Bharat", "Superfast" };

    public static decimal Calculate(string classCode, string trainType, int distanceKm)
    {
        var c = Classes[classCode];
        var km = Math.Max(distanceKm, c.MinKm);
        var fare = km * c.PerKm;
        if (PremiumTypes.Contains(trainType))
        {
            fare *= 1.25m;
        }
        fare += c.Reservation;
        if (SuperfastTypes.Contains(trainType))
        {
            fare += c.Superfast;
        }
        if (c.IsAc)
        {
            fare *= 1.05m;
        }
        return Math.Ceiling(fare / 5m) * 5m;
    }
}
