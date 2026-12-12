namespace RailBook.Booking.Inventory;

public sealed class InventoryOptions
{
    public const string Section = "Inventory";

    /// <summary>Coaches of each class in a rake (e.g. SL = 8 means S1..S8).</summary>
    public Dictionary<string, int> Coaches { get; init; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Share of each class's berths set aside per quota; the rest is General (GN).</summary>
    public Dictionary<string, double> Quotas { get; init; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Side-lower berths per coach kept for RAC (two passengers share each)
    /// instead of being sold whole. Only classes with side berths have RAC.
    /// </summary>
    public Dictionary<string, int> RacBerths { get; init; } = new(StringComparer.OrdinalIgnoreCase);
}

/// <param name="Prefix">Coach prefix as painted on the coach: S1, B2, A1...</param>
/// <param name="Pattern">Berth types repeating along the coach (one bay / row).</param>
public sealed record CoachLayout(string Class, string Prefix, int Seats, IReadOnlyList<string> Pattern, bool IsSleeper)
{
    public string BerthAt(int seatNo) => Pattern[(seatNo - 1) % Pattern.Count];
}

public static class Quotas
{
    public const string General = "GN";
    public const string Tatkal = "TQ";
    public const string Ladies = "LD";
    public const string Senior = "SS";

    /// <summary>
    /// Not a quota anyone books: the pool of RAC half-berths, reachable only
    /// from General quota once its berths are gone.
    /// </summary>
    public const string Rac = "RC";

    public static readonly IReadOnlyList<string> All = [General, Tatkal, Ladies, Senior];

    /// <summary>Quotas that waitlist once full; Ladies and Senior Citizen simply close.</summary>
    public static bool HasWaitlist(string quota) => quota is General or Tatkal;

    public static readonly IReadOnlyDictionary<string, string> Names = new Dictionary<string, string>
    {
        [General] = "General",
        [Tatkal] = "Tatkal",
        [Ladies] = "Ladies",
        [Senior] = "Senior Citizen",
    };
}

public static class Berths
{
    public static readonly IReadOnlyDictionary<string, string> Names = new Dictionary<string, string>
    {
        ["LB"] = "Lower",
        ["MB"] = "Middle",
        ["UB"] = "Upper",
        ["SL"] = "Side lower",
        ["SU"] = "Side upper",
        ["WS"] = "Window",
        ["MS"] = "Middle",
        ["AS"] = "Aisle",
    };
}

public static class CoachLayouts
{
    // Bays as found on LHB rakes: 8-berth bays for 3-tier, 6 for 2-tier, 4-berth cabins in 1A.
    private static readonly string[] ThreeTier = ["LB", "MB", "UB", "LB", "MB", "UB", "SL", "SU"];

    public static readonly IReadOnlyDictionary<string, CoachLayout> ByClass = new[]
    {
        new CoachLayout("1A", "H", 24, ["LB", "UB"], true),
        new CoachLayout("2A", "A", 48, ["LB", "UB", "LB", "UB", "SL", "SU"], true),
        new CoachLayout("3A", "B", 72, ThreeTier, true),
        new CoachLayout("3E", "M", 80, ThreeTier, true),
        new CoachLayout("SL", "S", 72, ThreeTier, true),
        new CoachLayout("EC", "E", 56, ["WS", "AS", "AS", "WS"], false),
        new CoachLayout("CC", "C", 75, ["WS", "MS", "AS", "AS", "WS"], false),
        new CoachLayout("2S", "D", 108, ["WS", "MS", "AS", "AS", "MS", "WS"], false),
    }.ToDictionary(l => l.Class, StringComparer.OrdinalIgnoreCase);

    /// <summary>Classes that never carry a quota (no Tatkal in 1A, for example).</summary>
    private static readonly Dictionary<string, HashSet<string>> Excluded = new(StringComparer.OrdinalIgnoreCase)
    {
        ["1A"] = [Quotas.Tatkal, Quotas.Ladies, Quotas.Senior],
        ["EC"] = [Quotas.Ladies],
    };

    public static bool Offers(string travelClass, string quota) =>
        quota == Quotas.General || !(Excluded.TryGetValue(travelClass, out var excluded) && excluded.Contains(quota));
}

public sealed record SeatSpec(string Class, string Coach, short CoachOrder, short SeatNo, string Berth, string Quota, short Share = 0);

/// <summary>Builds the full seat list for one journey. Deterministic for a given train and configuration.</summary>
public static class SeatPlan
{
    public static IReadOnlyList<SeatSpec> Build(IEnumerable<string> classes, InventoryOptions options)
    {
        var seats = new List<SeatSpec>();
        short order = 0;
        foreach (var travelClass in classes)
        {
            if (!CoachLayouts.ByClass.TryGetValue(travelClass, out var layout))
            {
                continue;
            }

            var coachCount = options.Coaches.GetValueOrDefault(layout.Class, 1);
            var racPerCoach = HasRac(layout) ? options.RacBerths.GetValueOrDefault(layout.Class, 0) : 0;
            var classSeats = new List<(string Coach, short Order, short SeatNo, string Berth)>();
            for (var c = 1; c <= coachCount; c++)
            {
                order++;
                var coach = $"{layout.Prefix}{c}";
                var rac = 0;
                for (short n = 1; n <= layout.Seats; n++)
                {
                    var berth = layout.BerthAt(n);
                    if (berth == "SL" && rac < racPerCoach)
                    {
                        // A RAC berth is two half-berth rows; each RAC passenger takes one.
                        seats.Add(new SeatSpec(layout.Class, coach, order, n, berth, Quotas.Rac, 1));
                        seats.Add(new SeatSpec(layout.Class, coach, order, n, berth, Quotas.Rac, 2));
                        rac++;
                        continue;
                    }
                    classSeats.Add((coach, order, n, berth));
                }
            }

            var quotas = AssignQuotas(classSeats.Select(s => s.Berth).ToList(), layout, options);
            seats.AddRange(classSeats.Select((s, i) => new SeatSpec(layout.Class, s.Coach, s.Order, s.SeatNo, s.Berth, quotas[i])));
        }
        return seats;
    }

    public static bool HasRac(CoachLayout layout) => layout.Pattern.Contains("SL");

    /// <summary>
    /// Tatkal comes off the back of the rake, Senior Citizen takes lower berths
    /// (any seat in chair cars), Ladies a block at the front; the rest is General.
    /// </summary>
    private static string[] AssignQuotas(List<string> berths, CoachLayout layout, InventoryOptions options)
    {
        var quotas = Enumerable.Repeat(Quotas.General, berths.Count).ToArray();
        int Count(string quota) => CoachLayouts.Offers(layout.Class, quota)
            ? (int)Math.Round(berths.Count * options.Quotas.GetValueOrDefault(quota, 0))
            : 0;

        var tatkal = Count(Quotas.Tatkal);
        for (var i = berths.Count - 1; i >= 0 && tatkal > 0; i--, tatkal--)
        {
            quotas[i] = Quotas.Tatkal;
        }

        var senior = Count(Quotas.Senior);
        for (var i = 0; i < berths.Count && senior > 0; i++)
        {
            if (quotas[i] == Quotas.General && (!layout.IsSleeper || berths[i] == "LB"))
            {
                quotas[i] = Quotas.Senior;
                senior--;
            }
        }

        var ladies = Count(Quotas.Ladies);
        for (var i = 0; i < berths.Count && ladies > 0; i++)
        {
            if (quotas[i] == Quotas.General)
            {
                quotas[i] = Quotas.Ladies;
                ladies--;
            }
        }

        return quotas;
    }
}

public static class SegmentMask
{
    public const int MaxSegments = 63;

    /// <summary>Bits for segments [fromIndex, toIndex): stop indices on the train's route.</summary>
    public static long For(int fromIndex, int toIndex)
    {
        if (fromIndex < 0 || toIndex <= fromIndex || toIndex > MaxSegments)
        {
            throw new ArgumentOutOfRangeException(nameof(toIndex), $"Invalid segment range {fromIndex}..{toIndex}.");
        }
        var width = toIndex - fromIndex;
        return ((1L << width) - 1) << fromIndex;
    }
}
