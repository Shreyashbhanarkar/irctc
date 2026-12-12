using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Options;
using Npgsql;
using NpgsqlTypes;
using RailBook.Booking.Catalog;
using RailBook.Booking.Data;

namespace RailBook.Booking.Inventory;

public sealed record AllocatedSeat(string Coach, short SeatNo, string Berth);

/// <summary>
/// Raw SQL for the hot paths. Seats are claimed with
/// <c>SELECT ... FOR UPDATE SKIP LOCKED</c>, so concurrent bookers take
/// different rows instead of queueing on the same one, and the claim is
/// committed in the same transaction as the booking row.
/// </summary>
public sealed class InventoryStore(BookingDb db, IOptions<InventoryOptions> options, TimeProvider clock)
{
    /// <summary>Returns the journey id, creating the journey and its seats on first use.</summary>
    public async Task<Guid> EnsureJourneyAsync(JourneyQuote quote, CancellationToken ct)
    {
        var existing = await FindJourneyAsync(quote.Number, quote.RunDate, ct);
        if (existing is { } id)
        {
            return id;
        }

        if (quote.Segments > SegmentMask.MaxSegments)
        {
            throw new InvalidOperationException($"Train {quote.Number} has more than {SegmentMask.MaxSegments} segments.");
        }

        var seats = SeatPlan.Build(quote.Classes, options.Value);
        await using var tx = await db.Database.BeginTransactionAsync(ct);

        var journeyId = Guid.CreateVersion7();
        await using (var insert = Command(tx, """
            INSERT INTO booking.journeys (id, train_number, run_date, segments, created_at)
            VALUES (@id, @train, @date, @segments, @now)
            ON CONFLICT (train_number, run_date) DO NOTHING
            """))
        {
            insert.Parameters.AddWithValue("id", journeyId);
            insert.Parameters.AddWithValue("train", quote.Number);
            insert.Parameters.AddWithValue("date", quote.RunDate);
            insert.Parameters.AddWithValue("segments", (short)quote.Segments);
            insert.Parameters.AddWithValue("now", clock.GetUtcNow());

            if (await insert.ExecuteNonQueryAsync(ct) == 0)
            {
                // Someone else created it first; their transaction has committed.
                await tx.RollbackAsync(ct);
                return await FindJourneyAsync(quote.Number, quote.RunDate, ct)
                    ?? throw new InvalidOperationException("Journey vanished after a concurrent insert.");
            }
        }

        await using (var insertSeats = Command(tx, """
            INSERT INTO booking.seat_inventory (journey_id, coach, seat_no, coach_order, "class", quota, berth, booked_mask)
            SELECT @id, t.coach, t.seat_no, t.coach_order, t.cls, t.quota, t.berth, 0
            FROM unnest(@coaches, @seats, @orders, @classes, @quotas, @berths)
                 AS t(coach, seat_no, coach_order, cls, quota, berth)
            """))
        {
            insertSeats.Parameters.AddWithValue("id", journeyId);
            insertSeats.Parameters.Add(TextArray("coaches", seats.Select(s => s.Coach)));
            insertSeats.Parameters.Add(new NpgsqlParameter("seats", NpgsqlDbType.Array | NpgsqlDbType.Smallint) { Value = seats.Select(s => s.SeatNo).ToArray() });
            insertSeats.Parameters.Add(new NpgsqlParameter("orders", NpgsqlDbType.Array | NpgsqlDbType.Smallint) { Value = seats.Select(s => s.CoachOrder).ToArray() });
            insertSeats.Parameters.Add(TextArray("classes", seats.Select(s => s.Class)));
            insertSeats.Parameters.Add(TextArray("quotas", seats.Select(s => s.Quota)));
            insertSeats.Parameters.Add(TextArray("berths", seats.Select(s => s.Berth)));
            await insertSeats.ExecuteNonQueryAsync(ct);
        }

        await tx.CommitAsync(ct);
        return journeyId;
    }

    public async Task<Guid?> FindJourneyAsync(string train, DateOnly runDate, CancellationToken ct) =>
        await db.Journeys.AsNoTracking()
            .Where(j => j.TrainNumber == train && j.RunDate == runDate)
            .Select(j => (Guid?)j.Id)
            .FirstOrDefaultAsync(ct);

