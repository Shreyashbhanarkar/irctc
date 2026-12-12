using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using RailBook.BuildingBlocks.Time;

namespace RailBook.Catalog.Tests;

public sealed class CatalogApiTests(CatalogApiFactory factory) : IClassFixture<CatalogApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>Next date (from a week out) that falls on <paramref name="day"/>, in IST.</summary>
    private static string Next(DayOfWeek day)
    {
        var date = IndianTime.Today(TimeProvider.System).AddDays(7);
        while (date.DayOfWeek != day)
        {
            date = date.AddDays(1);
        }
        return date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    }

    [Fact]
    public async Task Station_lookup_ranks_exact_code_first()
    {
        using var client = factory.CreateClient();

        var stations = await client.GetFromJsonAsync<JsonElement[]>("/api/stations?q=nd", Ct);

        Assert.NotNull(stations);
        Assert.Equal("NDLS", stations[0].GetProperty("code").GetString());
    }

    [Fact]
    public async Task Station_name_matches_rank_above_city_matches()
    {
        using var client = factory.CreateClient();

        var stations = await client.GetFromJsonAsync<JsonElement[]>("/api/stations?q=mumbai", Ct);

        Assert.NotNull(stations);
        Assert.Equal("MMCT", stations[0].GetProperty("code").GetString());
        Assert.Contains(stations, s => s.GetProperty("code").GetString() == "BVI");
    }

    [Fact]
    public async Task Station_lookup_matches_city_names()
    {
        using var client = factory.CreateClient();

        var stations = await client.GetFromJsonAsync<JsonElement[]>("/api/stations?q=kolkata", Ct);

        Assert.NotNull(stations);
        Assert.Contains(stations, s => s.GetProperty("code").GetString() == "HWH");
    }

    [Fact]
    public async Task Search_returns_trains_in_departure_order_with_fares()
    {
        using var client = factory.CreateClient();

        var result = await client.GetFromJsonAsync<JsonElement>($"/api/trains/search?from=NDLS&to=MMCT&date={Next(DayOfWeek.Wednesday)}", Ct);

        var trains = result.GetProperty("trains").EnumerateArray().ToList();
        Assert.Equal(["12904", "12952"], trains.Select(t => t.GetProperty("number").GetString()));
        Assert.All(trains, t => Assert.All(t.GetProperty("classes").EnumerateArray(), c => Assert.True(c.GetProperty("fare").GetDecimal() > 0)));
    }

    [Fact]
    public async Task Search_only_returns_trains_running_that_day()
    {
        using var client = factory.CreateClient();

        // 12263 runs Tue/Fri only.
        var tuesday = await client.GetFromJsonAsync<JsonElement>($"/api/trains/search?from=PUNE&to=NZM&date={Next(DayOfWeek.Tuesday)}", Ct);
        var monday = await client.GetFromJsonAsync<JsonElement>($"/api/trains/search?from=PUNE&to=NZM&date={Next(DayOfWeek.Monday)}", Ct);

        Assert.Single(tuesday.GetProperty("trains").EnumerateArray());
        Assert.Empty(monday.GetProperty("trains").EnumerateArray());
    }

    [Fact]
    public async Task Search_uses_the_boarding_stations_day_for_overnight_trains()
    {
        using var client = factory.CreateClient();

        // 12301 leaves Howrah Mon-Sat and reaches Kanpur the next morning,
        // so boarding at Kanpur works Tue-Sun but not Monday.
        var sunday = await client.GetFromJsonAsync<JsonElement>($"/api/trains/search?from=CNB&to=NDLS&date={Next(DayOfWeek.Sunday)}", Ct);
        var monday = await client.GetFromJsonAsync<JsonElement>($"/api/trains/search?from=CNB&to=NDLS&date={Next(DayOfWeek.Monday)}", Ct);

        Assert.Contains(sunday.GetProperty("trains").EnumerateArray(), t => t.GetProperty("number").GetString() == "12301");
        Assert.DoesNotContain(monday.GetProperty("trains").EnumerateArray(), t => t.GetProperty("number").GetString() == "12301");
    }

    [Fact]
    public async Task Search_never_returns_trains_going_the_other_way()
    {
        using var client = factory.CreateClient();

        var result = await client.GetFromJsonAsync<JsonElement>($"/api/trains/search?from=MMCT&to=NDLS&date={Next(DayOfWeek.Wednesday)}", Ct);

        Assert.DoesNotContain(result.GetProperty("trains").EnumerateArray(), t => t.GetProperty("number").GetString() == "12952");
    }

    [Fact]
    public async Task Class_filter_excludes_trains_without_that_class()
    {
        using var client = factory.CreateClient();

        var result = await client.GetFromJsonAsync<JsonElement>($"/api/trains/search?from=NDLS&to=MMCT&date={Next(DayOfWeek.Wednesday)}&class=SL", Ct);

        Assert.Equal(["12904"], result.GetProperty("trains").EnumerateArray().Select(t => t.GetProperty("number").GetString()));
    }

    [Theory]
    [InlineData("from=PUNE&to=PUNE", "same_station")]
    [InlineData("from=XXXX&to=PUNE", "unknown_from")]
    public async Task Invalid_search_returns_problem_code(string query, string code)
    {
        using var client = factory.CreateClient();

        var response = await client.GetAsync($"/api/trains/search?{query}&date={Next(DayOfWeek.Monday)}", Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(code, (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task Dates_outside_the_booking_window_are_rejected()
    {
        using var client = factory.CreateClient();
        var past = IndianTime.Today(TimeProvider.System).AddDays(-1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var tooFar = IndianTime.Today(TimeProvider.System).AddDays(121).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync($"/api/trains/search?from=NDLS&to=MMCT&date={past}", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync($"/api/trains/search?from=NDLS&to=MMCT&date={tooFar}", Ct)).StatusCode);
    }

    [Fact]
    public async Task Train_details_include_full_route()
    {
        using var client = factory.CreateClient();

        var train = await client.GetFromJsonAsync<JsonElement>("/api/trains/12951", Ct);

        var stops = train.GetProperty("stops").EnumerateArray().ToList();
        Assert.Equal(7, stops.Count);
        Assert.Equal("MMCT", stops[0].GetProperty("station").GetProperty("code").GetString());
        Assert.Equal(2, stops[^1].GetProperty("day").GetInt32());
    }

    [Fact]
    public async Task Quote_resolves_run_date_segments_and_fare_for_a_leg()
    {
        using var client = factory.CreateClient();
        var date = Next(DayOfWeek.Wednesday);

        var quote = await client.GetFromJsonAsync<JsonElement>(
            $"/internal/journeys/quote?train=12952&from=KOTA&to=MMCT&date={date}&class=3A", Ct);

        Assert.Equal(6, quote.GetProperty("segments").GetInt32());
        Assert.Equal(1, quote.GetProperty("fromIndex").GetInt32());
        Assert.Equal(6, quote.GetProperty("toIndex").GetInt32());
        Assert.True(quote.GetProperty("fare").GetDecimal() > 0);
        Assert.Contains("3A", quote.GetProperty("classes").EnumerateArray().Select(c => c.GetString()));
    }

    [Fact]
    public async Task Quote_uses_origin_date_as_run_date_for_next_day_boardings()
    {
        using var client = factory.CreateClient();
        var train = await client.GetFromJsonAsync<JsonElement>("/api/trains/12952", Ct);
        var nextDayStop = train.GetProperty("stops").EnumerateArray()
            .First(s => s.GetProperty("day").GetInt32() == 2 && s.GetProperty("departure").ValueKind == JsonValueKind.String);
        var code = nextDayStop.GetProperty("station").GetProperty("code").GetString();
        var boarding = DateOnly.Parse(Next(DayOfWeek.Wednesday), CultureInfo.InvariantCulture);

        var quote = await client.GetFromJsonAsync<JsonElement>(
            $"/internal/journeys/quote?train=12952&from={code}&to=MMCT&date={boarding:yyyy-MM-dd}&class=3A", Ct);

        Assert.Equal(boarding.AddDays(-1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), quote.GetProperty("runDate").GetString());
    }

    [Theory]
    [InlineData("12952", "MMCT", "NDLS", "3A", "not_on_route")]
    [InlineData("12952", "NDLS", "MMCT", "SL", "class_not_offered")]
    [InlineData("99999", "NDLS", "MMCT", "3A", "train_not_found")]
    public async Task Quote_rejects_impossible_journeys(string train, string from, string to, string travelClass, string code)
    {
        using var client = factory.CreateClient();

        var response = await client.GetAsync(
            new Uri($"/internal/journeys/quote?train={train}&from={from}&to={to}&date={Next(DayOfWeek.Monday)}&class={travelClass}", UriKind.Relative), Ct);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);

        Assert.Equal(code, problem.GetProperty("code").GetString());
    }
}
