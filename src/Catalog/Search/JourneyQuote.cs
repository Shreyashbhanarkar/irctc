using RailBook.BuildingBlocks.Errors;
using RailBook.Catalog.Data;

namespace RailBook.Catalog.Search;

/// <summary>
/// Everything the booking service needs to sell one leg of one train run:
/// which run (origin date), which segments, the timings and the fare.
/// </summary>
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

public static class JourneyQuotes
{
    /// <param name="date">Date of departure from <paramref name="fromCode"/> (IST), not the origin date.</param>
    public static JourneyQuote Quote(TimetableSnapshot snapshot, string number, string fromCode, string toCode, DateOnly date, string classCode)
    {
        if (!snapshot.TrainsByNumber.TryGetValue(number, out var train))
        {
            throw AppException.NotFound("train_not_found", $"No train with number '{number}'.");
        }

        var stops = train.Stops;
        var fromIndex = IndexOf(stops, fromCode);
        var toIndex = IndexOf(stops, toCode);
        if (fromIndex < 0 || stops[fromIndex].Departure is null)
        {
            throw AppException.Validation("not_on_route", $"Train {number} does not depart from '{fromCode}'.");
        }
        if (toIndex <= fromIndex || stops[toIndex].Arrival is null)
        {
            throw AppException.Validation("not_on_route", $"Train {number} does not reach '{toCode}' after '{fromCode}'.");
        }

        if (!train.Classes.Contains(classCode, StringComparer.OrdinalIgnoreCase) || !Fares.Classes.TryGetValue(classCode, out var travelClass))
        {
            throw AppException.Validation("class_not_offered", $"Train {number} has no {classCode} class.");
        }

        var board = stops[fromIndex];
        var alight = stops[toIndex];
        var runDate = date.AddDays(-board.DepartureDay);
        if ((train.RunDays & (1 << (int)runDate.DayOfWeek)) == 0)
        {
            throw AppException.Validation("not_running", $"Train {number} does not leave {board.Station.Name} on {date:ddd dd MMM}.");
        }

        var distance = alight.DistanceKm - board.DistanceKm;
        return new JourneyQuote(
            train.Number,
            train.Name,
            train.Type,
            runDate,
            train.Classes.Where(Fares.Classes.ContainsKey).ToList(),
            stops.Count - 1,
            TrainSearch.ToRef(board.Station),
            TrainSearch.ToRef(alight.Station),
            fromIndex,
            toIndex,
            date.ToDateTime(board.Departure!.Value),
            runDate.AddDays(alight.ArrivalDay).ToDateTime(alight.Arrival!.Value),
            distance,
            travelClass.Code,
            travelClass.Name,
            travelClass.IsAc,
            Fares.Calculate(travelClass.Code, train.Type, distance));
    }

    private static int IndexOf(List<TrainStop> stops, string code) =>
        stops.FindIndex(s => s.Station.Code.Equals(code, StringComparison.OrdinalIgnoreCase));
}
