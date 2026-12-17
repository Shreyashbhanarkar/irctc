using System.Diagnostics.Metrics;
using MassTransit;
using RailBook.Messaging.Contracts;
using StackExchange.Redis;

namespace RailBook.Notification.Email;

/// <summary>Remembers which messages already produced an email, so redeliveries don't send twice.</summary>
public interface ISentLog
{
    Task<bool> WasSentAsync(string key);
    Task MarkSentAsync(string key);
}

internal sealed class ValkeySentLog(IConnectionMultiplexer valkey) : ISentLog
{
    private static readonly TimeSpan Keep = TimeSpan.FromDays(7);

    public Task<bool> WasSentAsync(string key) => valkey.GetDatabase().KeyExistsAsync($"notification:sent:{key}");

    public Task MarkSentAsync(string key) => valkey.GetDatabase().StringSetAsync($"notification:sent:{key}", "1", Keep);
}

/// <summary>
/// Sends one email per message. Checked before and recorded after sending:
/// a crash in between can still send twice, which beats never sending.
/// </summary>
public sealed partial class Mailer(IEmailSender sender, ISentLog sent, ILogger<Mailer> logger)
{
    private static readonly Meter Meter = new("RailBook.Notification");
    private static readonly Counter<long> Emails = Meter.CreateCounter<long>(
        "railbook.notification.emails", "{email}", "Emails handled, by kind and outcome (sent, duplicate, failed).");

    public async Task SendOnceAsync(string key, EmailMessage message, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(message.ToAddress))
        {
            LogNoAddress(logger, key);
            return;
        }
        var kind = new KeyValuePair<string, object?>("kind", key.Split(':')[0]);
        if (await sent.WasSentAsync(key))
        {
            Emails.Add(1, kind, new("outcome", "duplicate"));
            return;
        }
        try
        {
            await sender.SendAsync(message, ct);
        }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            Emails.Add(1, kind, new("outcome", "failed"));
            throw; // the bus retries and eventually dead-letters
        }
        Emails.Add(1, kind, new("outcome", "sent"));
        await sent.MarkSentAsync(key);
        LogSent(logger, message.Subject);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Sent \"{Subject}\"")]
    private static partial void LogSent(ILogger logger, string subject);

    [LoggerMessage(Level = LogLevel.Warning, Message = "No email address for {Key}; nothing sent")]
    private static partial void LogNoAddress(ILogger logger, string key);
}

public sealed class BookingConfirmedConsumer(Mailer mailer) : IConsumer<BookingConfirmed>
{
    public Task Consume(ConsumeContext<BookingConfirmed> context) =>
        mailer.SendOnceAsync($"ticket:{context.Message.BookingId}", Templates.Ticket(context.Message), context.CancellationToken);
}

/// <summary>Refunds for payments that never became a ticket. Cancellation refunds are covered by the cancellation email.</summary>
public sealed class PaymentRefundedConsumer(Mailer mailer) : IConsumer<PaymentRefunded>
{
    public Task Consume(ConsumeContext<PaymentRefunded> context) =>
        context.Message.CancellationId is null
            ? mailer.SendOnceAsync($"refund:{context.Message.PaymentId}:{context.Message.RefundId}", Templates.Refund(context.Message), context.CancellationToken)
            : Task.CompletedTask;
}

public sealed class BookingCancelledConsumer(Mailer mailer) : IConsumer<BookingCancelled>
{
    public Task Consume(ConsumeContext<BookingCancelled> context) =>
        mailer.SendOnceAsync($"cancel:{context.Message.CancellationId}", Templates.Cancellation(context.Message), context.CancellationToken);
}

public sealed class BookingStatusChangedConsumer(Mailer mailer) : IConsumer<BookingStatusChanged>
{
    public Task Consume(ConsumeContext<BookingStatusChanged> context) =>
        mailer.SendOnceAsync($"status:{context.Message.ChangeId}", Templates.StatusUpdate(context.Message), context.CancellationToken);
}
