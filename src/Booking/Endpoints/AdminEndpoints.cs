using Microsoft.EntityFrameworkCore;
using RailBook.Booking.Data;
using RailBook.BuildingBlocks.Auth;
using RailBook.BuildingBlocks.Errors;
using RailBook.BuildingBlocks.Time;

namespace RailBook.Booking.Endpoints;

public sealed record AdminBooking(
    string Pnr, string Status, string TrainNumber, string TrainName, DateOnly JourneyDate,
    string FromCode, string ToCode, string Class, string Quota, int Passengers,
    decimal TotalFare, decimal RefundedAmount, string ContactName, string ContactEmail, DateTimeOffset BookedAt);

/// <summary>Read-only operations views for the admin panel.</summary>
public static class AdminEndpoints
{
    public static IEndpointRouteBuilder MapAdminEndpoints(this IEndpointRouteBuilder app)
    {
        var admin = app.MapGroup("/api/admin").WithTags("Admin").RequireAuthorization(RailBookPolicies.Admin);
        admin.MapGet("/overview", Overview);
        admin.MapGet("/bookings", List);
        admin.MapGet("/bookings/{pnr}", Get);
        return app;
    }

    /// <summary>Headline numbers, the last 14 days of bookings, and the busiest trains.</summary>
    private static async Task<IResult> Overview(BookingDb db, TimeProvider clock, CancellationToken ct)
    {
        var today = IndianTime.Today(clock);
        var since = new DateTimeOffset(today.AddDays(-13).ToDateTime(TimeOnly.MinValue), IndianTime.Offset).ToUniversalTime(); // Npgsql takes UTC only
        var bookings = db.Bookings.AsNoTracking();

        var byStatus = await bookings.GroupBy(b => b.Status)
            .Select(g => new { Status = g.Key, Count = g.Count() })
            .ToListAsync(ct);

        var recent = await bookings.Where(b => b.CreatedAt >= since)
            .Select(b => new { b.CreatedAt, b.Status, b.TotalFare })
            .ToListAsync(ct);
        var daily = Enumerable.Range(0, 14).Select(i =>
        {
            var day = today.AddDays(i - 13);
            var rows = recent.Where(r => DateOnly.FromDateTime(r.CreatedAt.ToOffset(IndianTime.Offset).DateTime) == day).ToList();
            return new
            {
                Date = day,
                Bookings = rows.Count,
                Confirmed = rows.Count(r => r.Status == BookingStatus.Confirmed),
                Revenue = rows.Where(r => r.Status == BookingStatus.Confirmed).Sum(r => r.TotalFare),
            };
        }).ToList();

        var topTrains = await bookings.Where(b => b.Status == BookingStatus.Confirmed)
            .GroupBy(b => new { b.TrainNumber, b.TrainName })
            .Select(g => new { g.Key.TrainNumber, g.Key.TrainName, Bookings = g.Count(), Passengers = g.Sum(b => b.Passengers.Count), Revenue = g.Sum(b => b.TotalFare) })
            .OrderByDescending(t => t.Bookings).Take(5)
            .ToListAsync(ct);

        var confirmedRevenue = await bookings.Where(b => b.Status == BookingStatus.Confirmed || b.Status == BookingStatus.Cancelled)
            .SumAsync(b => (decimal?)(b.TotalFare - b.RefundedAmount), ct) ?? 0;
        var passengers = await bookings.Where(b => b.Status == BookingStatus.Confirmed)
            .SelectMany(b => b.Passengers)
            .GroupBy(p => p.Status)
            .Select(g => new { Status = g.Key, Count = g.Count() })
            .ToListAsync(ct);

        return Results.Ok(new
        {
            totalBookings = byStatus.Sum(s => s.Count),
            todayBookings = daily[^1].Bookings,
            revenue = confirmedRevenue,
            byStatus,
            passengers,
            daily,
            topTrains,
        });
    }

    private static async Task<IResult> List(BookingDb db, string? status, string? q, int? page, int? size, CancellationToken ct)
    {
        var (skip, take) = RailBookPolicies.Page(page, size);
        var query = db.Bookings.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(status))
        {
            var wanted = status.ToUpperInvariant();
            query = query.Where(b => b.Status == wanted);
        }
        if (!string.IsNullOrWhiteSpace(q))
        {
            var term = q.Trim();
            query = query.Where(b => b.Pnr == term || b.TrainNumber == term
                || EF.Functions.ILike(b.ContactEmail, $"%{term}%") || EF.Functions.ILike(b.ContactName, $"%{term}%"));
        }

        var total = await query.CountAsync(ct);
        var items = await query.OrderByDescending(b => b.CreatedAt).Skip(skip).Take(take)
            .Select(b => new AdminBooking(b.Pnr, b.Status, b.TrainNumber, b.TrainName, b.RunDate, b.FromCode, b.ToCode,
                b.TravelClass, b.Quota, b.Passengers.Count, b.TotalFare, b.RefundedAmount, b.ContactName, b.ContactEmail, b.CreatedAt))
            .ToListAsync(ct);
        return Results.Ok(new { total, items });
    }

    private static async Task<IResult> Get(BookingDb db, string pnr, CancellationToken ct)
    {
        var booking = await db.Bookings.AsNoTracking()
            .Include(b => b.Passengers)
            .Include(b => b.Cancellations)
            .AsSplitQuery()
            .FirstOrDefaultAsync(b => b.Pnr == pnr, ct)
            ?? throw AppException.NotFound("booking_not_found", $"No booking with PNR {pnr}.");
        return Results.Ok(new { booking = BookingResponse.Of(booking), contact = new { booking.ContactName, booking.ContactEmail }, booking.UserId, booking.PaymentId });
    }
}
