using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using MassTransit;
using Microsoft.Extensions.DependencyInjection;
using RailBook.BuildingBlocks.Time;
using RailBook.Messaging.Contracts;

namespace RailBook.Booking.Tests;

/// <summary>RAC, waiting list, cancellation and promotion on one small, all-General SL coach.</summary>
public sealed class WaitlistTests(WaitlistApiFactory factory) : IClassFixture<WaitlistApiFactory>
{
    private static int _nextDay = 10;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private DateOnly FreshDate() => IndianTime.Today(factory.Clock).AddDays(Interlocked.Increment(ref _nextDay));

    private static object Passenger(string name) => new { name, age = 30, gender = "F" };

    private static string Name(int n) => $"Rider {(char)('A' + n / 26)}{(char)('A' + n % 26)}";

    private static async Task<JsonElement> Json(HttpResponseMessage response) =>
        await response.Content.ReadFromJsonAsync<JsonElement>(Ct);

    private static async Task<HttpResponseMessage> Book(HttpClient client, DateOnly date, int passengers, bool onlyIfConfirmed = false)
    {
        var request = new
        {
            train = "10001",
            date = BookingApiFactory.Iso(date),
            from = "AAA",
            to = "EEE",
            @class = "SL",
            quota = "GN",
            onlyIfConfirmed,
            passengers = Enumerable.Range(0, passengers).Select(i => Passenger(Name(i))).ToArray(),
        };
        using var message = new HttpRequestMessage(HttpMethod.Post, "/api/bookings") { Content = JsonContent.Create(request) };
        message.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        return await client.SendAsync(message, Ct);
    }