    /// <summary>Free seats per quota for one class on one leg.</summary>
    public async Task<IReadOnlyDictionary<string, int>> AvailabilityAsync(JourneyQuote quote, long mask, CancellationToken ct)
    {
        var journeyId = await FindJourneyAsync(quote.Number, quote.RunDate, ct);
        if (journeyId is null)
        {
            // Nothing sold yet: answer from the seat plan without materialising rows.
            return SeatPlan.Build([quote.TravelClass], options.Value)
                .GroupBy(s => s.Quota)
                .ToDictionary(g => g.Key, g => g.Count());
        }

        await db.Database.OpenConnectionAsync(ct);
        try
        {
            await using var query = Command(null, """
                SELECT quota, count(*) FILTER (WHERE booked_mask & @mask = 0)::int
                FROM booking.seat_inventory
                WHERE journey_id = @id AND "class" = @cls
                GROUP BY quota
                """);
            query.Parameters.AddWithValue("id", journeyId.Value);
            query.Parameters.AddWithValue("cls", quote.TravelClass);
            query.Parameters.AddWithValue("mask", mask);

            var result = new Dictionary<string, int>();
            await using var reader = await query.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                result[reader.GetString(0)] = reader.GetInt32(1);
            }
            return result;
        }
        finally
        {
            await db.Database.CloseConnectionAsync();
        }
    }

    /// <summary>
    /// Claims up to <paramref name="count"/> seats free on every segment in
    /// <paramref name="mask"/> and marks them sold, inside the caller's
    /// transaction. Returns fewer than requested when not enough are
    /// available; the caller then rolls back.
    /// </summary>
    /// <param name="preferredBerth">Berth type to take first when free (LB, UB...).</param>
    /// <param name="nearCoaches">Coaches the rest of the group is in; keeping a group together beats berth type.</param>
    /// <param name="skipLocked">
    /// Fast path: skip rows other bookers hold, so concurrent requests spread
    /// over different seats. Because a skipped row may only be held for a
    /// non-overlapping leg, a shortfall is re-checked with
    /// <paramref name="skipLocked"/> = false, which waits for those locks and
    /// re-evaluates each row against its committed state.
    /// </param>
    public async Task<IReadOnlyList<AllocatedSeat>> ClaimAsync(
        IDbContextTransaction tx, Guid journeyId, string travelClass, string quota, long mask, int count, string? preferredBerth, IReadOnlyCollection<string> nearCoaches, bool skipLocked, CancellationToken ct)
    {
        var seats = new List<AllocatedSeat>(count);
        await using (var select = Command(tx, $"""
            SELECT coach, seat_no, berth
            FROM booking.seat_inventory
            WHERE journey_id = @id AND "class" = @cls AND quota = @quota AND booked_mask & @mask = 0
            ORDER BY coach = ANY(@near) DESC, (berth = @pref) DESC, coach_order, seat_no
            LIMIT @count
            FOR UPDATE {(skipLocked ? "SKIP LOCKED" : "")}
            """))
        {
            select.Parameters.AddWithValue("id", journeyId);
            select.Parameters.AddWithValue("cls", travelClass);
            select.Parameters.AddWithValue("quota", quota);
            select.Parameters.AddWithValue("mask", mask);
            select.Parameters.AddWithValue("count", count);
            select.Parameters.Add(new NpgsqlParameter("pref", NpgsqlDbType.Text) { Value = (object?)preferredBerth ?? DBNull.Value });
            select.Parameters.Add(TextArray("near", nearCoaches));

            await using var reader = await select.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                seats.Add(new AllocatedSeat(reader.GetString(0), reader.GetInt16(1), reader.GetString(2)));
            }
        }

        if (seats.Count > 0)
        {
            await using var update = Command(tx, """
                UPDATE booking.seat_inventory SET booked_mask = booked_mask | @mask
                WHERE journey_id = @id AND (coach, seat_no) IN (SELECT * FROM unnest(@coaches, @seats))
                """);
            update.Parameters.AddWithValue("id", journeyId);
            update.Parameters.AddWithValue("mask", mask);
            update.Parameters.Add(TextArray("coaches", seats.Select(s => s.Coach)));
            update.Parameters.Add(new NpgsqlParameter("seats", NpgsqlDbType.Array | NpgsqlDbType.Smallint) { Value = seats.Select(s => s.SeatNo).ToArray() });
            await update.ExecuteNonQueryAsync(ct);
        }

        return seats;
    }

    /// <summary>
    /// Locks the bookings that are still on hold (and past <paramref name="deadline"/>,
    /// if given). Rows another transaction holds are skipped, not waited for.
    /// </summary>
    public async Task<IReadOnlyList<Guid>> LockHeldAsync(IDbContextTransaction tx, IReadOnlyList<Guid> ids, DateTimeOffset? deadline, CancellationToken ct)
    {
        await using var select = Command(tx, $"""
            SELECT id FROM booking.bookings
            WHERE id = ANY(@ids) AND status = '{BookingStatus.PendingPayment}'
            {(deadline is null ? "" : "AND hold_expires_at <= @deadline")}
            FOR UPDATE SKIP LOCKED
            """);
        select.Parameters.AddWithValue("ids", ids.ToArray());
        if (deadline is { } d)
        {
            select.Parameters.AddWithValue("deadline", d);
        }

        var locked = new List<Guid>();
        await using var reader = await select.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            locked.Add(reader.GetGuid(0));
        }
        return locked;
    }

    /// <summary>
    /// Frees the seats of the given bookings. Masks are OR-ed per seat first:
    /// two bookings can share a berth on disjoint legs.
    /// </summary>
    public async Task ReleaseAsync(IDbContextTransaction tx, IReadOnlyCollection<Guid> bookingIds, CancellationToken ct)
    {
        await using var release = Command(tx, """
            UPDATE booking.seat_inventory s
            SET booked_mask = s.booked_mask & ~x.mask
            FROM (
                SELECT b.journey_id, p.coach, p.seat_no, bit_or(b.segment_mask) AS mask
                FROM booking.bookings b
                JOIN booking.booking_passengers p ON p.booking_id = b.id
                WHERE b.id = ANY(@ids) AND p.coach IS NOT NULL
                GROUP BY b.journey_id, p.coach, p.seat_no
            ) x
            WHERE s.journey_id = x.journey_id AND s.coach = x.coach AND s.seat_no = x.seat_no
            """);
        release.Parameters.AddWithValue("ids", bookingIds.ToArray());
        await release.ExecuteNonQueryAsync(ct);
    }

    private NpgsqlCommand Command(IDbContextTransaction? tx, string sql)
    {
        var connection = (NpgsqlConnection)db.Database.GetDbConnection();
        return new NpgsqlCommand(sql, connection, (NpgsqlTransaction?)tx?.GetDbTransaction());
    }

    private static NpgsqlParameter TextArray(string name, IEnumerable<string> values) =>
        new(name, NpgsqlDbType.Array | NpgsqlDbType.Text) { Value = values.ToArray() };
}
