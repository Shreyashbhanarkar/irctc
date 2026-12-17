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

/// <summary>A passenger's place when no berth was free: a RAC half-berth or a waitlist number.</summary>
public sealed record QueuePlace(string Status, int Position, long QueueNo, AllocatedSeat? Seat);

/// <summary>The signed-in user making a booking, as identified by their access token.</summary>
public sealed record Customer(Guid Id, string Name, string Email);

public sealed partial class BookingService(
    BookingDb db,
    InventoryStore inventory,
    ITrainCatalog catalog,
    IPublishEndpoint publish,
    IOptions<BookingOptions> options,
    TimeProvider clock,
    BookingMetrics metrics,
    ILogger<BookingService> logger)
{
    private const int MaxAttempts = 3;
    private const string ChartReason = "Still waitlisted when the reservation chart was prepared; refunded in full.";

    // Promotions made by the open queue transaction; counted only once it commits.
    private int _promotedInTransaction;

    public async Task<AvailabilityResponse> AvailabilityAsync(string train, DateOnly date, string from, string to, string travelClass, CancellationToken ct)
    {
        var quote = await catalog.QuoteAsync(train, from, to, date, travelClass, ct);
        var mask = SegmentMask.For(quote.FromIndex, quote.ToIndex);
        var free = await inventory.AvailabilityAsync(quote, mask, ct);
        var journeyId = await inventory.FindJourneyAsync(quote.Number, quote.RunDate, ct);
        var waiting = journeyId is { } id
            ? await inventory.WaitingCountsAsync(null, id, quote.TravelClass, ct)
            : new Dictionary<(string, string), int>();
        var now = clock.GetUtcNow();
        var tatkalOpens = BookingRules.TatkalOpensAt(quote);
        var limit = options.Value.WaitlistLimit;

        var quotas = Quotas.All
            .Where(q => CoachLayouts.Offers(quote.TravelClass, q) && free.ContainsKey(q))
            .Select(q =>
            {
                var tatkal = q == Quotas.Tatkal;
                var fare = quote.Fare + (tatkal ? BookingRules.TatkalCharge(quote.TravelClass, quote.Fare) : 0);
                var open = !tatkal || now >= tatkalOpens;
                var rac = q == Quotas.General ? free.GetValueOrDefault(Quotas.Rac) : 0;
                var wl = waiting.GetValueOrDefault((q, PassengerStatus.Waitlisted));
                var status = free[q] > 0 ? "AVAILABLE"
                    : rac > 0 ? "RAC"
                    : Quotas.HasWaitlist(q) && wl < limit ? "WL"
                    : "REGRET";
                return new QuotaAvailability(q, Quotas.Names[q], free[q], fare, open, tatkal ? tatkalOpens : null, status, rac, wl);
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
            IReadOnlyList<QueuePlace> places = [];
            if (seats.Count < request.Passengers.Count)
            {
                await tx.DisposeAsync(); // rolls back the partial claim
                if (request.OnlyIfConfirmed || !Quotas.HasWaitlist(request.Quota))
                {
                    metrics.Regret(request.Quota, quote.TravelClass);
                    throw NotAvailable(request, quote);
                }
                (tx, seats, places) = await ClaimWithQueueAsync(journeyId, quote, request, mask, groups, ct);
            }

            await using var _ = tx;
            try
            {
                var booking = Build(customer, idempotencyKey, hash, request, quote, journeyId, mask, seats, places, now);
                db.Bookings.Add(booking);
                await db.SaveChangesAsync(ct);
                await tx.CommitAsync(ct);
                metrics.Created(booking);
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
        var seats = await ClaimGroupsAsync(tx, journeyId, travelClass, quota, mask, groups, skipLocked: true, ct);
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
                return (tx, await ClaimGroupsAsync(tx, journeyId, travelClass, quota, mask, groups, skipLocked: false, ct));
            }
            catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.DeadlockDetected && attempt < MaxAttempts)
            {
                // Postgres chose us as the victim; the other claim goes ahead.
            }
        }
    }

    private async Task<IReadOnlyList<AllocatedSeat>> ClaimGroupsAsync(
        IDbContextTransaction tx, Guid journeyId, string travelClass, string quota, long mask,
        IReadOnlyList<(string? Berth, int Count)> groups, bool skipLocked, CancellationToken ct)
    {
        var claimed = new List<AllocatedSeat>(groups.Sum(g => g.Count));
        foreach (var (berth, count) in groups)
        {
            var near = claimed.Select(c => c.Coach).Distinct().ToList();
            var got = await inventory.ClaimAsync(tx, journeyId, travelClass, quota, mask, count, berth, near, skipLocked, ct);
            claimed.AddRange(got);
            if (got.Count < count)
            {
                break;
            }
        }
        return claimed;
    }

    /// <summary>
    /// The class is (nearly) full: under the journey's queue lock, take what
    /// berths there are, then RAC half-berths (General quota), then waitlist
    /// places, up to the waitlist limit. The queue lock is taken first, before
    /// any row lock, the same order every queue change uses.
    /// </summary>
    private async Task<(IDbContextTransaction Tx, IReadOnlyList<AllocatedSeat> Seats, IReadOnlyList<QueuePlace> Places)> ClaimWithQueueAsync(
        Guid journeyId, JourneyQuote quote, CreateBookingRequest request, long mask, IReadOnlyList<(string? Berth, int Count)> groups, CancellationToken ct)
    {
        for (var attempt = 1; ; attempt++)
        {
            var tx = await db.Database.BeginTransactionAsync(ct);
            try
            {
                await inventory.LockQueueAsync(tx, journeyId, quote.TravelClass, ct);
                var seats = await ClaimGroupsAsync(tx, journeyId, quote.TravelClass, request.Quota, mask, groups, skipLocked: false, ct);
                var shortfall = request.Passengers.Count - seats.Count;
                if (shortfall == 0)
                {
                    return (tx, seats, []);
                }

                var waiting = await inventory.WaitingCountsAsync(tx, journeyId, quote.TravelClass, ct);
                var places = new List<QueuePlace>(shortfall);

                if (request.Quota == Quotas.General && SeatPlan.HasRac(CoachLayouts.ByClass[quote.TravelClass]))
                {
                    var near = seats.Select(x => x.Coach).Distinct().ToList();
                    var rac = await inventory.ClaimAsync(tx, journeyId, quote.TravelClass, Quotas.Rac, mask, shortfall, null, near, skipLocked: false, ct);
                    var position = waiting.GetValueOrDefault((Quotas.General, PassengerStatus.Rac));
                    foreach (var half in rac)
                    {
                        places.Add(new QueuePlace(PassengerStatus.Rac, ++position, await inventory.NextQueueNoAsync(tx, ct), half));
                    }
                }

                var wl = waiting.GetValueOrDefault((request.Quota, PassengerStatus.Waitlisted));
                var remaining = shortfall - places.Count;
                if (remaining > 0 && wl + remaining > options.Value.WaitlistLimit)
                {
                    throw AppException.Conflict("waitlist_full",
                        $"No berths are left and the {Quotas.Names[request.Quota]} quota waiting list for {quote.TravelClass} is full.");
                }
                for (var i = 0; i < remaining; i++)
                {
                    places.Add(new QueuePlace(PassengerStatus.Waitlisted, ++wl, await inventory.NextQueueNoAsync(tx, ct), null));
                }
                return (tx, seats, places);
            }
            catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.DeadlockDetected && attempt < MaxAttempts)
            {
                await tx.DisposeAsync();
            }
            catch
            {
                await tx.DisposeAsync();
                throw;
            }
        }
    }

    public async Task<IReadOnlyList<Reservation>> ListAsync(Guid userId, CancellationToken ct) =>
        await db.Bookings.AsNoTracking()
            .Include(b => b.Passengers)
            .Include(b => b.Cancellations)
            .AsSplitQuery()
            .Where(b => b.UserId == userId)
            .OrderByDescending(b => b.CreatedAt)
            .Take(50)
            .ToListAsync(ct);

    public async Task<Reservation> GetAsync(string pnr, Guid? ownerId, CancellationToken ct)
    {
        var booking = await db.Bookings.AsNoTracking()
            .Include(b => b.Passengers)
            .Include(b => b.Cancellations)
            .AsSplitQuery()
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
            metrics.Closed("paid");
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
            .Select(TicketPassenger)
            .ToList());

    private static TicketPassenger TicketPassenger(Passenger p) => new(
        p.Index, p.Name, p.Age, p.Gender, p.Status,
        p.Status is PassengerStatus.Confirmed or PassengerStatus.Rac ? p.Coach : null,
        p.Status is PassengerStatus.Confirmed or PassengerStatus.Rac ? p.SeatNo : null,
        p.Status is PassengerStatus.Confirmed or PassengerStatus.Rac ? p.Berth : null,
        p.Position);

    /// <summary>Gives up a held (unpaid) booking and frees its seats at once.</summary>
    public async Task<Reservation> ReleaseAsync(string pnr, Guid ownerId, CancellationToken ct)
    {
        var booking = await GetAsync(pnr, ownerId, ct);
        var released = await CloseHeldAsync([booking.Id], BookingStatus.Released, null, ct);
        metrics.Closed("released", released.Count);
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

        if (due.Count == 0)
        {
            return 0;
        }
        var expired = (await CloseHeldAsync(due, BookingStatus.Expired, now, ct)).Count;
        metrics.Closed("expired", expired);
        return expired;
    }

    /// <summary>
    /// Moves held bookings to a closed status and frees their seats in one
    /// transaction. Only rows still on hold (and, for expiry, past deadline)
    /// are touched, so a concurrent confirm and expire can never both win.
    /// Freed berths go to the waiting queue in the same transaction.
    /// </summary>
    private async Task<IReadOnlyList<Guid>> CloseHeldAsync(IReadOnlyList<Guid> ids, string status, DateTimeOffset? expiredBy, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var queues = await QueuesOfAsync(ids, ct);

        return await InQueueTransactionAsync(queues, async tx =>
        {
            // Lock and claim the rows; SKIP LOCKED lets several sweepers share the work.
            var closed = await inventory.LockHeldAsync(tx, ids, expiredBy, ct);
            if (closed.Count == 0)
            {
                return closed;
            }

            await inventory.ReleaseAsync(tx, closed, null, ct);
            await db.Bookings.Where(b => closed.Contains(b.Id))
                .ExecuteUpdateAsync(s => s.SetProperty(b => b.Status, status).SetProperty(b => b.ClosedAt, now), ct);
            await db.Set<Passenger>().Where(p => closed.Contains(p.BookingId))
                .ExecuteUpdateAsync(s => s.SetProperty(p => p.Status, PassengerStatus.Released).SetProperty(p => p.Position, (int?)null), ct);

            foreach (var (journeyId, travelClass) in queues)
            {
                await PromoteAsync(tx, journeyId, travelClass, ct);
            }
            return closed;
        }, ct);
    }

    /// <summary>Gives freed berths to waiting passengers on every queue with someone waiting (a safety net run by the worker).</summary>
    public async Task<int> PromoteWaitingAsync(int maxQueues, CancellationToken ct)
    {
        var today = DateOnly.FromDateTime(clock.GetUtcNow().ToOffset(TimeSpan.FromHours(5.5)).DateTime);
        var queues = await db.Bookings.AsNoTracking()
            .Where(b => (b.Status == BookingStatus.PendingPayment || b.Status == BookingStatus.Confirmed) && b.RunDate >= today.AddDays(-2)
                && b.Passengers.Any(p => p.Status == PassengerStatus.Rac || p.Status == PassengerStatus.Waitlisted))
            .Select(b => new { b.JourneyId, b.TravelClass })
            .Distinct()
            .Take(maxQueues)
            .ToListAsync(ct);

        var promoted = 0;
        foreach (var q in queues)
        {
            promoted += await InQueueTransactionAsync([(q.JourneyId, q.TravelClass)], tx => PromoteAsync(tx, q.JourneyId, q.TravelClass, ct), ct);
        }
        return promoted;
    }

    /// <summary>
    /// Moves waiting passengers up while berths are free for their leg: RAC
    /// first, then WL (to a berth, or to RAC in General quota), oldest first.
    /// Seats other transactions are claiming are skipped, never waited for;
    /// the worker's periodic pass picks up anything missed. Caller holds the
    /// queue lock. Paid bookings that changed get a status update event.
    /// </summary>
    private async Task<int> PromoteAsync(IDbContextTransaction tx, Guid journeyId, string travelClass, CancellationToken ct)
    {
        var hasRac = SeatPlan.HasRac(CoachLayouts.ByClass[travelClass]);
        var changed = new HashSet<Guid>();
        var moves = 0;

        foreach (var w in await inventory.WaitingAsync(tx, journeyId, travelClass, 500, ct))
        {
            var berth = await ClaimOneAsync(tx, journeyId, travelClass, w.Quota, w.SegmentMask, w.BerthPreference, ct);
            if (berth is not null)
            {
                if (w.Status == PassengerStatus.Rac && w.Coach is not null && w.SeatNo is { } seatNo)
                {
                    await inventory.ReleaseShareAsync(tx, journeyId, w.Coach, seatNo, w.Share, w.SegmentMask, ct);
                }
                await MovePassengerAsync(w, PassengerStatus.Confirmed, berth, ct);
            }
            else if (w.Status == PassengerStatus.Waitlisted && w.Quota == Quotas.General && hasRac
                && await ClaimOneAsync(tx, journeyId, travelClass, Quotas.Rac, w.SegmentMask, null, ct) is { } half)
            {
                await MovePassengerAsync(w, PassengerStatus.Rac, half, ct);
            }
            else
            {
                continue;
            }
            changed.Add(w.BookingId);
            moves++;
        }

        await inventory.RenumberAsync(tx, journeyId, travelClass, ct);

        if (changed.Count > 0)
        {
            var paid = await db.Bookings.AsNoTracking().Include(b => b.Passengers)
                .Where(b => changed.Contains(b.Id) && b.Status == BookingStatus.Confirmed)
                .ToListAsync(ct);
            foreach (var b in paid)
            {
                await publish.Publish(new BookingStatusChanged(
                    Guid.CreateVersion7(), b.Id, b.Pnr, b.ContactName, b.ContactEmail, b.TrainNumber, b.TrainName,
                    b.FromCode, b.ToCode, b.Departure, b.TravelClass,
                    b.Passengers.OrderBy(p => p.Index).Select(TicketPassenger).ToList()), ct);
            }
            LogPromoted(logger, moves, journeyId, travelClass);
        }
        _promotedInTransaction += moves;
        return moves;
    }

    private async Task<AllocatedSeat?> ClaimOneAsync(IDbContextTransaction tx, Guid journeyId, string travelClass, string quota, long mask, string? berth, CancellationToken ct)
    {
        var got = await inventory.ClaimAsync(tx, journeyId, travelClass, quota, mask, 1, berth, [], skipLocked: true, ct);
        return got.Count > 0 ? got[0] : null;
    }

    private Task<int> MovePassengerAsync(WaitingPassenger w, string status, AllocatedSeat seat, CancellationToken ct) =>
        db.Set<Passenger>()
            .Where(p => p.BookingId == w.BookingId && p.Index == w.Index && p.Status == w.Status)
            .ExecuteUpdateAsync(s => s
                .SetProperty(p => p.Status, status)
                .SetProperty(p => p.Coach, seat.Coach)
                .SetProperty(p => p.SeatNo, seat.SeatNo)
                .SetProperty(p => p.Berth, seat.Berth)
                .SetProperty(p => p.Share, seat.Share)
                .SetProperty(p => p.Position, (int?)null), ct);

    /// <summary>What cancelling these passengers (all still travelling, if none given) would refund.</summary>
    public async Task<(Reservation Booking, CancellationQuote Quote)> QuoteCancellationAsync(string pnr, Guid ownerId, IReadOnlyCollection<int>? numbers, CancellationToken ct)
    {
        var booking = await GetAsync(pnr, ownerId, ct);
        var chosen = Cancellable(booking, numbers);
        return (booking, CancellationRules.Quote(booking, chosen, clock.GetUtcNow(), TimeSpan.FromHours(options.Value.ChartHours)));
    }

    /// <summary>Cancels passengers of a paid booking, frees their berths for the queue, and asks payment to refund.</summary>
    public async Task<Reservation> CancelAsync(string pnr, Guid ownerId, IReadOnlyCollection<int>? numbers, CancellationToken ct)
    {
        var (booking, _) = await QuoteCancellationAsync(pnr, ownerId, numbers, ct);
        var indexes = Cancellable(booking, numbers).Select(p => p.Index).ToList();
        var chartLead = TimeSpan.FromHours(options.Value.ChartHours);
        await CancelPassengersAsync(booking, indexes, "Cancelled by the customer.",
            (fresh, passengers) => CancellationRules.Quote(fresh, passengers, clock.GetUtcNow(), chartLead), ct);
        return await GetAsync(pnr, ownerId, ct);
    }

    /// <summary>
    /// Chart preparation: passengers of paid bookings still waitlisted this
    /// close to departure will not travel, so they are cancelled and refunded
    /// in full. RAC passengers travel (sharing a berth) and keep their place.
    /// </summary>
    public async Task<int> PrepareChartsAsync(int batchSize, CancellationToken ct)
    {
        var horizon = clock.GetUtcNow().AddHours(options.Value.ChartHours).ToOffset(TimeSpan.FromHours(5.5)).DateTime;
        var due = await db.Bookings.AsNoTracking()
            .Include(b => b.Passengers)
            .Where(b => b.Status == BookingStatus.Confirmed && b.Departure <= horizon
                && b.Passengers.Any(p => p.Status == PassengerStatus.Waitlisted))
            .OrderBy(b => b.Departure)
            .Take(batchSize)
            .ToListAsync(ct);

        foreach (var booking in due)
        {
            var waitlisted = booking.Passengers.Where(p => p.Status == PassengerStatus.Waitlisted).Select(p => p.Index).ToList();
            await CancelPassengersAsync(booking, waitlisted, ChartReason,
                CancellationRules.ChartRefund, ct);
        }
        return due.Count;
    }

    private static List<Passenger> Cancellable(Reservation booking, IReadOnlyCollection<int>? numbers)
    {
        if (booking.Status != BookingStatus.Confirmed)
        {
            throw AppException.Conflict("not_cancellable", booking.Status switch
            {
                BookingStatus.PendingPayment => "This booking hasn't been paid for. Release the hold instead.",
                BookingStatus.Cancelled => "This ticket has already been cancelled.",
                _ => "This booking is closed.",
            });
        }

        var active = booking.Passengers.Where(p => PassengerStatus.Active.Contains(p.Status)).ToList();
        if (numbers is null || numbers.Count == 0)
        {
            return active;
        }

        var unknown = numbers.FirstOrDefault(n => booking.Passengers.All(p => p.Index != n));
        if (unknown != 0)
        {
            throw AppException.Validation("unknown_passenger", $"This booking has no passenger {unknown}.");
        }
        var chosen = active.Where(p => numbers.Contains(p.Index)).ToList();
        if (chosen.Count != numbers.Distinct().Count())
        {
            throw AppException.Conflict("already_cancelled", "Some of these passengers have already been cancelled.");
        }
        return chosen;
    }

    private async Task CancelPassengersAsync(
        Reservation booking, List<short> indexes, string reason,
        Func<Reservation, IReadOnlyCollection<Passenger>, CancellationQuote> price, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var cancelled = await InQueueTransactionAsync([(booking.JourneyId, booking.TravelClass)], async tx =>
        {
            // Re-read under a row lock: a concurrent cancellation of the same passengers must lose.
            await db.Database.ExecuteSqlAsync($"SELECT 1 FROM booking.bookings WHERE id = {booking.Id} FOR UPDATE", ct);
            var fresh = await db.Bookings.AsNoTracking().Include(b => b.Passengers).FirstAsync(b => b.Id == booking.Id, ct);
            var passengers = fresh.Passengers.Where(p => indexes.Contains(p.Index) && PassengerStatus.Active.Contains(p.Status)).ToList();
            if (fresh.Status != BookingStatus.Confirmed || passengers.Count != indexes.Count)
            {
                throw AppException.Conflict("already_cancelled", "Some of these passengers have already been cancelled.");
            }
            var quote = price(fresh, passengers);

            await inventory.ReleaseAsync(tx, indexes.Select(_ => fresh.Id).ToList(), indexes, ct);
            await db.Set<Passenger>()
                .Where(p => p.BookingId == fresh.Id && indexes.Contains(p.Index))
                .ExecuteUpdateAsync(s => s.SetProperty(p => p.Status, PassengerStatus.Cancelled).SetProperty(p => p.Position, (int?)null), ct);

            var fully = fresh.Passengers.Count(p => PassengerStatus.Active.Contains(p.Status)) == passengers.Count;
            await db.Bookings.Where(b => b.Id == fresh.Id).ExecuteUpdateAsync(s => s
                .SetProperty(b => b.RefundedAmount, b => b.RefundedAmount + quote.Refund)
                .SetProperty(b => b.Status, b => fully ? BookingStatus.Cancelled : b.Status)
                .SetProperty(b => b.ClosedAt, b => fully ? now : b.ClosedAt), ct);

            var cancellation = new Cancellation
            {
                BookingId = fresh.Id,
                Passengers = indexes.Select(i => (int)i).Order().ToArray(),
                Charge = quote.Charge,
                Refund = quote.Refund,
                Reason = reason,
                CreatedAt = now,
            };
            db.Cancellations.Add(cancellation);

            await publish.Publish(new BookingCancelled(
                cancellation.Id, fresh.Id, fresh.Pnr, fresh.PaymentId, quote.Refund, quote.Charge, reason, fully,
                cancellation.Passengers, fresh.ContactName, fresh.ContactEmail, fresh.TrainNumber, fresh.TrainName, fresh.Departure), ct);

            await PromoteAsync(tx, fresh.JourneyId, fresh.TravelClass, ct);
            LogCancelled(logger, fresh.Pnr, cancellation.Passengers.Length, quote.Refund);
            return cancellation.Passengers.Length;
        }, ct);
        metrics.Cancelled(cancelled, reason == ChartReason ? "chart" : "customer");
    }

    private async Task<List<(Guid JourneyId, string TravelClass)>> QueuesOfAsync(IReadOnlyList<Guid> ids, CancellationToken ct) =>
        (await db.Bookings.AsNoTracking()
            .Where(b => ids.Contains(b.Id))
            .Select(b => new { b.JourneyId, b.TravelClass })
            .Distinct()
            .ToListAsync(ct))
        .Select(q => (q.JourneyId, q.TravelClass))
        .OrderBy(q => q.JourneyId).ThenBy(q => q.TravelClass, StringComparer.Ordinal)
        .ToList();

    /// <summary>
    /// Runs <paramref name="work"/> in a transaction that holds the queue locks
    /// of <paramref name="queues"/> (taken first, in a fixed order), saves the
    /// outbox messages it published and commits. Deadlocks are retried.
    /// </summary>
    private async Task<T> InQueueTransactionAsync<T>(IReadOnlyList<(Guid JourneyId, string TravelClass)> queues, Func<IDbContextTransaction, Task<T>> work, CancellationToken ct)
    {
        for (var attempt = 1; ; attempt++)
        {
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            _promotedInTransaction = 0;
            try
            {
                foreach (var (journeyId, travelClass) in queues)
                {
                    await inventory.LockQueueAsync(tx, journeyId, travelClass, ct);
                }
                var result = await work(tx);
                await db.SaveChangesAsync(ct); // outbox messages and new rows
                await tx.CommitAsync(ct);
                metrics.Promoted(_promotedInTransaction);
                return result;
            }
            catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.DeadlockDetected && attempt < MaxAttempts)
            {
                db.ChangeTracker.Clear();
            }
        }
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
        Guid journeyId, long mask, IReadOnlyList<AllocatedSeat> seats, IReadOnlyList<QueuePlace> places, DateTimeOffset now)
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

        // With a shortfall, the first passengers get the berths and the rest queue in order.
        var seated = request.Passengers.Take(seats.Count).ToList();
        foreach (var (passenger, seat) in AssignSeats(seated, seats))
        {
            booking.Passengers.Add(NewPassenger(booking, passenger, PassengerStatus.Confirmed, seat, null, null));
        }
        foreach (var (passenger, place) in request.Passengers.Skip(seats.Count).Zip(places))
        {
            booking.Passengers.Add(NewPassenger(booking, passenger, place.Status, place.Seat, place.Position, place.QueueNo));
        }
        return booking;
    }

    private static Passenger NewPassenger(Reservation booking, PassengerRequest p, string status, AllocatedSeat? seat, int? position, long? queueNo) => new()
    {
        Index = (short)(booking.Passengers.Count + 1),
        Name = p.Name.Trim(),
        Age = (short)p.Age,
        Gender = p.Gender,
        BerthPreference = p.BerthPreference,
        Coach = seat?.Coach,
        SeatNo = seat?.SeatNo,
        Berth = seat?.Berth,
        Share = seat?.Share ?? 0,
        Status = status,
        Position = position,
        BookedStatus = status,
        BookedPosition = position,
        QueueNo = queueNo,
    };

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
                r.To.ToUpperInvariant(), r.Class.ToUpperInvariant(), r.Quota, r.OnlyIfConfirmed ? "cnf-only" : "");
        foreach (var p in r.Passengers)
        {
            canonical.Append('|').AppendJoin(',', p.Name.Trim(), p.Age, p.Gender, p.BerthPreference);
        }
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(canonical.ToString())));
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Promoted {Moves} waiting passenger(s) on journey {JourneyId} class {TravelClass}")]
    private static partial void LogPromoted(ILogger logger, int moves, Guid journeyId, string travelClass);

    [LoggerMessage(Level = LogLevel.Information, Message = "Cancelled {Passengers} passenger(s) on PNR {Pnr}, refund {Refund}")]
    private static partial void LogCancelled(ILogger logger, string pnr, int passengers, decimal refund);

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
