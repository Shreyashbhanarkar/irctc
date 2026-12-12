using System.Net;
using System.Net.Http.Json;

namespace RailBook.Payment.Payments;

/// <summary>What payment needs to know about a booking before taking money for it.</summary>
public sealed record BookingSummary(
    Guid Id,
    string Pnr,
    Guid UserId,
    string Status,
    decimal TotalFare,
    DateTimeOffset HoldExpiresAt,
    string ContactName,
    string ContactEmail);

public interface IBookingClient
{
    Task<BookingSummary?> GetAsync(string pnr, CancellationToken ct);
}

internal sealed class BookingClient(HttpClient http) : IBookingClient
{
    public async Task<BookingSummary?> GetAsync(string pnr, CancellationToken ct)
    {
        using var response = await http.GetAsync(new Uri($"/internal/bookings/{Uri.EscapeDataString(pnr)}", UriKind.Relative), ct);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<BookingSummary>(ct);
    }
}
