using System.Globalization;
using System.Net;
using System.Text;
using RailBook.Messaging.Contracts;

namespace RailBook.Notification.Email;

/// <summary>
/// Plain, table-based HTML (what mail clients render reliably) with a text
/// alternative. Every value from a message is HTML-encoded.
/// </summary>
public static class Templates
{
    // Explicit rather than CultureInfo("en-IN"): the service images run with invariant globalization.
    private static readonly NumberFormatInfo India = new()
    {
        CurrencySymbol = "\u20b9",
        CurrencyGroupSizes = [3, 2],
        CurrencyPositivePattern = 0,
        CurrencyNegativePattern = 1,
    };

    private static readonly Dictionary<string, string> Berths = new()
    {
        ["LB"] = "Lower",
        ["MB"] = "Middle",
        ["UB"] = "Upper",
        ["SL"] = "Side lower",
        ["SU"] = "Side upper",
        ["WS"] = "Window",
        ["MS"] = "Middle",
        ["AS"] = "Aisle",
    };

    private static readonly Dictionary<string, string> Genders = new() { ["M"] = "Male", ["F"] = "Female", ["T"] = "Transgender" };

    public static EmailMessage Ticket(BookingConfirmed b)
    {
        var subject = $"Booking confirmed: PNR {b.Pnr}, {b.TrainNumber} {b.FromCode} to {b.ToCode} on {b.Departure.ToString("dd MMM", CultureInfo.InvariantCulture)}";

        var rows = new StringBuilder();
        foreach (var p in b.Passengers)
        {
            rows.Append(CultureInfo.InvariantCulture, $"""
                <tr>
                  <td style="{Cell}">{p.Number}</td>
                  <td style="{Cell}"><strong>{E(p.Name)}</strong></td>
                  <td style="{Cell}">{p.Age}</td>
                  <td style="{Cell}">{E(Genders.GetValueOrDefault(p.Gender, p.Gender))}</td>
                  <td style="{Cell}color:#1c6b3e;font-weight:700;">{E(p.Status)}</td>
                  <td style="{Cell}">{E(Berth(p))}</td>
                </tr>
                """);
        }

        var html = Layout($"""
            <p style="margin:0 0 16px;">Dear {E(b.ContactName)},</p>
            <p style="margin:0 0 20px;">Your booking is confirmed. Please carry a photo ID for every passenger.</p>
            <table role="presentation" width="100%" style="border-collapse:collapse;border:1px solid #dde1e7;border-radius:6px;">
              <tr>
                <td style="padding:16px 20px;border-bottom:1px solid #eceef2;">
                  <div style="font-size:12px;color:#6b7482;text-transform:uppercase;letter-spacing:.04em;">PNR</div>
                  <div style="font-size:22px;font-weight:700;letter-spacing:.04em;">{E(b.Pnr)}</div>
                </td>
                <td style="padding:16px 20px;border-bottom:1px solid #eceef2;text-align:right;">
                  <div style="font-size:12px;color:#6b7482;text-transform:uppercase;letter-spacing:.04em;">Fare paid</div>
                  <div style="font-size:18px;font-weight:700;">{Money(b.TotalFare)}</div>
                </td>
              </tr>
              <tr>
                <td colspan="2" style="padding:16px 20px;">
                  <div style="font-weight:600;"><span style="color:#1b3a6b;">{E(b.TrainNumber)}</span> {E(b.TrainName)}</div>
                  <table role="presentation" width="100%" style="margin-top:12px;border-collapse:collapse;">
                    <tr>
                      <td><div style="font-size:20px;font-weight:600;">{b.Departure.ToString("HH:mm", CultureInfo.InvariantCulture)}</div>
                          <div><strong>{E(b.FromCode)}</strong> {E(b.FromName)}</div>
                          <div style="font-size:12px;color:#6b7482;">{Day(b.Departure)}</div></td>
                      <td style="text-align:right;"><div style="font-size:20px;font-weight:600;">{b.Arrival.ToString("HH:mm", CultureInfo.InvariantCulture)}</div>
                          <div><strong>{E(b.ToCode)}</strong> {E(b.ToName)}</div>
                          <div style="font-size:12px;color:#6b7482;">{Day(b.Arrival)}</div></td>
                    </tr>
                  </table>
                  <div style="margin-top:12px;font-size:13px;color:#535b68;">Class {E(b.TravelClass)} &middot; Quota {E(b.Quota)}</div>
                </td>
              </tr>
            </table>
            <table width="100%" style="margin-top:20px;border-collapse:collapse;font-size:13px;">
              <tr style="background:#fafbfc;">
                <th style="{Head}">#</th><th style="{Head}">Name</th><th style="{Head}">Age</th>
                <th style="{Head}">Gender</th><th style="{Head}">Status</th><th style="{Head}">Coach / Berth</th>
              </tr>
              {rows}
            </table>
            """);

        var text = new StringBuilder()
            .AppendLine(CultureInfo.InvariantCulture, $"Dear {b.ContactName},")
            .AppendLine()
            .AppendLine("Your booking is confirmed. Please carry a photo ID for every passenger.")
            .AppendLine()
            .AppendLine(CultureInfo.InvariantCulture, $"PNR: {b.Pnr}")
            .AppendLine(CultureInfo.InvariantCulture, $"Train: {b.TrainNumber} {b.TrainName}")
            .AppendLine(CultureInfo.InvariantCulture, $"From: {b.FromName} ({b.FromCode}), departs {Day(b.Departure)} {b.Departure.ToString("HH:mm", CultureInfo.InvariantCulture)}")
            .AppendLine(CultureInfo.InvariantCulture, $"To:   {b.ToName} ({b.ToCode}), arrives {Day(b.Arrival)} {b.Arrival.ToString("HH:mm", CultureInfo.InvariantCulture)}")
            .AppendLine(CultureInfo.InvariantCulture, $"Class {b.TravelClass}, quota {b.Quota}. Fare paid {Money(b.TotalFare)}.")
            .AppendLine();
        foreach (var p in b.Passengers)
        {
            text.AppendLine(CultureInfo.InvariantCulture, $"{p.Number}. {p.Name}, {p.Age} {p.Gender}: {p.Status} {Berth(p)}");
        }

        return new EmailMessage(b.ContactName, b.ContactEmail, subject, html, text.ToString());
    }

