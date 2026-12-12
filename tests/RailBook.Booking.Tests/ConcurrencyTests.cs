using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using RailBook.BuildingBlocks.Time;

namespace RailBook.Booking.Tests;

/// <summary>
/// The guarantee the whole design hangs on: under heavy contention every
/// berth is sold at most once per segment, and none is left unsold.
/// </summary>
public sealed class ConcurrencyTests(GeneralOnlyBookingApiFactory factory) : IClassFixture<GeneralOnlyBookingApiFactory>
{
    private const int Berths = 72; // one SL coach, all General quota

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>0 -> "A", 25 -> "Z", 26 -> "BA"...: names may only contain letters.</summary>
    private static string Letters(int n) => n < 26 ? ((char)('A' + n)).ToString() : Letters(n / 26) + (char)('A' + n % 26);

    private async Task<HttpStatusCode[]> BookInParallel(DateOnly date, IEnumerable<(string From, string To)> legs)
    {
        // A handful of users, each firing many requests, like a Tatkal morning.
        var clients = Enumerable.Range(0, 20).Select(_ => factory.ClientFor()).ToArray();
        try
        {
            var tasks = legs.Select(async (leg, i) =>
            {
                await Task.Yield();
                using var message = new HttpRequestMessage(HttpMethod.Post, "/api/bookings")
                {
                    Content = JsonContent.Create(new
                    {
                        train = "10001",
                        date = BookingApiFactory.Iso(date),
                        from = leg.From,
                        to = leg.To,
                        @class = "SL",
                        quota = "GN",
                        onlyIfConfirmed = true,
                        passengers = new[] { new { name = $"Passenger {Letters(i)}", age = 30, gender = "M" } },
                    }),
                };
                message.Headers.Add("Idempotency-Key", $"load-{Guid.NewGuid()}");
                using var response = await clients[i % clients.Length].SendAsync(message, Ct);
                return response.StatusCode;
            }).ToList();
            return await Task.WhenAll(tasks);
        }
        finally
        {
            foreach (var client in clients)
            {
                client.Dispose();
            }
        }
    }

    [Fact]
    public async Task Five_hundred_parallel_bookings_for_72_berths_sell_exactly_72()
    {
        var date = IndianTime.Today(factory.Clock).AddDays(30);

        var results = await BookInParallel(date, Enumerable.Repeat(("AAA", "EEE"), 500));

        Assert.Equal(Berths, results.Count(r => r == HttpStatusCode.Created));
        Assert.Equal(500 - Berths, results.Count(r => r == HttpStatusCode.Conflict));

        await using var db = factory.NewDb();
        var seats = await db.Bookings
            .Where(b => b.RunDate == date)
            .SelectMany(b => b.Passengers)
            .Select(p => p.Coach + "-" + p.SeatNo)
            .ToListAsync(Ct);
        Assert.Equal(Berths, seats.Count);
        Assert.Equal(Berths, seats.Distinct().Count());
        Assert.Equal(0, await db.Seats.CountAsync(s => db.Journeys.Any(j => j.Id == s.JourneyId && j.RunDate == date) && s.Class == "SL" && s.BookedMask != 0b1111, Ct));
    }

    [Fact]
    public async Task Parallel_bookings_on_disjoint_legs_share_berths()
    {
        var date = IndianTime.Today(factory.Clock).AddDays(31);
        var legs = Enumerable.Range(0, 300).Select(i => i % 2 == 0 ? ("AAA", "CCC") : ("CCC", "EEE"));

        var results = await BookInParallel(date, legs);

        // Each half fills the coach on its own leg: 2 x 72 tickets on 72 berths.
        Assert.Equal(2 * Berths, results.Count(r => r == HttpStatusCode.Created));
        Assert.DoesNotContain(results, r => (int)r >= 500);
    }

    [Fact]
    public async Task Parallel_bookings_on_overlapping_legs_never_double_sell()
    {
        var date = IndianTime.Today(factory.Clock).AddDays(32);
        var legs = Enumerable.Range(0, 300).Select(i => i % 2 == 0 ? ("AAA", "CCC") : ("BBB", "DDD"));

        var results = await BookInParallel(date, legs);

        // Both legs need segment BBB-CCC, so only 72 can ever succeed.
        Assert.Equal(Berths, results.Count(r => r == HttpStatusCode.Created));
    }
}
