using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Options;
using Npgsql;
using NpgsqlTypes;
using RailBook.Booking.Catalog;
using RailBook.Booking.Data;

namespace RailBook.Booking.Inventory;

public sealed record AllocatedSeat(string Coach, short SeatNo, string Berth, short Share = 0);

/// <summary>A passenger waiting for a berth (RAC) or for any place (WL), in queue order.</summary>
public sealed record WaitingPassenger(Guid BookingId, short Index, string Status, string? Coach, short? SeatNo, short Share, string? BerthPreference, long SegmentMask, string Quota);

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
            INSERT INTO booking.seat_inventory (journey_id, coach, seat_no, share, coach_order, "class", quota, berth, booked_mask)
            SELECT @id, t.coach, t.seat_no, t.share, t.coach_order, t.cls, t.quota, t.berth, 0
            FROM unnest(@coaches, @seats, @shares, @orders, @classes, @quotas, @berths)
                 AS t(coach, seat_no, share, coach_order, cls, quota, berth)
            """))
        {
            insertSeats.Parameters.AddWithValue("id", journeyId);
            insertSeats.Parameters.Add(TextArray("coaches", seats.Select(s => s.Coach)));
            insertSeats.Parameters.Add(new NpgsqlParameter("seats", NpgsqlDbType.Array | NpgsqlDbType.Smallint) { Value = seats.Select(s => s.SeatNo).ToArray() });
            insertSeats.Parameters.Add(new NpgsqlParameter("shares", NpgsqlDbType.Array | NpgsqlDbType.Smallint) { Value = seats.Select(s => s.Share).ToArray() });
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

    /// <summary>Free seats per quota for one class on one leg (RAC half-berths under <see cref="Quotas.Rac"/>).</summary>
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
            SELECT coach, seat_no, berth, share
            FROM booking.seat_inventory
            WHERE journey_id = @id AND "class" = @cls AND quota = @quota AND booked_mask & @mask = 0
            ORDER BY coach = ANY(@near) DESC, (berth = @pref) DESC, coach_order, seat_no, share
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
                seats.Add(new AllocatedSeat(reader.GetString(0), reader.GetInt16(1), reader.GetString(2), reader.GetInt16(3)));
            }
        }

        if (seats.Count > 0)
        {
            await using var update = Command(tx, """
                UPDATE booking.seat_inventory SET booked_mask = booked_mask | @mask
                WHERE journey_id = @id AND (coach, seat_no, share) IN (SELECT * FROM unnest(@coaches, @seats, @shares))
                """);
            update.Parameters.AddWithValue("id", journeyId);
            update.Parameters.AddWithValue("mask", mask);
            update.Parameters.Add(TextArray("coaches", seats.Select(s => s.Coach)));
            update.Parameters.Add(new NpgsqlParameter("seats", NpgsqlDbType.Array | NpgsqlDbType.Smallint) { Value = seats.Select(s => s.SeatNo).ToArray() });
            update.Parameters.Add(new NpgsqlParameter("shares", NpgsqlDbType.Array | NpgsqlDbType.Smallint) { Value = seats.Select(s => s.Share).ToArray() });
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
    /// Frees the berths (and RAC halves) held by passengers of the given
    /// bookings, all of them or only <paramref name="indexes"/> when the
    /// arrays are paired (booking i, passenger i). Masks are OR-ed per seat
    /// first: two bookings can share a berth on disjoint legs. Call before
    /// changing the passengers' status; only CNF and RAC passengers hold seats.
    /// </summary>
    public async Task ReleaseAsync(IDbContextTransaction tx, IReadOnlyList<Guid> bookingIds, IReadOnlyList<short>? indexes, CancellationToken ct)
    {
        await using var release = Command(tx, $"""
            UPDATE booking.seat_inventory s
            SET booked_mask = s.booked_mask & ~x.mask
            FROM (
                SELECT b.journey_id, p.coach, p.seat_no, p.share, bit_or(b.segment_mask) AS mask
                FROM booking.bookings b
                JOIN booking.booking_passengers p ON p.booking_id = b.id
                WHERE p.coach IS NOT NULL AND p.status IN ('{PassengerStatus.Confirmed}', '{PassengerStatus.Rac}')
                  AND {(indexes is null
                      ? "b.id = ANY(@ids)"
                      : "(p.booking_id, p.\"index\") IN (SELECT * FROM unnest(@ids, @indexes))")}
                GROUP BY b.journey_id, p.coach, p.seat_no, p.share
            ) x
            WHERE s.journey_id = x.journey_id AND s.coach = x.coach AND s.seat_no = x.seat_no AND s.share = x.share
            """);
        release.Parameters.AddWithValue("ids", bookingIds.ToArray());
        if (indexes is not null)
        {
            release.Parameters.Add(new NpgsqlParameter("indexes", NpgsqlDbType.Array | NpgsqlDbType.Smallint) { Value = indexes.ToArray() });
        }
        await release.ExecuteNonQueryAsync(ct);
    }

    /// <summary>Frees one RAC half-berth (its holder has been given a whole berth).</summary>
    public async Task ReleaseShareAsync(IDbContextTransaction tx, Guid journeyId, string coach, short seatNo, short share, long mask, CancellationToken ct)
    {
        await using var release = Command(tx, """
            UPDATE booking.seat_inventory SET booked_mask = booked_mask & ~@mask
            WHERE journey_id = @id AND coach = @coach AND seat_no = @seat AND share = @share
            """);
        release.Parameters.AddWithValue("id", journeyId);
        release.Parameters.AddWithValue("coach", coach);
        release.Parameters.AddWithValue("seat", seatNo);
        release.Parameters.AddWithValue("share", share);
        release.Parameters.AddWithValue("mask", mask);
        await release.ExecuteNonQueryAsync(ct);
    }

    /// <summary>
    /// Serialises queue changes (joining RAC/WL, promotion, renumbering) for
    /// one class on one journey, until the transaction ends. Plain bookings
    /// that find berths never take it, so it costs nothing on the fast path.
    /// </summary>
    public async Task LockQueueAsync(IDbContextTransaction tx, Guid journeyId, string travelClass, CancellationToken ct)
    {
        await using var command = Command(tx, "SELECT pg_advisory_xact_lock(hashtextextended(@key, 0))");
        command.Parameters.AddWithValue("key", $"queue:{journeyId}:{travelClass}");
        await command.ExecuteScalarAsync(ct);
    }

    public async Task<long> NextQueueNoAsync(IDbContextTransaction tx, CancellationToken ct)
    {
        await using var command = Command(tx, "SELECT nextval('booking.waitlist_queue')");
        return (long)(await command.ExecuteScalarAsync(ct))!;
    }

    /// <summary>Passengers currently waiting (RAC or WL) per quota and status, on live bookings.</summary>
    public async Task<IReadOnlyDictionary<(string Quota, string Status), int>> WaitingCountsAsync(
        IDbContextTransaction? tx, Guid journeyId, string travelClass, CancellationToken ct)
    {
        var opened = tx is null;
        if (opened)
        {
            await db.Database.OpenConnectionAsync(ct);
        }
        try
        {
            await using var query = Command(tx, $"""
                SELECT b.quota, p.status, count(*)::int
                FROM booking.bookings b
                JOIN booking.booking_passengers p ON p.booking_id = b.id
                WHERE b.journey_id = @id AND b.travel_class = @cls
                  AND b.status IN ('{BookingStatus.PendingPayment}', '{BookingStatus.Confirmed}')
                  AND p.status IN ('{PassengerStatus.Rac}', '{PassengerStatus.Waitlisted}')
                GROUP BY b.quota, p.status
                """);
            query.Parameters.AddWithValue("id", journeyId);
            query.Parameters.AddWithValue("cls", travelClass);
            var result = new Dictionary<(string, string), int>();
            await using var reader = await query.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                result[(reader.GetString(0), reader.GetString(1))] = reader.GetInt32(2);
            }
            return result;
        }
        finally
        {
            if (opened)
            {
                await db.Database.CloseConnectionAsync();
            }
        }
    }

    /// <summary>The waiting queue for one class on one journey: RAC first, then WL, oldest first.</summary>
    public async Task<IReadOnlyList<WaitingPassenger>> WaitingAsync(IDbContextTransaction tx, Guid journeyId, string travelClass, int limit, CancellationToken ct)
    {
        await using var query = Command(tx, $"""
            SELECT p.booking_id, p."index", p.status, p.coach, p.seat_no, p.share, p.berth_preference, b.segment_mask, b.quota
            FROM booking.bookings b
            JOIN booking.booking_passengers p ON p.booking_id = b.id
            WHERE b.journey_id = @id AND b.travel_class = @cls
              AND b.status IN ('{BookingStatus.PendingPayment}', '{BookingStatus.Confirmed}')
              AND p.status IN ('{PassengerStatus.Rac}', '{PassengerStatus.Waitlisted}')
            ORDER BY (p.status = '{PassengerStatus.Rac}') DESC, p.queue_no
            LIMIT @limit
            """);
        query.Parameters.AddWithValue("id", journeyId);
        query.Parameters.AddWithValue("cls", travelClass);
        query.Parameters.AddWithValue("limit", limit);

        var waiting = new List<WaitingPassenger>();
        await using var reader = await query.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            waiting.Add(new WaitingPassenger(
                reader.GetGuid(0), reader.GetInt16(1), reader.GetString(2),
                reader.IsDBNull(3) ? null : reader.GetString(3),
                reader.IsDBNull(4) ? null : reader.GetInt16(4),
                reader.GetInt16(5),
                reader.IsDBNull(6) ? null : reader.GetString(6),
                reader.GetInt64(7), reader.GetString(8)));
        }
        return waiting;
    }

    /// <summary>Rewrites RAC and WL numbers so each queue reads 1, 2, 3... in queue order.</summary>
    public async Task RenumberAsync(IDbContextTransaction tx, Guid journeyId, string travelClass, CancellationToken ct)
    {
        await using var update = Command(tx, $"""
            UPDATE booking.booking_passengers p SET position = x.pos
            FROM (
                SELECT p2.booking_id, p2."index",
                       row_number() OVER (PARTITION BY b.quota, p2.status ORDER BY p2.queue_no)::int AS pos
                FROM booking.bookings b
                JOIN booking.booking_passengers p2 ON p2.booking_id = b.id
                WHERE b.journey_id = @id AND b.travel_class = @cls
                  AND b.status IN ('{BookingStatus.PendingPayment}', '{BookingStatus.Confirmed}')
                  AND p2.status IN ('{PassengerStatus.Rac}', '{PassengerStatus.Waitlisted}')
            ) x
            WHERE p.booking_id = x.booking_id AND p."index" = x."index" AND p.position IS DISTINCT FROM x.pos
            """);
        update.Parameters.AddWithValue("id", journeyId);
        update.Parameters.AddWithValue("cls", travelClass);
        await update.ExecuteNonQueryAsync(ct);
    }

    private NpgsqlCommand Command(IDbContextTransaction? tx, string sql)
    {
        var connection = (NpgsqlConnection)db.Database.GetDbConnection();
        return new NpgsqlCommand(sql, connection, (NpgsqlTransaction?)tx?.GetDbTransaction());
    }

    private static NpgsqlParameter TextArray(string name, IEnumerable<string> values) =>
        new(name, NpgsqlDbType.Array | NpgsqlDbType.Text) { Value = values.ToArray() };
}
