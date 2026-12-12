using System.Security.Cryptography;
using System.Text;
using MassTransit;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Options;
using Npgsql;
using RailBook.Booking.Catalog;
using RailBook.Booking.Data;
using RailBook.Booking.Endpoints;
using RailBook.Booking.Inventory;
using RailBook.BuildingBlocks.Errors;
using RailBook.Messaging.Contracts;

namespace RailBook.Booking.Bookings;

public sealed record BookingResult(Reservation Booking, bool Replayed);

/// <summary>The signed-in user making a booking, as identified by their access token.</summary>
public sealed record Customer(Guid Id, string Name, string Email);

public sealed partial class BookingService(
    BookingDb db,
    InventoryStore inventory,
    ITrainCatalog catalog,
    IPublishEndpoint publish,
    IOptions<BookingOptions> options,
    TimeProvider clock,
    ILogger<BookingService> logger)
{
    private const int MaxAttempts = 3;

    public async Task<AvailabilityResponse> AvailabilityAsync(string train, DateOnly date, string from, string to, string travelClass, CancellationToken ct)
    {
        var quote = await catalog.QuoteAsync(train, from, to, date, travelClass, ct);
        var mask = SegmentMask.For(quote.FromIndex, quote.ToIndex);
        var free = await inventory.AvailabilityAsync(quote, mask, ct);
        var now = clock.GetUtcNow();
        var tatkalOpens = BookingRules.TatkalOpensAt(quote);

        var quotas = Quotas.All
            .Where(q => CoachLayouts.Offers(quote.TravelClass, q) && free.ContainsKey(q))
            .Select(q =>
            {
                var tatkal = q == Quotas.Tatkal;
                var fare = quote.Fare + (tatkal ? BookingRules.TatkalCharge(quote.TravelClass, quote.Fare) : 0);
                var open = !tatkal || now >= tatkalOpens;
                return new QuotaAvailability(q, Quotas.Names[q], free[q], fare, open, tatkal ? tatkalOpens : null);
            })
            .ToList();

        return new AvailabilityResponse(
            quote.Number, quote.Name, date, quote.TravelClass, quote.ClassName,
            new StationResponse(quote.From.Code, quote.From.Name), new StationResponse(quote.To.Code, quote.To.Name),
            quote.Departure, quote.Arrival, quotas);
    }

    public async Task<BookingResult> CreateAsync(Customer customer, string idempotencyKey, CreateBookingRequest request, CancellationToken ct)
    {
        var hash = Hash(request);
        if (await FindByKeyAsync(customer.Id, idempotencyKey, ct) is { } previous)
        {
            return Replay(previous, hash);
        }

        var quote = await catalog.QuoteAsync(request.Train, request.From, request.To, request.Date!.Value, request.Class, ct);
        var now = clock.GetUtcNow();
        BookingRules.Validate(request, quote, now);

        var journeyId = await inventory.EnsureJourneyAsync(quote, ct);
        var mask = SegmentMask.For(quote.FromIndex, quote.ToIndex);
        // Passengers with the same preference are claimed together; no preference goes last.
        var groups = request.Passengers
            .GroupBy(p => p.BerthPreference)
            .OrderBy(g => g.Key is null)
            .Select(g => (Berth: g.Key, Count: g.Count()))
            .ToList();

        for (var attempt = 1; ; attempt++)
        {
            var (tx, seats) = await ClaimSeatsAsync(journeyId, quote.TravelClass, request.Quota, mask, groups, ct);
            await using var _ = tx;
            try
            {
                if (seats.Count < request.Passengers.Count)
                {
                    await tx.RollbackAsync(ct);
                    throw NotAvailable(request, quote);
                }

                var booking = Build(customer, idempotencyKey, hash, request, quote, journeyId, mask, seats, now);
                db.Bookings.Add(booking);
                await db.SaveChangesAsync(ct);
                await tx.CommitAsync(ct);
                LogBooked(logger, booking.Pnr, booking.TrainNumber, quote.RunDate, booking.Passengers.Count);
                return new BookingResult(booking, false);
            }
            catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } pg)
            {
                await tx.RollbackAsync(ct);
                db.ChangeTracker.Clear();

                if (pg.ConstraintName?.Contains("idempotency", StringComparison.Ordinal) == true
                    && await FindByKeyAsync(customer.Id, idempotencyKey, ct) is { } winner)
                {
                    return Replay(winner, hash); // a concurrent retry of the same request won
                }
                if (attempt >= MaxAttempts)
                {
                    throw;
                }
                // PNR collision: vanishingly rare, just try again with a new one.
            }
        }
    }

    /// <summary>
    /// Fast pass with SKIP LOCKED; on a shortfall, a fresh transaction that
    /// waits for held rows, because a skipped row may be held for a leg that
    /// does not overlap ours. Starting fresh means we never wait while holding
    /// locks from the first pass. Deadlocks between waiting claims are retried.
    /// </summary>
    private async Task<(IDbContextTransaction Tx, IReadOnlyList<AllocatedSeat> Seats)> ClaimSeatsAsync(
        Guid journeyId, string travelClass, string quota, long mask, IReadOnlyList<(string? Berth, int Count)> groups, CancellationToken ct)
    {
        var needed = groups.Sum(g => g.Count);
        var tx = await db.Database.BeginTransactionAsync(ct);
        var seats = await ClaimGroupsAsync(tx, skipLocked: true);
        if (seats.Count == needed)
        {
            return (tx, seats);
        }

        for (var attempt = 1; ; attempt++)
        {
            await tx.DisposeAsync(); // rolls back the partial claim
            tx = await db.Database.BeginTransactionAsync(ct);
            try
            {
                return (tx, await ClaimGroupsAsync(tx, skipLocked: false));
            }
            catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.DeadlockDetected && attempt < MaxAttempts)
            {
                // Postgres chose us as the victim; the other claim goes ahead.
            }
        }

        async Task<IReadOnlyList<AllocatedSeat>> ClaimGroupsAsync(IDbContextTransaction transaction, bool skipLocked)
        {
            var claimed = new List<AllocatedSeat>(needed);
            foreach (var (berth, count) in groups)
            {
                var near = claimed.Select(c => c.Coach).Distinct().ToList();
                var got = await inventory.ClaimAsync(transaction, journeyId, travelClass, quota, mask, count, berth, near, skipLocked, ct);
                claimed.AddRange(got);
                if (got.Count < count)
                {
                    break;
                }
            }
            return claimed;
        }
    }

    public async Task<IReadOnlyList<Reservation>> ListAsync(Guid userId, CancellationToken ct) =>
        await db.Bookings.AsNoTracking()
            .Include(b => b.Passengers)
            .Where(b => b.UserId == userId)
            .OrderByDescending(b => b.CreatedAt)
            .Take(50)
            .ToListAsync(ct);

    public async Task<Reservation> GetAsync(string pnr, Guid? ownerId, CancellationToken ct)
    {
        var booking = await db.Bookings.AsNoTracking()
            .Include(b => b.Passengers)
            .FirstOrDefaultAsync(b => b.Pnr == pnr, ct);

        // Someone else's PNR looks exactly like a missing one.
        if (booking is null || (ownerId is { } owner && booking.UserId != owner))
        {
            throw AppException.NotFound("booking_not_found", $"No booking with PNR {pnr}.");
        }
        return booking;
    }

    /// <summary>
    /// Applies a captured payment. Runs inside the message consumer's
    /// transaction, so the status change and the event it publishes commit
    /// together. The update is conditional (still held, hold not over, amount
    /// matches); anything else is rejected and the payment refunded.
    /// </summary>
    public async Task ApplyPaymentAsync(PaymentSucceeded paid, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var confirmed = await db.Bookings
            .Where(b => b.Id == paid.BookingId && b.Status == BookingStatus.PendingPayment && b.HoldExpiresAt > now && b.TotalFare == paid.Amount)
            .ExecuteUpdateAsync(s => s
                .SetProperty(b => b.Status, BookingStatus.Confirmed)
                .SetProperty(b => b.ConfirmedAt, now)
                .SetProperty(b => b.PaymentId, paid.PaymentId), ct);

        var booking = await db.Bookings.AsNoTracking().Include(b => b.Passengers).FirstOrDefaultAsync(b => b.Id == paid.BookingId, ct);
        if (booking is null)
        {
            await publish.Publish(new BookingPaymentRejected(paid.PaymentId, paid.BookingId, paid.Pnr, "No such booking."), ct);
            return;
        }

        if (confirmed == 1)
        {
            await publish.Publish(Ticket(booking), ct);
            LogConfirmed(logger, booking.Pnr);
            return;
        }

        if (booking.Status == BookingStatus.Confirmed && booking.PaymentId == paid.PaymentId)
        {
            return; // the same payment, delivered again
        }

        var reason = booking.Status switch
        {
            BookingStatus.Confirmed => "This booking had already been paid for.",
            BookingStatus.Released => "The booking was cancelled before the payment arrived.",
            _ when booking.TotalFare != paid.Amount => "The amount paid did not match the fare.",
            _ => "The payment arrived after the 10-minute hold on the seats had ended.",
        };
        await publish.Publish(new BookingPaymentRejected(paid.PaymentId, booking.Id, booking.Pnr, reason), ct);
        LogRejected(logger, booking.Pnr, reason);
    }

    private static BookingConfirmed Ticket(Reservation b) => new(
        b.Id, b.Pnr, b.PaymentId ?? Guid.Empty, b.ContactName, b.ContactEmail,
        b.TrainNumber, b.TrainName, b.FromCode, b.FromName, b.ToCode, b.ToName,
        b.Departure, b.Arrival, b.TravelClass, b.Quota, b.TotalFare,
        b.Passengers.OrderBy(p => p.Index)
            .Select(p => new TicketPassenger(p.Index, p.Name, p.Age, p.Gender, PassengerStatus.Confirmed, p.Coach, p.SeatNo, p.Berth))
            .ToList());

    /// <summary>Gives up a held (unpaid) booking and frees its seats at once.</summary>
    public async Task<Reservation> ReleaseAsync(string pnr, Guid ownerId, CancellationToken ct)
    {
        var booking = await GetAsync(pnr, ownerId, ct);
        var released = await CloseHeldAsync([booking.Id], BookingStatus.Released, null, ct);
        if (released.Count == 0)
        {
            throw AppException.Conflict("not_pending", booking.Status == BookingStatus.Confirmed
                ? "Confirmed tickets are cancelled through cancellation, not released."
                : "This booking is no longer on hold.");
        }
        return await GetAsync(pnr, ownerId, ct);
    }

    /// <summary>Expires holds past their deadline. Safe to run on every replica at once.</summary>
    public async Task<int> ExpireHoldsAsync(int batchSize, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var due = await db.Bookings.AsNoTracking()
            .Where(b => b.Status == BookingStatus.PendingPayment && b.HoldExpiresAt <= now)
            .OrderBy(b => b.HoldExpiresAt)
            .Select(b => b.Id)
            .Take(batchSize)
            .ToListAsync(ct);

        return due.Count == 0 ? 0 : (await CloseHeldAsync(due, BookingStatus.Expired, now, ct)).Count;
    }

    /// <summary>
    /// Moves held bookings to a closed status and frees their seats in one
    /// transaction. Only rows still on hold (and, for expiry, past deadline)
    /// are touched, so a concurrent confirm and expire can never both win.
    /// </summary>
    private async Task<IReadOnlyList<Guid>> CloseHeldAsync(IReadOnlyList<Guid> ids, string status, DateTimeOffset? expiredBy, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        await using var tx = await db.Database.BeginTransactionAsync(ct);

        // Lock and claim the rows; SKIP LOCKED lets several sweepers share the work.
        var closed = await inventory.LockHeldAsync(tx, ids, expiredBy, ct);

        if (closed.Count > 0)
        {
            await inventory.ReleaseAsync(tx, closed, ct);
            await db.Bookings.Where(b => closed.Contains(b.Id))
                .ExecuteUpdateAsync(s => s.SetProperty(b => b.Status, status).SetProperty(b => b.ClosedAt, now), ct);
            await db.Set<Passenger>().Where(p => closed.Contains(p.BookingId))
                .ExecuteUpdateAsync(s => s.SetProperty(p => p.Status, PassengerStatus.Released), ct);
        }

        await tx.CommitAsync(ct);
        return closed;
    }

    private Task<Reservation?> FindByKeyAsync(Guid userId, string key, CancellationToken ct) =>
        db.Bookings.AsNoTracking()
            .Include(b => b.Passengers)
            .FirstOrDefaultAsync(b => b.UserId == userId && b.IdempotencyKey == key, ct);

    private static BookingResult Replay(Reservation previous, string hash) =>
        previous.RequestHash == hash
            ? new BookingResult(previous, true)
            : throw new AppException(StatusCodes.Status422UnprocessableEntity, "idempotency_key_reused", "Idempotency key reused",
                "This Idempotency-Key was already used for a different booking request.");

    private Reservation Build(
        Customer customer, string key, string hash, CreateBookingRequest request, JourneyQuote quote,
        Guid journeyId, long mask, IReadOnlyList<AllocatedSeat> seats, DateTimeOffset now)
    {
        var tatkal = request.Quota == Quotas.Tatkal ? BookingRules.TatkalCharge(quote.TravelClass, quote.Fare) : 0;
        var booking = new Reservation
        {
            Pnr = Pnr.Next(),
            UserId = customer.Id,
            ContactName = customer.Name,
            ContactEmail = customer.Email,
            IdempotencyKey = key,
            RequestHash = hash,
            JourneyId = journeyId,
            TrainNumber = quote.Number,
            TrainName = quote.Name,
            RunDate = quote.RunDate,
            FromCode = quote.From.Code,
            FromName = quote.From.Name,
            ToCode = quote.To.Code,
            ToName = quote.To.Name,
            Departure = quote.Departure,
            Arrival = quote.Arrival,
            FromIndex = (short)quote.FromIndex,
            ToIndex = (short)quote.ToIndex,
            SegmentMask = mask,
            DistanceKm = quote.DistanceKm,
            TravelClass = quote.TravelClass,
            Quota = request.Quota,
            Status = BookingStatus.PendingPayment,
            BaseFare = quote.Fare,
            TatkalCharge = tatkal,
            TotalFare = (quote.Fare + tatkal) * request.Passengers.Count,
            CreatedAt = now,
            HoldExpiresAt = now.AddMinutes(options.Value.HoldMinutes),
        };

        foreach (var (passenger, seat) in AssignSeats(request.Passengers, seats))
        {
            booking.Passengers.Add(new Passenger
            {
                Index = (short)(booking.Passengers.Count + 1),
                Name = passenger.Name.Trim(),
                Age = (short)passenger.Age,
                Gender = passenger.Gender,
                BerthPreference = passenger.BerthPreference,
                Coach = seat.Coach,
                SeatNo = seat.SeatNo,
                Berth = seat.Berth,
                Status = PassengerStatus.Confirmed,
            });
        }
        return booking;
    }

    /// <summary>
    /// Seats were claimed per preference group; passengers with a preference
    /// pick a matching seat first, then everyone else takes what is left in order.
    /// </summary>
    internal static IEnumerable<(PassengerRequest Passenger, AllocatedSeat Seat)> AssignSeats(
        IReadOnlyList<PassengerRequest> passengers, IReadOnlyList<AllocatedSeat> seats)
    {
        var remaining = seats.ToList();
        var assigned = new AllocatedSeat?[passengers.Count];

        for (var i = 0; i < passengers.Count; i++)
        {
            if (passengers[i].BerthPreference is { } pref && remaining.FirstOrDefault(s => s.Berth == pref) is { } match)
            {
                assigned[i] = match;
                remaining.Remove(match);
            }
        }
        for (var i = 0; i < passengers.Count; i++)
        {
            if (assigned[i] is null)
            {
                assigned[i] = remaining[0];
                remaining.RemoveAt(0);
            }
            yield return (passengers[i], assigned[i]!);
        }
    }

    private static AppException NotAvailable(CreateBookingRequest request, JourneyQuote quote) =>
        AppException.Conflict("not_available", request.Passengers.Count == 1
            ? $"No {Quotas.Names[request.Quota]} quota berths are left in {quote.TravelClass} for this journey."
            : $"Not enough {Quotas.Names[request.Quota]} quota berths left in {quote.TravelClass} for {request.Passengers.Count} passengers.");

    private static string Hash(CreateBookingRequest r)
    {
        var canonical = new StringBuilder()
            .AppendJoin('|', r.Train, r.Date?.ToString("O", System.Globalization.CultureInfo.InvariantCulture), r.From.ToUpperInvariant(),
                r.To.ToUpperInvariant(), r.Class.ToUpperInvariant(), r.Quota);
        foreach (var p in r.Passengers)
        {
            canonical.Append('|').AppendJoin(',', p.Name.Trim(), p.Age, p.Gender, p.BerthPreference);
        }
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(canonical.ToString())));
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Confirmed PNR {Pnr}")]
    private static partial void LogConfirmed(ILogger logger, string pnr);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Rejected payment for PNR {Pnr}: {Reason}")]
    private static partial void LogRejected(ILogger logger, string pnr, string reason);

    [LoggerMessage(Level = LogLevel.Information, Message = "Held PNR {Pnr} on train {Train} run {RunDate} for {Passengers} passenger(s)")]
    private static partial void LogBooked(ILogger logger, string pnr, string train, DateOnly runDate, int passengers);
}

/// <summary>Payment captured money for a booking: confirm it, or ask for a refund.</summary>
public sealed class PaymentSucceededConsumer(BookingService bookings) : IConsumer<PaymentSucceeded>
{
    public Task Consume(ConsumeContext<PaymentSucceeded> context) =>
        bookings.ApplyPaymentAsync(context.Message, context.CancellationToken);
}
