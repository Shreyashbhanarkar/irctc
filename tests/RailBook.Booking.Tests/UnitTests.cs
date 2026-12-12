using System.Net;
using System.Text;
using RailBook.Booking.Bookings;
using RailBook.Booking.Catalog;
using RailBook.Booking.Endpoints;
using RailBook.Booking.Inventory;
using RailBook.BuildingBlocks.Errors;

namespace RailBook.Booking.Tests;

public sealed class SeatPlanTests
{
    private static readonly InventoryOptions Options = new()
    {
        Coaches = new(StringComparer.OrdinalIgnoreCase) { ["SL"] = 2, ["1A"] = 1, ["CC"] = 1 },
        Quotas = new(StringComparer.OrdinalIgnoreCase) { ["TQ"] = 0.25, ["SS"] = 0.1, ["LD"] = 0.05 },
    };

    [Fact]
    public void Coaches_are_numbered_per_class_with_standard_berth_pattern()
    {
        var seats = SeatPlan.Build(["SL"], Options);

        Assert.Equal(144, seats.Count);
        Assert.Equal(["S1", "S2"], seats.Select(s => s.Coach).Distinct());
        Assert.Equal(["LB", "MB", "UB", "LB", "MB", "UB", "SL", "SU"], seats.Take(8).Select(s => s.Berth));
    }

    [Fact]
    public void Quotas_are_carved_out_as_configured()
    {
        var seats = SeatPlan.Build(["SL"], Options);
        var byQuota = seats.GroupBy(s => s.Quota).ToDictionary(g => g.Key, g => g.ToList());

        Assert.Equal(36, byQuota["TQ"].Count);
        Assert.All(byQuota["TQ"], s => Assert.Equal("S2", s.Coach)); // Tatkal comes off the back
        Assert.Equal(14, byQuota["SS"].Count);
        Assert.All(byQuota["SS"], s => Assert.Equal("LB", s.Berth));
        Assert.Equal(7, byQuota["LD"].Count);
        Assert.Equal(144 - 36 - 14 - 7, byQuota["GN"].Count);
    }

    [Fact]
    public void First_class_is_general_quota_only()
    {
        Assert.All(SeatPlan.Build(["1A"], Options), s => Assert.Equal("GN", s.Quota));
    }

    [Fact]
    public void Senior_quota_in_chair_cars_uses_any_seat()
    {
        var seats = SeatPlan.Build(["CC"], Options);

        Assert.Equal(8, seats.Count(s => s.Quota == "SS"));
    }

    [Theory]
    [InlineData(0, 1, 0b0001)]
    [InlineData(1, 3, 0b0110)]
    [InlineData(0, 4, 0b1111)]
    public void Segment_masks_cover_exactly_the_travelled_segments(int from, int to, long expected)
    {
        Assert.Equal(expected, SegmentMask.For(from, to));
    }

    [Fact]
    public void Segment_mask_rejects_empty_or_backwards_ranges()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => SegmentMask.For(2, 2));
        Assert.Throws<ArgumentOutOfRangeException>(() => SegmentMask.For(3, 1));
    }
}

public sealed class BookingRuleTests
{
    [Theory]
    [InlineData("SL", 500, 150)]
    [InlineData("SL", 200, 100)]
    [InlineData("SL", 2000, 200)]
    [InlineData("3A", 1200, 360)]
    [InlineData("1A", 4000, 0)]
    public void Tatkal_charge_is_a_share_of_fare_within_class_limits(string travelClass, decimal fare, decimal expected)
    {
        Assert.Equal(expected, BookingRules.TatkalCharge(travelClass, fare));
    }

    [Fact]
    public void Tatkal_opens_the_day_before_origin_departure_at_class_specific_time()
    {
        var quote = Quote(new DateOnly(2027, 1, 20), isAc: true);

        Assert.Equal(new DateTimeOffset(2027, 1, 19, 10, 0, 0, TimeSpan.FromHours(5.5)), BookingRules.TatkalOpensAt(quote));
        Assert.Equal(new DateTimeOffset(2027, 1, 19, 11, 0, 0, TimeSpan.FromHours(5.5)), BookingRules.TatkalOpensAt(quote with { IsAc = false }));
    }

    [Fact]
    public void Preferences_pick_first_within_the_claimed_block()
    {
        PassengerRequest P(string? pref) => new() { Name = "Test Person", Age = 30, Gender = "M", BerthPreference = pref };
        AllocatedSeat[] seats = [new("S1", 1, "LB"), new("S1", 2, "MB"), new("S1", 3, "UB")];

        var assigned = BookingService.AssignSeats([P(null), P("UB"), P("LB")], seats).Select(x => x.Seat.Berth).ToList();

        Assert.Equal(["MB", "UB", "LB"], assigned);
    }

    [Fact]
    public void Pnrs_are_ten_digits_without_a_leading_zero()
    {
        Assert.All(Enumerable.Range(0, 1000).Select(_ => Pnr.Next()), p => Assert.Matches("^[1-9][0-9]{9}$", p));
    }

    private static JourneyQuote Quote(DateOnly runDate, bool isAc) => new(
        "10001", "Test", "Superfast", runDate, ["SL"], 4, new("AAA", "A", "A"), new("EEE", "E", "E"),
        0, 4, runDate.ToDateTime(new TimeOnly(6, 0)), runDate.ToDateTime(new TimeOnly(10, 0)), 400, "SL", "Sleeper", isAc, 500);
}

public sealed class CatalogClientTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private sealed class StubHandler(HttpStatusCode status, string body) : HttpMessageHandler
    {
        public Uri? LastUri { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            LastUri = request.RequestUri;
            return Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/problem+json") });
        }
    }

    [Fact]
    public async Task Catalog_validation_problems_become_app_exceptions_with_the_same_code()
    {
        using var handler = new StubHandler(HttpStatusCode.BadRequest, """{"code":"not_running","detail":"Train 12952 does not run on Tue."}""");
        using var http = new HttpClient(handler) { BaseAddress = new Uri("http://catalog") };

        var error = await Assert.ThrowsAsync<AppException>(() =>
            new CatalogClient(http).QuoteAsync("12952", "NDLS", "MMCT", new DateOnly(2027, 1, 19), "3A", Ct));

        Assert.Equal(400, error.StatusCode);
        Assert.Equal("not_running", error.Code);
        Assert.Equal("/internal/journeys/quote?train=12952&from=NDLS&to=MMCT&date=2027-01-19&class=3A", handler.LastUri!.PathAndQuery);
    }

    [Fact]
    public async Task Catalog_outages_are_not_reported_as_client_errors()
    {
        using var handler = new StubHandler(HttpStatusCode.ServiceUnavailable, "");
        using var http = new HttpClient(handler) { BaseAddress = new Uri("http://catalog") };

        await Assert.ThrowsAsync<HttpRequestException>(() =>
            new CatalogClient(http).QuoteAsync("12952", "NDLS", "MMCT", new DateOnly(2027, 1, 19), "3A", Ct));
    }
}
