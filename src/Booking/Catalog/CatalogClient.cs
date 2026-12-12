using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json;
using RailBook.BuildingBlocks.Errors;

namespace RailBook.Booking.Catalog;

public sealed record StationRef(string Code, string Name, string City);

/// <summary>Mirror of catalog's <c>JourneyQuote</c>.</summary>
public sealed record JourneyQuote(
    string Number,
    string Name,
    string Type,
    DateOnly RunDate,
    IReadOnlyList<string> Classes,
    int Segments,
    StationRef From,
    StationRef To,
    int FromIndex,
    int ToIndex,
    DateTime Departure,
    DateTime Arrival,
    int DistanceKm,
    string TravelClass,
    string ClassName,
    bool IsAc,
    decimal Fare);

public interface ITrainCatalog
{
    /// <param name="boardingDate">Date of departure from <paramref name="origin"/> (IST).</param>
    Task<JourneyQuote> QuoteAsync(string train, string origin, string destination, DateOnly boardingDate, string travelClass, CancellationToken ct);
}

/// <summary>
/// Calls the catalog service. Catalog's validation errors (train not running,
/// class not offered...) are passed through to the caller unchanged.
/// </summary>
internal sealed class CatalogClient(HttpClient http) : ITrainCatalog
{
    public async Task<JourneyQuote> QuoteAsync(string train, string origin, string destination, DateOnly boardingDate, string travelClass, CancellationToken ct)
    {
        var url = string.Create(CultureInfo.InvariantCulture,
            $"/internal/journeys/quote?train={Uri.EscapeDataString(train)}&from={Uri.EscapeDataString(origin)}&to={Uri.EscapeDataString(destination)}&date={boardingDate:yyyy-MM-dd}&class={Uri.EscapeDataString(travelClass)}");
        using var response = await http.GetAsync(new Uri(url, UriKind.Relative), ct);

        if (response.IsSuccessStatusCode)
        {
            return await response.Content.ReadFromJsonAsync<JourneyQuote>(ct)
                ?? throw new InvalidOperationException("Catalog returned an empty quote.");
        }

        var status = (int)response.StatusCode;
        if (status is >= 400 and < 500)
        {
            var problem = await response.Content.ReadFromJsonAsync<JsonElement>(ct);
            var code = problem.TryGetProperty("code", out var c) ? c.GetString() : null;
            var detail = problem.TryGetProperty("detail", out var d) ? d.GetString() : null;
            throw new AppException(status, code ?? "invalid_journey", status == 404 ? "Not found" : "Invalid request", detail ?? "That journey cannot be booked.");
        }

        throw new HttpRequestException($"Catalog quote failed with {status}.", null, response.StatusCode);
    }
}
