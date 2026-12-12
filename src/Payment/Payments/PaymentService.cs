using MassTransit;
using Microsoft.EntityFrameworkCore;
using RailBook.BuildingBlocks.Errors;
using RailBook.Messaging.Contracts;
using RailBook.Payment.Data;
using RailBook.Payment.Gateway;

namespace RailBook.Payment.Payments;

public sealed partial class PaymentService(
    PaymentDb db,
    IBookingClient bookings,
    IPaymentGateway gateway,
    IPublishEndpoint publish,
    TimeProvider clock,
    ILogger<PaymentService> logger)
{
    private const string HeldStatus = "PENDING_PAYMENT";

    /// <summary>
    /// Starts (or resumes) paying for a held booking. Asking twice while the
    /// first attempt is still open returns the same gateway order.
    /// </summary>
    public async Task<Data.Payment> StartAsync(Guid userId, string pnr, CancellationToken ct)
    {
        var booking = await bookings.GetAsync(pnr, ct);
        if (booking is null || booking.UserId != userId)
        {
            throw AppException.NotFound("booking_not_found", $"No booking with PNR {pnr}.");
        }

        var now = clock.GetUtcNow();
        if (booking.Status != HeldStatus)
        {
            throw AppException.Conflict("not_payable", booking.Status == "CONFIRMED"
                ? "This booking is already paid for."
                : "This booking is no longer on hold, so it can't be paid for.");
        }
        if (booking.HoldExpiresAt <= now)
        {
            throw AppException.Conflict("hold_expired", "The hold on these seats has ended. Please book again.");
        }

        var open = await db.Payments
            .Where(p => p.BookingId == booking.Id && (p.Status == PaymentStatus.Created || p.Status == PaymentStatus.Succeeded))
            .OrderByDescending(p => p.CreatedAt)
            .FirstOrDefaultAsync(ct);
        if (open?.Status == PaymentStatus.Succeeded)
        {
            throw AppException.Conflict("already_paid", "Payment for this booking has already been received.");
        }
        if (open is not null && open.Amount == booking.TotalFare)
        {
            return open;
        }

        var paymentId = Guid.CreateVersion7();
        var order = await gateway.CreateOrderAsync(booking.TotalFare, booking.Pnr, $"/bookings/{booking.Pnr}?payment={paymentId}", ct);
        var payment = new Data.Payment
        {
            Id = paymentId,
            BookingId = booking.Id,
            Pnr = booking.Pnr,
            UserId = userId,
            Amount = booking.TotalFare,
            Status = PaymentStatus.Created,
            GatewayOrderId = order.OrderId,
            ContactName = booking.ContactName,
            ContactEmail = booking.ContactEmail,
            CreatedAt = now,
            HoldExpiresAt = booking.HoldExpiresAt,
        };
        db.Payments.Add(payment);
        await db.SaveChangesAsync(ct);
        return payment;
    }

    public async Task<Data.Payment> GetAsync(Guid id, Guid userId, CancellationToken ct) =>
        await db.Payments.AsNoTracking().FirstOrDefaultAsync(p => p.Id == id && p.UserId == userId, ct)
            ?? throw AppException.NotFound("payment_not_found", "No such payment.");

    /// <summary>
    /// Applies a verified provider webhook. Idempotent: the status change is
    /// conditional, so a re-delivered webhook changes nothing and publishes nothing.
    /// </summary>
    public async Task ApplyWebhookAsync(WebhookEvent webhook, CancellationToken ct)
    {
        var payment = await db.Payments.AsNoTracking().FirstOrDefaultAsync(p => p.GatewayOrderId == webhook.OrderId, ct)
            ?? throw AppException.NotFound("payment_not_found", $"No payment for order {webhook.OrderId}.");

        var now = clock.GetUtcNow();
        await using var tx = await db.Database.BeginTransactionAsync(ct);

        switch (webhook.Event)
        {
            case WebhookEvent.Captured:
                if (webhook.Amount != payment.Amount || string.IsNullOrEmpty(webhook.TransactionId))
                {
                    throw new AppException(StatusCodes.Status422UnprocessableEntity, "amount_mismatch", "Webhook rejected",
                        "Captured amount does not match the payment.");
                }
                var captured = await db.Payments
                    .Where(p => p.Id == payment.Id && p.Status == PaymentStatus.Created)
                    .ExecuteUpdateAsync(s => s
                        .SetProperty(p => p.Status, PaymentStatus.Succeeded)
                        .SetProperty(p => p.TransactionId, webhook.TransactionId)
                        .SetProperty(p => p.PaidAt, now), ct);
                if (captured == 1)
                {
                    await publish.Publish(new PaymentSucceeded(payment.Id, payment.BookingId, payment.Pnr, payment.Amount, webhook.TransactionId, now), ct);
                    LogCaptured(logger, payment.Pnr, payment.Amount);
                }
                break;

            case WebhookEvent.Failed:
                await db.Payments
                    .Where(p => p.Id == payment.Id && p.Status == PaymentStatus.Created)
                    .ExecuteUpdateAsync(s => s
                        .SetProperty(p => p.Status, PaymentStatus.Failed)
                        .SetProperty(p => p.FailureReason, webhook.FailureReason ?? "Payment failed."), ct);
                break;

            default:
                return; // Unknown events are acknowledged and ignored, as providers add new ones.
        }

        await db.SaveChangesAsync(ct); // flushes the outbox message
        await tx.CommitAsync(ct);
    }

    /// <summary>Gives money back for a payment the booking could not use.</summary>
    public async Task RefundAsync(Guid paymentId, string reason, CancellationToken ct)
    {
        // Row lock: a rejection delivered twice at once must not refund twice.
        // Runs inside the consumer's outbox transaction, so the lock is held until commit.
        var payment = await db.Payments
            .FromSql($"SELECT * FROM payment.payments WHERE id = {paymentId} FOR UPDATE")
            .FirstOrDefaultAsync(ct);
        if (payment is null || payment.Status != PaymentStatus.Succeeded)
        {
            return; // already refunded, or never captured: nothing to give back
        }

        payment.RefundId = await gateway.RefundAsync(payment.TransactionId!, payment.Amount, ct);
        payment.Status = PaymentStatus.Refunded;
        payment.RefundedAt = clock.GetUtcNow();
        payment.FailureReason = reason;

        await publish.Publish(new PaymentRefunded(payment.Id, payment.Pnr, payment.Amount, payment.RefundId, reason, payment.ContactName, payment.ContactEmail), ct);
        await db.SaveChangesAsync(ct);
        LogRefunded(logger, payment.Pnr, payment.Amount, reason);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Captured payment for PNR {Pnr}: {Amount}")]
    private static partial void LogCaptured(ILogger logger, string pnr, decimal amount);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Refunded {Amount} for PNR {Pnr}: {Reason}")]
    private static partial void LogRefunded(ILogger logger, string pnr, decimal amount, string reason);
}

/// <summary>Booking couldn't use a captured payment (hold expired, or the booking was released): refund it.</summary>
public sealed class BookingPaymentRejectedConsumer(PaymentService payments) : IConsumer<BookingPaymentRejected>
{
    public Task Consume(ConsumeContext<BookingPaymentRejected> context) =>
        payments.RefundAsync(context.Message.PaymentId, context.Message.Reason, context.CancellationToken);
}
