using Microsoft.Extensions.Logging.Abstractions;
using RailBook.Messaging.Contracts;
using RailBook.Notification.Email;

namespace RailBook.Notification.Tests;

public sealed class NotificationTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static BookingConfirmed Confirmed(string name = "Asha Verma", string email = "asha@example.com") => new(
        Guid.CreateVersion7(), "8243782585", Guid.CreateVersion7(), name, email,
        "12951", "Mumbai Rajdhani", "MMCT", "Mumbai Central", "NDLS", "New Delhi",
        new DateTime(2027, 1, 15, 17, 0, 0), new DateTime(2027, 1, 16, 8, 32, 0), "3A", "GN", 2360m,
        [
            new TicketPassenger(1, "Asha Verma", 30, "F", "CNF", "B1", 12, "LB"),
            new TicketPassenger(2, "<b>Ravi</b> Verma", 36, "M", "CNF", "B1", 15, "UB"),
        ]);

    [Fact]
    public void The_ticket_email_carries_the_journey_and_every_passenger()
    {
        var mail = Templates.Ticket(Confirmed());

        Assert.Equal("asha@example.com", mail.ToAddress);
        Assert.Contains("8243782585", mail.Subject, StringComparison.Ordinal);
        foreach (var expected in new[] { "12951", "Mumbai Rajdhani", "MMCT", "NDLS", "B1", "Asha Verma" })
        {
            Assert.Contains(expected, mail.Html, StringComparison.Ordinal);
            Assert.Contains(expected, mail.Text, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Names_are_html_encoded()
    {
        var mail = Templates.Ticket(Confirmed());

        Assert.DoesNotContain("<b>Ravi</b>", mail.Html, StringComparison.Ordinal);
        Assert.Contains("&lt;b&gt;Ravi&lt;/b&gt;", mail.Html, StringComparison.Ordinal);
    }

    [Fact]
    public void The_refund_email_states_the_amount_and_reason()
    {
        var mail = Templates.Refund(new PaymentRefunded(Guid.CreateVersion7(), "8243782585", 1180m, "rfnd_1", "The hold on the seats had ended.", "Asha Verma", "asha@example.com"));

        Assert.Equal("asha@example.com", mail.ToAddress);
        Assert.Contains("8243782585", mail.Subject, StringComparison.Ordinal);
        Assert.Contains("\u20b91,180", mail.Text, StringComparison.Ordinal);
        Assert.Contains("The hold on the seats had ended.", mail.Html, StringComparison.Ordinal);
    }

    [Fact]
    public void A_ticket_with_waiting_passengers_says_so_and_shows_their_numbers()
    {
        var b = Confirmed() with
        {
            Passengers =
            [
                new TicketPassenger(1, "Asha Verma", 30, "F", "RAC", "S2", 7, "SL", 3),
                new TicketPassenger(2, "Ravi Verma", 36, "M", "WL", null, null, null, 12),
            ],
        };

        var mail = Templates.Ticket(b);

        Assert.StartsWith("Ticket booked", mail.Subject, StringComparison.Ordinal);
        Assert.Contains("RAC 3", mail.Html, StringComparison.Ordinal);
        Assert.Contains("WL 12", mail.Text, StringComparison.Ordinal);
        Assert.Contains("chart is prepared", mail.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void Cancellation_emails_state_who_was_cancelled_and_the_refund()
    {
        var partial = Templates.Cancellation(new BookingCancelled(
            Guid.CreateVersion7(), Guid.CreateVersion7(), "8243782585", Guid.CreateVersion7(), 380m, 120m, "Cancelled by the customer.", false, [2],
            "Asha Verma", "asha@example.com", "12951", "Mumbai Rajdhani", new DateTime(2027, 1, 15, 17, 0, 0)));
        Assert.Contains("\u20b9380 refund", partial.Subject, StringComparison.Ordinal);
        Assert.Contains("Passenger 2 on your ticket has been cancelled", partial.Text, StringComparison.Ordinal);
        Assert.Contains("charges \u20b9120", partial.Text, StringComparison.Ordinal);

        var noRefund = Templates.Cancellation(new BookingCancelled(
            Guid.CreateVersion7(), Guid.CreateVersion7(), "8243782585", Guid.CreateVersion7(), 0m, 650m, "Cancelled by the customer.", true, [1],
            "Asha Verma", "asha@example.com", "12951", "Mumbai Rajdhani", new DateTime(2027, 1, 15, 17, 0, 0)));
        Assert.Equal("Cancellation of PNR 8243782585", noRefund.Subject);
        Assert.Contains("Your ticket has been cancelled", noRefund.Text, StringComparison.Ordinal);
        Assert.Contains("No refund is due", noRefund.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void Status_updates_list_every_passenger_as_they_stand_now()
    {
        var mail = Templates.StatusUpdate(new BookingStatusChanged(
            Guid.CreateVersion7(), Guid.CreateVersion7(), "8243782585", "Asha Verma", "asha@example.com", "12951", "Mumbai Rajdhani",
            "MMCT", "NDLS", new DateTime(2027, 1, 15, 17, 0, 0), "3A",
            [new TicketPassenger(1, "Asha Verma", 30, "F", "CNF", "B2", 33, "LB"), new TicketPassenger(2, "Ravi Verma", 36, "M", "CNF", "B2", 36, "UB")]));

        Assert.Equal("PNR 8243782585: all passengers now confirmed", mail.Subject);
        Assert.Contains("B2 / 33 / Lower", mail.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void Fares_use_indian_digit_grouping() =>
        Assert.Contains("\u20b912,34,567", Templates.Refund(new PaymentRefunded(Guid.CreateVersion7(), "8243782585", 1234567m, "rfnd_1", "x", "A", "a@example.com")).Subject, StringComparison.Ordinal);

    [Fact]
    public async Task A_redelivered_message_sends_one_email()
    {
        var sender = new RecordingSender();
        var mailer = new Mailer(sender, new MemorySentLog(), NullLogger<Mailer>.Instance);
        var mail = Templates.Ticket(Confirmed());

        await mailer.SendOnceAsync("ticket:1", mail, Ct);
        await mailer.SendOnceAsync("ticket:1", mail, Ct);
        await mailer.SendOnceAsync("ticket:2", mail, Ct);

        Assert.Equal(2, sender.Sent.Count);
    }

    [Fact]
    public async Task A_failed_send_is_not_recorded_so_the_retry_sends()
    {
        var sender = new RecordingSender { FailNext = true };
        var mailer = new Mailer(sender, new MemorySentLog(), NullLogger<Mailer>.Instance);
        var mail = Templates.Ticket(Confirmed());

        await Assert.ThrowsAsync<InvalidOperationException>(() => mailer.SendOnceAsync("ticket:1", mail, Ct));
        await mailer.SendOnceAsync("ticket:1", mail, Ct);

        Assert.Single(sender.Sent);
    }

    [Fact]
    public async Task No_address_means_nothing_is_sent()
    {
        var sender = new RecordingSender();
        var mailer = new Mailer(sender, new MemorySentLog(), NullLogger<Mailer>.Instance);

        await mailer.SendOnceAsync("ticket:1", Templates.Ticket(Confirmed(email: "")), Ct);

        Assert.Empty(sender.Sent);
    }

    private sealed class RecordingSender : IEmailSender
    {
        public List<EmailMessage> Sent { get; } = [];
        public bool FailNext { get; set; }

        public Task SendAsync(EmailMessage message, CancellationToken ct)
        {
            if (FailNext)
            {
                FailNext = false;
                throw new InvalidOperationException("SMTP down");
            }
            Sent.Add(message);
            return Task.CompletedTask;
        }
    }

    private sealed class MemorySentLog : ISentLog
    {
        private readonly HashSet<string> _keys = [];
        public Task<bool> WasSentAsync(string key) => Task.FromResult(_keys.Contains(key));
        public Task MarkSentAsync(string key)
        {
            _keys.Add(key);
            return Task.CompletedTask;
        }
    }
}
