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
    public async Task SendOnceAsync(string key, EmailMessage message, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(message.ToAddress))
        {
            LogNoAddress(logger, key);
            return;
        }
        if (await sent.WasSentAsync(key))
        {
            return;
        }
        await sender.SendAsync(message, ct);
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

public sealed class PaymentRefundedConsumer(Mailer mailer) : IConsumer<PaymentRefunded>
{
    public Task Consume(ConsumeContext<PaymentRefunded> context) =>
        mailer.SendOnceAsync($"refund:{context.Message.PaymentId}", Templates.Refund(context.Message), context.CancellationToken);
}
