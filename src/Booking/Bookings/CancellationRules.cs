using RailBook.Booking.Data;
using RailBook.Booking.Inventory;
using RailBook.BuildingBlocks.Errors;

namespace RailBook.Booking.Bookings;

public sealed record PassengerRefund(int Number, string Status, decimal Fare, decimal Charge, decimal Refund);

public sealed record CancellationQuote(IReadOnlyList<PassengerRefund> Passengers)
{
    public decimal Fare => Passengers.Sum(p => p.Fare);
    public decimal Charge => Passengers.Sum(p => p.Charge);
    public decimal Refund => Passengers.Sum(p => p.Refund);
}

/// <summary>
/// What a cancellation costs, per passenger, modelled on the Indian Railways
/// refund rules (simplified):
/// <list type="bullet">
/// <item>Confirmed, 48 h or more before departure: a flat charge per class.</item>
/// <item>Confirmed, 48 h to 12 h: 25% of the fare (at least the flat charge).</item>
/// <item>Confirmed, 12 h to chart preparation (4 h): 50% (at least the flat charge).</item>
/// <item>Confirmed Tatkal: no refund at any time.</item>
/// <item>RAC or waitlisted: a small clerkage charge, until 30 minutes before departure.</item>
/// <item>Confirmed berths cannot be cancelled online once the chart is prepared.</item>
/// </list>
/// Times are measured to departure from the passenger's boarding station.
/// </summary>
public static class CancellationRules
{
    private static readonly Dictionary<string, decimal> FlatCharges = new(StringComparer.OrdinalIgnoreCase)
    {
        ["1A"] = 240,
        ["EC"] = 240,
        ["2A"] = 200,
        ["3A"] = 180,
        ["3E"] = 180,
        ["CC"] = 180,
        ["SL"] = 120,
        ["2S"] = 60,
    };

    public const decimal Clerkage = 60;

    public static readonly TimeSpan WaitlistCutoff = TimeSpan.FromMinutes(30);

    public static decimal FlatCharge(string travelClass) => FlatCharges.GetValueOrDefault(travelClass, 120);

    public static CancellationQuote Quote(Reservation booking, IReadOnlyCollection<Passenger> passengers, DateTimeOffset now, TimeSpan chartLead)
    {
        var departure = BookingRules.AsIst(booking.Departure);
        var left = departure - now;
        var fare = booking.BaseFare + booking.TatkalCharge;
        var flat = FlatCharge(booking.TravelClass);

        var lines = new List<PassengerRefund>(passengers.Count);
        foreach (var p in passengers.OrderBy(p => p.Index))
        {
            decimal charge;
            if (p.Status == PassengerStatus.Confirmed)
            {
                if (left <= chartLead)
                {
                    throw AppException.Conflict("chart_prepared",
                        "The reservation chart has been prepared, so confirmed berths can no longer be cancelled online.");
                }
                charge = booking.Quota == Quotas.Tatkal ? fare
                    : left >= TimeSpan.FromHours(48) ? flat
                    : left >= TimeSpan.FromHours(12) ? Math.Max(flat, Percent(fare, 25))
                    : Math.Max(flat, Percent(fare, 50));
            }
            else
            {
                if (left <= WaitlistCutoff)
                {
                    throw AppException.Conflict("too_late",
                        "RAC and waitlisted tickets can be cancelled until 30 minutes before departure.");
                }
                charge = Clerkage;
            }

            charge = Math.Min(charge, fare);
            lines.Add(new PassengerRefund(p.Index, p.Status, fare, charge, fare - charge));
        }
        return new CancellationQuote(lines);
    }

    /// <summary>Still waitlisted when the chart is prepared: cancelled for the passenger, refunded in full.</summary>
    public static CancellationQuote ChartRefund(Reservation booking, IReadOnlyCollection<Passenger> passengers)
    {
        var fare = booking.BaseFare + booking.TatkalCharge;
        return new CancellationQuote(passengers.OrderBy(p => p.Index)
            .Select(p => new PassengerRefund(p.Index, p.Status, fare, 0, fare)).ToList());
    }

    private static decimal Percent(decimal fare, int percent) => Math.Round(fare * percent / 100m, 0, MidpointRounding.AwayFromZero);
}
