using System.Diagnostics.Metrics;
using RailBook.Booking.Data;

namespace RailBook.Booking.Bookings;

/// <summary>
/// Business counters for dashboards and alerts. Exported through OpenTelemetry
/// (ServiceDefaults subscribes to every "RailBook.*" meter).
/// </summary>
public sealed class BookingMetrics
{
    public const string MeterName = "RailBook.Booking";

    private readonly Counter<long> _created;
    private readonly Counter<long> _passengers;
    private readonly Counter<long> _regret;
    private readonly Counter<long> _closed;
    private readonly Counter<long> _promoted;
    private readonly Counter<long> _cancelledPassengers;

    public BookingMetrics(IMeterFactory meters)
    {
        var meter = meters.Create(MeterName);
        _created = meter.CreateCounter<long>("railbook.bookings.created", "{booking}", "Bookings created (held, awaiting payment).");
        _passengers = meter.CreateCounter<long>("railbook.bookings.passengers", "{passenger}", "Passengers booked, by the status they got at booking time.");
        _regret = meter.CreateCounter<long>("railbook.bookings.regret", "{booking}", "Booking requests turned away because nothing was left.");
        _closed = meter.CreateCounter<long>("railbook.bookings.closed", "{booking}", "Held bookings that were paid, released or expired.");
        _promoted = meter.CreateCounter<long>("railbook.waitlist.promotions", "{passenger}", "RAC/waitlisted passengers moved up a status.");
        _cancelledPassengers = meter.CreateCounter<long>("railbook.bookings.cancelled_passengers", "{passenger}", "Passengers cancelled by customers or at charting.");
    }

    public void Created(Reservation booking)
    {
        var quota = new KeyValuePair<string, object?>("quota", booking.Quota);
        var travelClass = new KeyValuePair<string, object?>("class", booking.TravelClass);
        _created.Add(1, quota, travelClass);
        foreach (var group in booking.Passengers.GroupBy(p => p.Status))
        {
            _passengers.Add(group.Count(), quota, travelClass, new("status", group.Key));
        }
    }

    public void Regret(string quota, string travelClass) =>
        _regret.Add(1, new("quota", quota), new("class", travelClass));

    public void Closed(string outcome, int count = 1)
    {
        if (count > 0)
        {
            _closed.Add(count, new KeyValuePair<string, object?>("outcome", outcome));
        }
    }

    public void Promoted(int moves)
    {
        if (moves > 0)
        {
            _promoted.Add(moves);
        }
    }

    public void Cancelled(int count, string reason) =>
        _cancelledPassengers.Add(count, new KeyValuePair<string, object?>("reason", reason));
}
