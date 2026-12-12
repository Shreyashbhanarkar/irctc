namespace RailBook.Messaging.Contracts;

// Integration events. Published through each service's transactional outbox,
// so an event exists if and only if the state change that caused it committed.
// Consumers are idempotent (inbox de-duplication or conditional updates).

/// <summary>The gateway captured money for a booking. Booking decides whether it can still be honoured.</summary>
public sealed record PaymentSucceeded(
    Guid PaymentId,
    Guid BookingId,
    string Pnr,
    decimal Amount,
    string TransactionId,
    DateTimeOffset PaidAt);

/// <summary>A held booking became a ticket.</summary>
public sealed record BookingConfirmed(
    Guid BookingId,
    string Pnr,
    Guid PaymentId,
    string ContactName,
    string ContactEmail,
    string TrainNumber,
    string TrainName,
    string FromCode,
    string FromName,
    string ToCode,
    string ToName,
    DateTime Departure,
    DateTime Arrival,
    string TravelClass,
    string Quota,
    decimal TotalFare,
    IReadOnlyList<TicketPassenger> Passengers);

/// <param name="Status">CNF, RAC, WL or CAN.</param>
/// <param name="Position">RAC or WL number while waiting.</param>
public sealed record TicketPassenger(int Number, string Name, int Age, string Gender, string Status, string? Coach, int? Seat, string? Berth, int? Position = null);

/// <summary>Money arrived for a booking that can no longer be confirmed (hold expired or released): refund it.</summary>
public sealed record BookingPaymentRejected(Guid PaymentId, Guid BookingId, string Pnr, string Reason);

/// <summary>
/// Money went back to the customer.
/// <paramref name="CancellationId"/> is set when the refund is for a ticket
/// cancellation (the customer already has a cancellation email for it).
/// </summary>
public sealed record PaymentRefunded(
    Guid PaymentId,
    string Pnr,
    decimal Amount,
    string RefundId,
    string Reason,
    string ContactName,
    string ContactEmail,
    Guid? CancellationId = null);

/// <summary>
/// Some or all passengers of a paid booking were cancelled, by the customer
/// or automatically (still waitlisted when the chart was prepared).
/// Payment refunds <paramref name="Refund"/>, keyed on <paramref name="CancellationId"/>.
/// </summary>
public sealed record BookingCancelled(
    Guid CancellationId,
    Guid BookingId,
    string Pnr,
    Guid? PaymentId,
    decimal Refund,
    decimal Charge,
    string Reason,
    bool FullyCancelled,
    IReadOnlyList<int> Passengers,
    string ContactName,
    string ContactEmail,
    string TrainNumber,
    string TrainName,
    DateTime Departure);

/// <summary>Waiting passengers on a paid booking moved up (WL to RAC, RAC or WL to a confirmed berth).</summary>
public sealed record BookingStatusChanged(
    Guid ChangeId,
    Guid BookingId,
    string Pnr,
    string ContactName,
    string ContactEmail,
    string TrainNumber,
    string TrainName,
    string FromCode,
    string ToCode,
    DateTime Departure,
    string TravelClass,
    IReadOnlyList<TicketPassenger> Passengers);
