using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc;
using RailBook.Booking.Bookings;
using RailBook.BuildingBlocks.Auth;
using RailBook.BuildingBlocks.Errors;

namespace RailBook.Booking.Endpoints;

public static partial class BookingEndpoints
{
    public const string IdempotencyHeader = "Idempotency-Key";

    public static IEndpointRouteBuilder MapBookingEndpoints(this IEndpointRouteBuilder app, BookingOptions options)
    {
        app.MapGet("/api/availability", Availability).WithTags("Availability");
        app.MapGet("/api/pnr/{pnr}", PnrStatus).WithTags("PNR");

        var bookings = app.MapGroup("/api/bookings").WithTags("Bookings").RequireAuthorization();
        bookings.MapPost("/", Create);
        bookings.MapGet("/", List);
        bookings.MapGet("/{pnr}", Get);
        bookings.MapPost("/{pnr}/release", Release);

        if (options.AllowDirectConfirm)
        {
            // Payment stand-in for local development until the payment service exists.
            bookings.MapPost("/{pnr}/confirm", Confirm);
        }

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

        var result = await bookings.CreateAsync(http.User.UserId(), key, request, ct);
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

    private static async Task<IResult> Confirm(string pnr, BookingService bookings, HttpContext http, CancellationToken ct) =>
        Results.Ok(BookingResponse.Of(await bookings.ConfirmAsync(CheckPnr(pnr), http.User.UserId(), ct)));

    private static async Task<IResult> Release(string pnr, BookingService bookings, HttpContext http, CancellationToken ct) =>
        Results.Ok(BookingResponse.Of(await bookings.ReleaseAsync(CheckPnr(pnr), http.User.UserId(), ct)));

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
