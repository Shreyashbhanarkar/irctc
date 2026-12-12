using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using RailBook.BuildingBlocks.Errors;
using RailBook.BuildingBlocks.Time;
using RailBook.Catalog.Search;

namespace RailBook.Catalog.Endpoints;

public static class CatalogEndpoints
{
    public static IEndpointRouteBuilder MapCatalogEndpoints(this IEndpointRouteBuilder app)
    {
        var stations = app.MapGroup("/api/stations").WithTags("Stations");
        stations.MapGet("/", SearchStations);
        stations.MapGet("/{code}", GetStation);

        var trains = app.MapGroup("/api/trains").WithTags("Trains");
        trains.MapGet("/search", SearchTrains);
        trains.MapGet("/{number}", GetTrain);

        return app;
    }

    private static IResult SearchStations(Timetable timetable, string? q, int? limit)
    {
        var take = Math.Clamp(limit ?? 8, 1, 25);
        var found = TrainSearch.FindStations(timetable.Current, q ?? "", take);
        return Results.Ok(found.Select(TrainSearch.ToRef));
    }

    private static IResult GetStation(Timetable timetable, string code) =>
        timetable.Current.StationsByCode.TryGetValue(code, out var station)
            ? Results.Ok(TrainSearch.ToRef(station))
            : throw AppException.NotFound("station_not_found", $"No station with code '{code}'.");

    private static IResult SearchTrains(
        Timetable timetable,
        IOptions<SearchOptions> options,
        TimeProvider clock,
        string? from,
        string? to,
        DateOnly? date,
        [FromQuery(Name = "class")] string? travelClass)
    {
        var snapshot = timetable.Current;
        if (string.IsNullOrWhiteSpace(from) || string.IsNullOrWhiteSpace(to) || date is null)
        {
            throw AppException.Validation("missing_parameters", "From, to and date are required.");
        }
        if (!snapshot.StationsByCode.TryGetValue(from, out var origin))
        {
            throw AppException.Validation("unknown_from", $"Unknown station '{from}'.");
        }
        if (!snapshot.StationsByCode.TryGetValue(to, out var destination))
        {
            throw AppException.Validation("unknown_to", $"Unknown station '{to}'.");
        }
        if (origin.Id == destination.Id)
        {
            throw AppException.Validation("same_station", "From and to stations must be different.");
        }

        var today = IndianTime.Today(clock);
        var lastDate = today.AddDays(options.Value.AdvanceReservationDays);
        if (date < today || date > lastDate)
        {
            throw AppException.Validation("date_out_of_range",
                $"Choose a date between today and {lastDate:dd MMM yyyy} (booking opens {options.Value.AdvanceReservationDays} days ahead).");
        }
        if (travelClass is not null && !Fares.Classes.ContainsKey(travelClass))
        {
            throw AppException.Validation("unknown_class", $"Unknown class '{travelClass}'.");
        }

        var trains = TrainSearch.Find(snapshot, origin, destination, date.Value, travelClass);
        return Results.Ok(new
        {
            from = TrainSearch.ToRef(origin),
            to = TrainSearch.ToRef(destination),
            date = date.Value,
            trains,
        });
    }

    private static IResult GetTrain(Timetable timetable, string number) =>
        timetable.Current.TrainsByNumber.TryGetValue(number, out var train)
            ? Results.Ok(TrainSearch.Details(train))
            : throw AppException.NotFound("train_not_found", $"No train with number '{number}'.");
}
