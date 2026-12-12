using System.ComponentModel.DataAnnotations;
using RailBook.Booking.Data;
using RailBook.Booking.Inventory;

namespace RailBook.Booking.Endpoints;

public sealed class CreateBookingRequest
{
    [Required(ErrorMessage = "Choose a train."), RegularExpression("^[0-9]{5}$", ErrorMessage = "Train number has 5 digits.")]
    public string Train { get; init; } = "";

    [Required(ErrorMessage = "Choose a journey date.")]
    public DateOnly? Date { get; init; }

    [Required(ErrorMessage = "Choose a boarding station."), RegularExpression("^[A-Za-z]{1,6}$", ErrorMessage = "Unknown station code.")]
    public string From { get; init; } = "";

    [Required(ErrorMessage = "Choose a destination."), RegularExpression("^[A-Za-z]{1,6}$", ErrorMessage = "Unknown station code.")]
    public string To { get; init; } = "";

    [Required(ErrorMessage = "Choose a class."), RegularExpression("^(1A|2A|3A|3E|SL|CC|EC|2S)$", ErrorMessage = "Unknown class.")]
    public string Class { get; init; } = "";

    [RegularExpression("^(GN|TQ|LD|SS)$", ErrorMessage = "Unknown quota.")]
    public string Quota { get; init; } = Quotas.General;

    [Required(ErrorMessage = "Add at least one passenger.")]
    [MinLength(1, ErrorMessage = "Add at least one passenger.")]
    [MaxLength(Bookings.BookingRules.MaxPassengers, ErrorMessage = "A booking can have at most 6 passengers.")]
    public List<PassengerRequest> Passengers { get; init; } = [];

    /// <summary>Book only if every passenger gets a confirmed berth (no RAC or waitlist).</summary>
    public bool OnlyIfConfirmed { get; init; }
}

public sealed class CancelRequest
{
    /// <summary>Passenger numbers to cancel; empty cancels everyone still travelling.</summary>
    public List<int>? Passengers { get; init; }
}

public sealed class PassengerRequest
{
    [Required(ErrorMessage = "Enter the passenger's name.")]
    [StringLength(50, MinimumLength = 2, ErrorMessage = "Name must be 2 to 50 characters.")]
    [RegularExpression(@"^[A-Za-z][A-Za-z .']*$", ErrorMessage = "Use letters, spaces, dots and apostrophes only.")]
    public string Name { get; init; } = "";

    [Range(5, 125, ErrorMessage = "Passengers must be 5 or older; children under 5 travel without a ticket.")]
    public int Age { get; init; }

    [Required(ErrorMessage = "Choose a gender."), RegularExpression("^[MFT]$", ErrorMessage = "Choose a gender.")]
    public string Gender { get; init; } = "";

    [RegularExpression("^(LB|MB|UB|SL|SU|WS|MS|AS)$", ErrorMessage = "Unknown berth preference.")]
    public string? BerthPreference { get; init; }
}

public sealed record StationResponse(string Code, string Name);

/// <param name="Status">CNF, RAC, WL, CAN or REL now (HELD for an unpaid berth).</param>
/// <param name="Position">RAC or WL number now.</param>
/// <param name="BookedStatus">Status when booked, as printed on the ticket.</param>
public sealed record PassengerResponse(
    int Number, string? Name, int? Age, string? Gender,
    string Status, int? Position, string BookedStatus, int? BookedPosition,
    string? Coach, int? Seat, string? Berth, string? BerthName);

public sealed record CancellationResponse(Guid Id, IReadOnlyList<int> Passengers, decimal Charge, decimal Refund, string Reason, DateTimeOffset CancelledAt);

public sealed record CancellationQuoteResponse(string Pnr, IReadOnlyList<PassengerRefundResponse> Passengers, decimal Fare, decimal Charge, decimal Refund);

public sealed record PassengerRefundResponse(int Number, string Status, decimal Fare, decimal Charge, decimal Refund);

public sealed record FareResponse(decimal BaseFare, decimal TatkalCharge, int Passengers, decimal Total);

public sealed record BookingResponse(
    string Pnr,
    string Status,
    string TrainNumber,
    string TrainName,
    DateOnly JourneyDate,
    StationResponse From,
    StationResponse To,
    DateTime Departure,
    DateTime Arrival,
    int DistanceKm,
    string Class,
    string Quota,
    IReadOnlyList<PassengerResponse> Passengers,
    FareResponse? Fare,
    DateTimeOffset? HoldExpiresAt,
    DateTimeOffset BookedAt,
    decimal? RefundedAmount,
    IReadOnlyList<CancellationResponse>? Cancellations)
{
    public static BookingResponse Of(Reservation b, bool includePersonal = true) => new(
        b.Pnr,
        b.Status,
        b.TrainNumber,
        b.TrainName,
        DateOnly.FromDateTime(b.Departure),
        new StationResponse(b.FromCode, b.FromName),
        new StationResponse(b.ToCode, b.ToName),
        b.Departure,
        b.Arrival,
        b.DistanceKm,
        b.TravelClass,
        b.Quota,
        b.Passengers.OrderBy(p => p.Index).Select(p =>
        {
            var seated = p.Status is PassengerStatus.Confirmed or PassengerStatus.Rac;
            return new PassengerResponse(
                p.Index,
                includePersonal ? p.Name : null,
                includePersonal ? p.Age : null,
                includePersonal ? p.Gender : null,
                b.Status == BookingStatus.PendingPayment && p.Status == PassengerStatus.Confirmed ? PassengerStatus.Held : p.Status,
                p.Position,
                p.BookedStatus,
                p.BookedPosition,
                seated ? p.Coach : null,
                seated ? p.SeatNo : null,
                seated ? p.Berth : null,
                seated && p.Berth is not null ? Berths.Names.GetValueOrDefault(p.Berth) : null);
        }).ToList(),
        includePersonal ? new FareResponse(b.BaseFare, b.TatkalCharge, b.Passengers.Count, b.TotalFare) : null,
        b.Status == BookingStatus.PendingPayment ? b.HoldExpiresAt : null,
        b.CreatedAt,
        includePersonal ? b.RefundedAmount : null,
        includePersonal
            ? b.Cancellations.OrderBy(c => c.CreatedAt).Select(c => new CancellationResponse(c.Id, c.Passengers, c.Charge, c.Refund, c.Reason, c.CreatedAt)).ToList()
            : null);
}

/// <param name="Status">AVAILABLE, RAC, WL (a booking now would be waitlisted) or REGRET (waiting list full).</param>
/// <param name="Rac">Free RAC half-berths (General quota only).</param>
/// <param name="Waitlist">Passengers on the waiting list now.</param>
public sealed record QuotaAvailability(string Code, string Name, int Available, decimal Fare, bool Open, DateTimeOffset? OpensAt, string Status, int Rac, int Waitlist);

public sealed record AvailabilityResponse(
    string TrainNumber,
    string TrainName,
    DateOnly JourneyDate,
    string Class,
    string ClassName,
    StationResponse From,
    StationResponse To,
    DateTime Departure,
    DateTime Arrival,
    IReadOnlyList<QuotaAvailability> Quotas);
