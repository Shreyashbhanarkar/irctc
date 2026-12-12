using RailBook.Catalog.Data;
using RailBook.Catalog.Search;

namespace RailBook.Catalog.Tests;

public sealed class FareTests
{
    [Fact]
    public void Short_trips_are_charged_the_minimum_distance()
    {
        Assert.Equal(Fares.Calculate("SL", "Express", 50), Fares.Calculate("SL", "Express", 200));
    }

    [Fact]
    public void Higher_classes_cost_more_for_the_same_trip()
    {
        var order = new[] { "SL", "3A", "2A", "1A" }.Select(c => Fares.Calculate(c, "Superfast", 1000)).ToList();

        Assert.Equal(order.Order().ToList(), order);
        Assert.Equal(order.Count, order.Distinct().Count());
    }

    [Fact]
    public void Premium_trains_cost_more_than_regular_superfast()
    {
        Assert.True(Fares.Calculate("3A", "Rajdhani", 1384) > Fares.Calculate("3A", "Superfast", 1384));
    }

    [Fact]
    public void Fares_are_rounded_up_to_five_rupees()
    {
        Assert.Equal(0, Fares.Calculate("2S", "Express", 137) % 5);
    }

    [Theory]
    [InlineData("Daily", 0b111_1111)]
    [InlineData("Sun", 0b000_0001)]
    [InlineData("Mon,Sat", 0b100_0010)]
    public void Run_days_parse_to_weekday_bitmask(string days, short expected)
    {
        Assert.Equal(expected, TimetableSeeder.ParseDays(days));
    }
}
