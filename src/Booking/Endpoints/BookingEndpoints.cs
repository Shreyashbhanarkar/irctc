using System.Security.Claims;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc;
using RailBook.Booking.Bookings;
using RailBook.BuildingBlocks.Auth;
using RailBook.BuildingBlocks.Errors;

namespace RailBook.Booking.Endpoints;

public static partial class BookingEndpoints
{
    public const string IdempotencyHeader = "Idempotency-Key";

    public static IEndpointRouteBuilder MapBookingEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/availability", Availability).WithTags("Availability");
        app.MapGet("/api/pnr/{pnr}", PnrStatus).WithTags("PNR");

        var bookings = app.MapGroup("/api/bookings").WithTags("Bookings").RequireAuthorization();
        bookings.MapPost("/", Create);
        bookings.MapGet("/", List);
        bookings.MapGet("/{pnr}", Get);
        bookings.MapPost("/{pnr}/release", Release);
        bookings.MapGet("/{pnr}/cancellation", CancellationQuote);
        bookings.MapPost("/{pnr}/cancel", Cancel);

        // Service-to-service only: the gateway has no route for /internal.
        app.MapGet("/internal/bookings/{pnr}", Internal).ExcludeFromDescription();

        return app;
    }

    private static async Task<IResult> Availability(
        BookingService bookings,
        string? train,
        DateOnly? date,
        string? from,
        string? to,
        [FromQuery(Name = "class")] string? travelClass,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(train) || date is null || string.IsNullOrWhiteSpace(from)
            || string.IsNullOrWhiteSpace(to) || string.IsNullOrWhiteSpace(travelClass))
        {
            throw AppException.Validation("missing_parameters", "Train, date, from, to and class are required.");
        }
        return Results.Ok(await bookings.AvailabilityAsync(train, date.Value, from, to, travelClass, ct));
    }

    private static async Task<IResult> Create(
        CreateBookingRequest request,
        BookingService bookings,
        HttpContext http,
        CancellationToken ct)
    {
        var key = http.Request.Headers[IdempotencyHeader].ToString();
        if (!IdempotencyKeyFormat().IsMatch(key))
        {
            throw AppException.Validation("idempotency_key_required",
                $"Send an {IdempotencyHeader} header (8 to 64 letters, digits or dashes) so retries cannot book twice.");
        }

        var customer = new Customer(
            http.User.UserId(),
            http.User.FindFirstValue(RailBookClaims.Name) ?? "",
            http.User.FindFirstValue(RailBookClaims.Email) ?? "");
        var result = await bookings.CreateAsync(customer, key, request, ct);
        var body = BookingResponse.Of(result.Booking);
        if (result.Replayed)
        {
            http.Response.Headers["Idempotent-Replayed"] = "true";
            return Results.Ok(body);
        }
        return Results.Created($"/api/bookings/{body.Pnr}", body);
    }

    private static async Task<IResult> List(BookingService bookings, HttpContext http, CancellationToken ct) =>
        Results.Ok((await bookings.ListAsync(http.User.UserId(), ct)).Select(b => BookingResponse.Of(b)));

    private static async Task<IResult> Get(string pnr, BookingService bookings, HttpContext http, CancellationToken ct) =>
        Results.Ok(BookingResponse.Of(await bookings.GetAsync(CheckPnr(pnr), http.User.UserId(), ct)));

    /// <summary>What the payment service needs before it takes money for a booking.</summary>
    private static async Task<IResult> Internal(string pnr, BookingService bookings, CancellationToken ct)
    {
        var b = await bookings.GetAsync(CheckPnr(pnr), null, ct);
        return Results.Ok(new { b.Id, b.Pnr, b.UserId, b.Status, b.TotalFare, b.HoldExpiresAt, b.ContactName, b.ContactEmail });
    }

    private static async Task<IResult> Release(string pnr, BookingService bookings, HttpContext http, CancellationToken ct) =>
        Results.Ok(BookingResponse.Of(await bookings.ReleaseAsync(CheckPnr(pnr), http.User.UserId(), ct)));

    /// <summary>What cancelling would refund, before the customer commits to it.</summary>
    private static async Task<IResult> CancellationQuote(string pnr, [FromQuery] int[]? passengers, BookingService bookings, HttpContext http, CancellationToken ct)
    {
        var (booking, quote) = await bookings.QuoteCancellationAsync(CheckPnr(pnr), http.User.UserId(), passengers, ct);
        return Results.Ok(new CancellationQuoteResponse(
            booking.Pnr,
            quote.Passengers.Select(p => new PassengerRefundResponse(p.Number, p.Status, p.Fare, p.Charge, p.Refund)).ToList(),
            quote.Fare, quote.Charge, quote.Refund));
    }

    private static async Task<IResult> Cancel(string pnr, CancelRequest? request, BookingService bookings, HttpContext http, CancellationToken ct) =>
        Results.Ok(BookingResponse.Of(await bookings.CancelAsync(CheckPnr(pnr), http.User.UserId(), request?.Passengers, ct)));

    /// <summary>Public PNR status: journey and berth status only, no names, ages or fares.</summary>
    private static async Task<IResult> PnrStatus(string pnr, BookingService bookings, CancellationToken ct) =>
        Results.Ok(BookingResponse.Of(await bookings.GetAsync(CheckPnr(pnr), null, ct), includePersonal: false));

    private static string CheckPnr(string pnr) =>
        PnrFormat().IsMatch(pnr) ? pnr : throw AppException.Validation("invalid_pnr", "A PNR is 10 digits.");

    [GeneratedRegex("^[0-9]{10}$")]
    private static partial Regex PnrFormat();

    [GeneratedRegex("^[A-Za-z0-9-]{8,64}$")]
    private static partial Regex IdempotencyKeyFormat();
}