    private static async Task<string> BookPnr(HttpClient client, DateOnly date, int passengers)
    {
        using var response = await Book(client, date, passengers);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await Json(response)).GetProperty("pnr").GetString()!;
    }

    /// <summary>Sells every whole berth, six passengers at a time.</summary>
    private static async Task FillBerths(HttpClient client, DateOnly date, int leave = 0)
    {
        for (var sold = 0; sold < WaitlistApiFactory.Berths - leave; sold += 6)
        {
            await BookPnr(client, date, Math.Min(6, WaitlistApiFactory.Berths - leave - sold));
        }
    }

    private async Task<JsonElement> Quota(DateOnly date)
    {
        using var client = factory.CreateClient();
        var body = await client.GetFromJsonAsync<JsonElement>(
            $"/api/availability?train=10001&date={BookingApiFactory.Iso(date)}&from=AAA&to=EEE&class=SL", Ct);
        return body.GetProperty("quotas").EnumerateArray().Single(q => q.GetProperty("code").GetString() == "GN");
    }

    private static async Task<JsonElement> Get(HttpClient client, string pnr) =>
        await client.GetFromJsonAsync<JsonElement>($"/api/bookings/{pnr}", Ct);

    private static string[] Statuses(JsonElement booking) =>
        booking.GetProperty("passengers").EnumerateArray()
            .Select(p => p.GetProperty("position").ValueKind == JsonValueKind.Number
                ? $"{p.GetProperty("status").GetString()} {p.GetProperty("position").GetInt32()}"
                : p.GetProperty("status").GetString()!)
            .ToArray();

    /// <summary>Pays for a booking (as the payment service would) and waits until it is confirmed.</summary>
    private async Task Pay(HttpClient client, string pnr)
    {
        await factory.EventsAsync();
        using var internalClient = factory.CreateClient();
        var summary = await internalClient.GetFromJsonAsync<JsonElement>($"/internal/bookings/{pnr}", Ct);
        await factory.Harness.Bus.Publish(new PaymentSucceeded(
            Guid.CreateVersion7(), summary.GetProperty("id").GetGuid(), pnr, summary.GetProperty("totalFare").GetDecimal(),
            $"pay_{Guid.NewGuid():N}", factory.Clock.GetUtcNow()), Ct);
        await WaitUntil(async () => (await Get(client, pnr)).GetProperty("status").GetString() == "CONFIRMED");
    }

    private static async Task WaitUntil(Func<Task<bool>> condition)
    {
        for (var i = 0; i < 100; i++)
        {
            if (await condition())
            {
                return;
            }
            await Task.Delay(100, Ct);
        }
        Assert.Fail("Condition was not met in time.");
    }

    private static Task<HttpResponseMessage> Cancel(HttpClient client, string pnr, params int[] passengers) =>
        client.PostAsJsonAsync($"/api/bookings/{pnr}/cancel", new { passengers }, Ct);

    [Fact]
    public async Task A_full_class_offers_rac_then_waitlist_then_regret()
    {
        var date = FreshDate();
        using var client = factory.ClientFor();

        Assert.Equal("AVAILABLE", (await Quota(date)).GetProperty("status").GetString());
        await FillBerths(client, date);

        var full = await Quota(date);
        Assert.Equal("RAC", full.GetProperty("status").GetString());
        Assert.Equal(WaitlistApiFactory.RacPlaces, full.GetProperty("rac").GetInt32());

        var racBooking = await Json(await Book(client, date, WaitlistApiFactory.RacPlaces));
        Assert.Equal(["RAC 1", "RAC 2", "RAC 3", "RAC 4"], Statuses(racBooking));
        Assert.All(racBooking.GetProperty("passengers").EnumerateArray(), p => Assert.Equal("SL", p.GetProperty("berth").GetString()));
        Assert.Equal("WL", (await Quota(date)).GetProperty("status").GetString());

        var wl = await Json(await Book(client, date, 2));
        Assert.Equal(["WL 1", "WL 2"], Statuses(wl));
        Assert.Equal("WL 1", $"{wl.GetProperty("passengers")[0].GetProperty("bookedStatus").GetString()} {wl.GetProperty("passengers")[0].GetProperty("bookedPosition").GetInt32()}");

        using var tooMany = await Book(client, date, 2);
        Assert.Equal(HttpStatusCode.Conflict, tooMany.StatusCode);
        Assert.Equal("waitlist_full", (await Json(tooMany)).GetProperty("code").GetString());

        Assert.Equal(["WL 3"], Statuses(await Json(await Book(client, date, 1))));
        var regret = await Quota(date);
        Assert.Equal("REGRET", regret.GetProperty("status").GetString());
        Assert.Equal(WaitlistApiFactory.WaitlistLimit, regret.GetProperty("waitlist").GetInt32());

        using var onlyConfirmed = await Book(client, date, 1, onlyIfConfirmed: true);
        Assert.Equal("not_available", (await Json(onlyConfirmed)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task A_group_takes_the_last_berths_then_rac_in_passenger_order()
    {
        var date = FreshDate();
        using var client = factory.ClientFor();
        await FillBerths(client, date, leave: 1);

        var group = await Json(await Book(client, date, 3));

        Assert.Equal(["HELD", "RAC 1", "RAC 2"], Statuses(group));
        // The two RAC passengers share one side-lower berth.
        var rac = group.GetProperty("passengers").EnumerateArray().Skip(1).ToList();
        Assert.Equal(rac[0].GetProperty("coach").GetString(), rac[1].GetProperty("coach").GetString());
        Assert.Equal(rac[0].GetProperty("seat").GetInt32(), rac[1].GetProperty("seat").GetInt32());
    }

    [Fact]
    public async Task Cancelling_a_berth_moves_the_queue_up_and_refunds_by_the_rules()
    {
        var events = await factory.EventsAsync();
        var date = FreshDate();
        using var client = factory.ClientFor();
        await FillBerths(client, date, leave: 1);
        var confirmed = await BookPnr(client, date, 1);
        var rac = await BookPnr(client, date, WaitlistApiFactory.RacPlaces);
        var wl1 = await BookPnr(client, date, 1);
        var wl2 = await BookPnr(client, date, 1);
        foreach (var pnr in new[] { confirmed, rac, wl1, wl2 })
        {
            await Pay(client, pnr);
        }

        // More than 48 hours ahead: the flat Sleeper charge.
        var quote = await client.GetFromJsonAsync<JsonElement>($"/api/bookings/{confirmed}/cancellation", Ct);
        Assert.Equal(120m, quote.GetProperty("charge").GetDecimal());
        Assert.Equal(380m, quote.GetProperty("refund").GetDecimal());

        using var cancelled = await Cancel(client, confirmed);
        Assert.Equal(HttpStatusCode.OK, cancelled.StatusCode);
        var ticket = await Json(cancelled);
        Assert.Equal("CANCELLED", ticket.GetProperty("status").GetString());
        Assert.Equal(["CAN"], Statuses(ticket));
        Assert.Equal(380m, ticket.GetProperty("refundedAmount").GetDecimal());

        // RAC 1 got the berth, WL 1 took RAC 1's half-berth, WL 2 is now WL 1.
        Assert.Equal(["CNF", "RAC 1", "RAC 2", "RAC 3"], Statuses(await Get(client, rac)));
        Assert.Equal(["RAC 4"], Statuses(await Get(client, wl1)));
        Assert.Equal(["WL 1"], Statuses(await Get(client, wl2)));
        var promoted = (await Get(client, rac)).GetProperty("passengers")[0];
        Assert.Equal("WL", (await Get(client, wl1)).GetProperty("passengers")[0].GetProperty("bookedStatus").GetString());
        Assert.NotEqual("SL", promoted.GetProperty("berth").GetString());

        await WaitUntil(() => Task.FromResult(events.Cancelled.Any(c => c.Pnr == confirmed)));
        var cancellation = events.Cancelled.Single(c => c.Pnr == confirmed);
        Assert.Equal(380m, cancellation.Refund);
        Assert.True(cancellation.FullyCancelled);
        Assert.NotNull(cancellation.PaymentId);
        await WaitUntil(() => Task.FromResult(events.StatusChanged.Any(c => c.Pnr == rac) && events.StatusChanged.Any(c => c.Pnr == wl1)));
        Assert.Contains(events.StatusChanged.Single(c => c.Pnr == wl1).Passengers, p => p is { Status: "RAC", Position: 4 });
    }

    [Fact]
    public async Task Passengers_can_be_cancelled_one_at_a_time()
    {
        var date = FreshDate();
        using var client = factory.ClientFor();
        var pnr = await BookPnr(client, date, 3);
        await Pay(client, pnr);

        using var first = await Cancel(client, pnr, 2);
        var afterFirst = await Json(first);
        Assert.Equal("CONFIRMED", afterFirst.GetProperty("status").GetString());
        Assert.Equal(["CNF", "CAN", "CNF"], Statuses(afterFirst));
        Assert.Single(afterFirst.GetProperty("cancellations").EnumerateArray());

        using var again = await Cancel(client, pnr, 2);
        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
        Assert.Equal("already_cancelled", (await Json(again)).GetProperty("code").GetString());

        using var unknown = await Cancel(client, pnr, 9);
        Assert.Equal(HttpStatusCode.BadRequest, unknown.StatusCode);

        using var rest = await Cancel(client, pnr);
        var afterRest = await Json(rest);
        Assert.Equal("CANCELLED", afterRest.GetProperty("status").GetString());
        Assert.Equal(3 * 380m, afterRest.GetProperty("refundedAmount").GetDecimal());
        Assert.Equal(2, afterRest.GetProperty("cancellations").GetArrayLength());
    }

    [Fact]
    public async Task Only_paid_tickets_are_cancelled_and_only_by_their_owner()
    {
        var date = FreshDate();
        using var client = factory.ClientFor();
        var pnr = await BookPnr(client, date, 1);

        using var unpaid = await Cancel(client, pnr);
        Assert.Equal(HttpStatusCode.Conflict, unpaid.StatusCode);
        Assert.Equal("not_cancellable", (await Json(unpaid)).GetProperty("code").GetString());

        await Pay(client, pnr);
        using var stranger = factory.ClientFor();
        using var notYours = await Cancel(stranger, pnr);
        Assert.Equal(HttpStatusCode.NotFound, notYours.StatusCode);
    }

    [Fact]
    public async Task An_expired_hold_hands_its_berth_to_the_waiting_list()
    {
        var date = FreshDate();
        using var client = factory.ClientFor();
        await FillBerths(client, date, leave: 1);
        var unpaid = await BookPnr(client, date, 1);
        factory.Clock.Advance(TimeSpan.FromMinutes(6));
        var queued = await BookPnr(client, date, 1);
        Assert.Equal(["RAC 1"], Statuses(await Get(client, queued)));

        factory.Clock.Advance(TimeSpan.FromMinutes(5)); // the first hold is now 11 minutes old, the second 5
        await factory.Services.GetRequiredService<Bookings.HoldSweeper>().SweepAsync(Ct);

        Assert.Equal("EXPIRED", (await Get(client, unpaid)).GetProperty("status").GetString());
        Assert.Equal(["HELD"], Statuses(await Get(client, queued)));
    }

    [Fact]
    public async Task Passengers_still_waitlisted_at_chart_time_are_cancelled_with_a_full_refund()
    {
        var events = await factory.EventsAsync();
        var date = IndianTime.Today(factory.Clock).AddDays(3);
        using var client = factory.ClientFor();
        await FillBerths(client, date);
        var rac = await BookPnr(client, date, WaitlistApiFactory.RacPlaces);
        var waitlisted = await BookPnr(client, date, 2);
        await Pay(client, rac);
        await Pay(client, waitlisted);

        // Three hours before the 06:00 departure: the chart has been prepared.
        var departure = new DateTimeOffset(date.ToDateTime(new TimeOnly(6, 0)), TimeSpan.FromHours(5.5));
        factory.Clock.Advance(departure - TimeSpan.FromHours(3) - factory.Clock.GetUtcNow());
        var (charted, _) = await factory.Services.GetRequiredService<Bookings.QueueKeeper>().RunAsync(Ct);

        Assert.True(charted >= 1);
        var ticket = await Get(client, waitlisted);
        Assert.Equal("CANCELLED", ticket.GetProperty("status").GetString());
        Assert.Equal(["CAN", "CAN"], Statuses(ticket));
        Assert.Equal(1000m, ticket.GetProperty("refundedAmount").GetDecimal());
        // RAC passengers travel.
        Assert.Equal(["RAC 1", "RAC 2", "RAC 3", "RAC 4"], Statuses(await Get(client, rac)));

        await WaitUntil(() => Task.FromResult(events.Cancelled.Any(c => c.Pnr == waitlisted)));
        Assert.Equal(0m, events.Cancelled.Single(c => c.Pnr == waitlisted).Charge);
    }
}
