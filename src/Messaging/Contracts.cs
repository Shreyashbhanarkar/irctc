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

public sealed record TicketPassenger(int Number, string Name, int Age, string Gender, string Status, string? Coach, int? Seat, string? Berth);

/// <summary>Money arrived for a booking that can no longer be confirmed (hold expired or released): refund it.</summary>
public sealed record BookingPaymentRejected(Guid PaymentId, Guid BookingId, string Pnr, string Reason);

/// <summary>Money went back to the customer.</summary>
public sealed record PaymentRefunded(
    Guid PaymentId,
    string Pnr,
    decimal Amount,
    string RefundId,
    string Reason,
    string ContactName,
    string ContactEmail);
