using System.Collections.Concurrent;
using MassTransit;
using RailBook.Messaging.Contracts;

namespace RailBook.Booking.Tests;

/// <summary>
/// Records the events booking publishes, as a real subscriber would receive them.
/// The test harness only sees outbox deliveries as raw serialized sends, so a
/// receive endpoint is the reliable way to observe what actually went out.
/// </summary>
public sealed class PublishedEvents
{
    public ConcurrentQueue<BookingConfirmed> Confirmed { get; } = new();
    public ConcurrentQueue<BookingPaymentRejected> Rejected { get; } = new();
    public ConcurrentQueue<BookingCancelled> Cancelled { get; } = new();
    public ConcurrentQueue<BookingStatusChanged> StatusChanged { get; } = new();

    public static async Task<PublishedEvents> ConnectAsync(IBus bus)
    {
        var events = new PublishedEvents();
        var handle = bus.ConnectReceiveEndpoint($"test-sink-{Guid.NewGuid():N}", e =>
        {
            e.Handler<BookingConfirmed>(c =>
            {
                events.Confirmed.Enqueue(c.Message);
                return Task.CompletedTask;
            });
            e.Handler<BookingPaymentRejected>(c =>
            {
                events.Rejected.Enqueue(c.Message);
                return Task.CompletedTask;
            });
            e.Handler<BookingCancelled>(c =>
            {
                events.Cancelled.Enqueue(c.Message);
                return Task.CompletedTask;
            });
            e.Handler<BookingStatusChanged>(c =>
            {
                events.StatusChanged.Enqueue(c.Message);
                return Task.CompletedTask;
            });
        });
        await handle.Ready;
        return events;
    }
}