    public static EmailMessage Refund(PaymentRefunded r)
    {
        var subject = $"Refund of {Money(r.Amount)} for PNR {r.Pnr}";
        var html = Layout($"""
            <p style="margin:0 0 16px;">Dear {E(r.ContactName)},</p>
            <p style="margin:0 0 16px;">We could not issue a ticket for PNR <strong>{E(r.Pnr)}</strong>. {E(r.Reason)}</p>
            <p style="margin:0 0 16px;">The full amount of <strong>{Money(r.Amount)}</strong> has been refunded to your original payment method.
               Banks usually show it within 5 to 7 working days.</p>
            <p style="margin:0;font-size:13px;color:#535b68;">Refund reference: {E(r.RefundId)}</p>
            """);
        var text = $"""
            Dear {r.ContactName},

            We could not issue a ticket for PNR {r.Pnr}. {r.Reason}

            The full amount of {Money(r.Amount)} has been refunded to your original payment method.
            Banks usually show it within 5 to 7 working days.

            Refund reference: {r.RefundId}
            """;
        return new EmailMessage(r.ContactName, r.ContactEmail, subject, html, text);
    }

    private const string Cell = "padding:8px 10px;border-bottom:1px solid #eceef2;";
    private const string Head = "padding:8px 10px;border-bottom:1px solid #dde1e7;text-align:left;font-size:11px;color:#535b68;text-transform:uppercase;letter-spacing:.04em;";

    private static string Layout(string body) => $"""
        <!doctype html>
        <html><body style="margin:0;padding:24px;background:#f5f6f8;font-family:Inter,Segoe UI,Roboto,Arial,sans-serif;color:#161a1f;font-size:14px;line-height:1.5;">
          <table role="presentation" width="100%" style="max-width:640px;margin:0 auto;background:#fff;border:1px solid #dde1e7;border-radius:8px;">
            <tr><td style="padding:16px 24px;border-bottom:1px solid #dde1e7;font-weight:700;color:#1b3a6b;">RailBook</td></tr>
            <tr><td style="padding:24px;">{body}</td></tr>
            <tr><td style="padding:12px 24px;border-top:1px solid #dde1e7;font-size:12px;color:#6b7482;">This is an automated message. Sample timetable; times and fares are approximate.</td></tr>
          </table>
        </body></html>
        """;

    private static string Berth(TicketPassenger p) =>
        p.Coach is null ? "-" : $"{p.Coach} / {p.Seat} / {Berths.GetValueOrDefault(p.Berth ?? "", p.Berth ?? "")}";

    private static string Day(DateTime value) => value.ToString("ddd, dd MMM yyyy", CultureInfo.InvariantCulture);

    private static string Money(decimal amount) => amount.ToString("C0", India);

    private static string E(string? value) => WebUtility.HtmlEncode(value ?? "");
}
