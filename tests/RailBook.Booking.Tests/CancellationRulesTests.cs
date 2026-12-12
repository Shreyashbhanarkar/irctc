using RailBook.Booking.Bookings;
using RailBook.Booking.Data;
using RailBook.Booking.Inventory;
using RailBook.BuildingBlocks.Errors;

namespace RailBook.Booking.Tests;

public sealed class CancellationRulesTests
{
    private static readonly DateTime Departure = new(2027, 3, 10, 18, 0, 0);
    private static readonly DateTimeOffset DepartureInstant = new(Departure, TimeSpan.FromHours(5.5));
    private static readonly TimeSpan Chart = TimeSpan.FromHours(4);

    private static Reservation Booking(string travelClass = "SL", string quota = "GN", decimal fare = 500, decimal tatkal = 0) => new()
    {
        Pnr = "1234567890",
        IdempotencyKey = "k",
        RequestHash = "h",
        TrainNumber = "12345",
        TrainName = "Test",
        FromCode = "AAA",
        FromName = "A",
        ToCode = "BBB",
        ToName = "B",
        TravelClass = travelClass,
        Quota = quota,
        Status = BookingStatus.Confirmed,
        Departure = Departure,
        BaseFare = fare,
        TatkalCharge = tatkal,
    };

    private static Passenger P(string status, short index = 1) => new() { Index = index, Name = "A", Gender = "F", Status = status, BookedStatus = status };

    private static decimal Charge(Reservation booking, string status, TimeSpan before) =>
        CancellationRules.Quote(booking, [P(status)], DepartureInstant - before, Chart).Charge;

    [Theory]
    [InlineData(72, 120)]   // 48 h or more: flat Sleeper charge
    [InlineData(24, 125)]   // 48 h to 12 h: 25% of 500
    [InlineData(6, 250)]    // 12 h to 4 h: 50% of 500
    public void Confirmed_sleeper_charges_rise_as_departure_nears(int hoursBefore, decimal charge) =>
        Assert.Equal(charge, Charge(Booking(), PassengerStatus.Confirmed, TimeSpan.FromHours(hoursBefore)));

    [Fact]
    public void The_flat_charge_is_a_floor_for_percentage_charges() =>
        // 25% of 300 is 75, below the 180 flat AC 3 tier charge.
        Assert.Equal(180m, Charge(Booking("3A", fare: 300), PassengerStatus.Confirmed, TimeSpan.FromHours(24)));

    [Fact]
    public void Confirmed_tatkal_is_never_refunded()
    {
        var quote = CancellationRules.Quote(Booking(quota: Quotas.Tatkal, tatkal: 150), [P(PassengerStatus.Confirmed)], DepartureInstant - TimeSpan.FromDays(1), Chart);
        Assert.Equal(0m, quote.Refund);
        Assert.Equal(650m, quote.Charge);
    }

    [Theory]
    [InlineData("RAC")]
    [InlineData("WL")]
    public void Waiting_passengers_pay_only_clerkage_until_half_an_hour_before(string status)
    {
        Assert.Equal(CancellationRules.Clerkage, Charge(Booking(), status, TimeSpan.FromHours(2)));
        var tooLate = Assert.Throws<AppException>(() => Charge(Booking(), status, TimeSpan.FromMinutes(20)));
        Assert.Equal("too_late", tooLate.Code);
    }

    [Fact]
    public void Confirmed_berths_cannot_be_cancelled_after_the_chart()
    {
        var ex = Assert.Throws<AppException>(() => Charge(Booking(), PassengerStatus.Confirmed, TimeSpan.FromHours(3)));
        Assert.Equal("chart_prepared", ex.Code);
    }

    [Fact]
    public void Charges_add_up_per_passenger_and_chart_refunds_are_full()
    {
        var booking = Booking();
        var quote = CancellationRules.Quote(booking, [P(PassengerStatus.Confirmed, 1), P(PassengerStatus.Waitlisted, 2)], DepartureInstant - TimeSpan.FromDays(5), Chart);
        Assert.Equal(1000m, quote.Fare);
        Assert.Equal(180m, quote.Charge);
        Assert.Equal(820m, quote.Refund);

        Assert.Equal(1000m, CancellationRules.ChartRefund(booking, [P(PassengerStatus.Waitlisted, 1), P(PassengerStatus.Waitlisted, 2)]).Refund);
    }

    [Fact]
    public void Rac_berths_are_side_lowers_split_in_two_and_kept_out_of_every_quota()
    {
        var options = new InventoryOptions
        {
            Coaches = { ["SL"] = 2, ["CC"] = 1 },
            Quotas = { ["TQ"] = 0.25 },
            RacBerths = { ["SL"] = 3, ["CC"] = 3 },
        };

        var seats = SeatPlan.Build(["SL", "CC"], options);
        var rac = seats.Where(s => s.Quota == Quotas.Rac).ToList();

        Assert.Equal(2 * 3 * 2, rac.Count); // 2 coaches x 3 berths x 2 halves
        Assert.All(rac, s => Assert.Equal("SL", s.Berth));
        Assert.Equal(rac.Count / 2, rac.Count(s => s.Share == 1));
        Assert.Equal(144 - 6, seats.Count(s => s.Class == "SL" && s.Quota != Quotas.Rac));
        Assert.DoesNotContain(seats, s => s.Class == "CC" && s.Quota == Quotas.Rac); // chair cars have no side berths
    }
}
