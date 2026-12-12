using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using RailBook.BuildingBlocks.Time;

namespace RailBook.Booking.Tests;

public sealed class BookingApiTests(BookingApiFactory factory) : IClassFixture<BookingApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static int _nextDay = 10;

    /// <summary>A date no other test uses, so every test gets its own empty train run.</summary>
    private DateOnly FreshDate() => IndianTime.Today(factory.Clock).AddDays(Interlocked.Increment(ref _nextDay));

    private static object Passenger(string name = "Asha Verma", int age = 34, string gender = "F", string? pref = null) =>
        new { name, age, gender, berthPreference = pref };

    private static object Request(DateOnly date, string from = "AAA", string to = "EEE", string cls = "SL", string quota = "GN", string train = "10001", params object[] passengers) =>
        new { train, date = BookingApiFactory.Iso(date), from, to, @class = cls, quota, passengers = passengers.Length == 0 ? [Passenger()] : passengers };

    private static async Task<HttpResponseMessage> Book(HttpClient client, object request, string? key = null)
    {
        using var message = new HttpRequestMessage(HttpMethod.Post, "/api/bookings") { Content = JsonContent.Create(request) };
        message.Headers.Add("Idempotency-Key", key ?? Guid.NewGuid().ToString());
        return await client.SendAsync(message, Ct);
    }

    private static async Task<JsonElement> Json(HttpResponseMessage response) =>
        await response.Content.ReadFromJsonAsync<JsonElement>(Ct);

    private static async Task<string?> Code(HttpResponseMessage response) =>
        (await Json(response)).TryGetProperty("code", out var c) ? c.GetString() : null;

    private async Task<int> Available(DateOnly date, string from = "AAA", string to = "EEE", string cls = "SL", string quota = "GN")
    {
        using var client = factory.CreateClient();
        var body = await client.GetFromJsonAsync<JsonElement>(
            $"/api/availability?train=10001&date={BookingApiFactory.Iso(date)}&from={from}&to={to}&class={cls}", Ct);
        return body.GetProperty("quotas").EnumerateArray().Single(q => q.GetProperty("code").GetString() == quota).GetProperty("available").GetInt32();
    }

    [Fact]
    public async Task Untouched_journey_reports_full_seat_plan_per_quota()
    {
        using var client = factory.CreateClient();

        var body = await client.GetFromJsonAsync<JsonElement>(
            $"/api/availability?train=10001&date={BookingApiFactory.Iso(FreshDate())}&from=AAA&to=EEE&class=SL", Ct);
        var quotas = body.GetProperty("quotas").EnumerateArray().ToDictionary(q => q.GetProperty("code").GetString()!);

        Assert.Equal(72, quotas.Values.Sum(q => q.GetProperty("available").GetInt32()));
        Assert.Equal(18, quotas["TQ"].GetProperty("available").GetInt32());
        Assert.False(quotas["TQ"].GetProperty("open").GetBoolean());
        Assert.True(quotas["TQ"].GetProperty("fare").GetDecimal() > quotas["GN"].GetProperty("fare").GetDecimal());
    }

    [Fact]
    public async Task Booking_holds_distinct_berths_and_reduces_availability()
    {
        var date = FreshDate();
        var before = await Available(date);
        using var client = factory.ClientFor();

        var response = await Book(client, Request(date, passengers: [Passenger("Asha Verma"), Passenger("Ravi Verma", 36, "M")]));
        var booking = await Json(response);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Matches("^[1-9][0-9]{9}$", booking.GetProperty("pnr").GetString());
        Assert.Equal("PENDING_PAYMENT", booking.GetProperty("status").GetString());
        Assert.Equal(1000m, booking.GetProperty("fare").GetProperty("total").GetDecimal());
        var seats = booking.GetProperty("passengers").EnumerateArray()
            .Select(p => $"{p.GetProperty("coach").GetString()}-{p.GetProperty("seat").GetInt32()}").ToList();
        Assert.Equal(2, seats.Distinct().Count());
        Assert.All(seats, s => Assert.StartsWith("S1-", s, StringComparison.Ordinal));
        var expires = booking.GetProperty("holdExpiresAt").GetDateTimeOffset();
        Assert.InRange(expires - factory.Clock.GetUtcNow(), TimeSpan.FromMinutes(9), TimeSpan.FromMinutes(10.1));
        Assert.Equal(before - 2, await Available(date));
    }

    [Fact]
    public async Task Retrying_with_the_same_idempotency_key_returns_the_original_booking()
    {
        var date = FreshDate();
        using var client = factory.ClientFor();
        var request = Request(date);
        var before = await Available(date);

        var first = await Book(client, request, "retry-key-0001");
        var second = await Book(client, request, "retry-key-0001");

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        Assert.Equal("true", second.Headers.GetValues("Idempotent-Replayed").Single());
        Assert.Equal((await Json(first)).GetProperty("pnr").GetString(), (await Json(second)).GetProperty("pnr").GetString());
        Assert.Equal(before - 1, await Available(date));
    }

    [Fact]
    public async Task Reusing_an_idempotency_key_for_a_different_request_is_rejected()
    {
        using var client = factory.ClientFor();

        await Book(client, Request(FreshDate()), "reused-key-001");
        var response = await Book(client, Request(FreshDate()), "reused-key-001");

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.Equal("idempotency_key_reused", await Code(response));
    }

    [Fact]
    public async Task Booking_requires_an_idempotency_key()
    {
        using var client = factory.ClientFor();

        var response = await client.PostAsJsonAsync("/api/bookings", Request(FreshDate()), Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("idempotency_key_required", await Code(response));
    }

    [Fact]
    public async Task Anonymous_users_cannot_book_but_can_check_availability()
    {
        using var client = factory.CreateClient();

        var response = await Book(client, Request(FreshDate()));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.True(await Available(FreshDate()) > 0);
    }

    [Fact]
    public async Task Berths_sold_on_one_leg_are_resold_on_legs_that_do_not_overlap()
    {
        var date = FreshDate();
        using var client = factory.ClientFor();
        var general = await Available(date, "AAA", "CCC");

        // Sell every General berth from AAA to CCC, six at a time.
        for (var sold = 0; sold < general; sold += 6)
        {
            var group = Enumerable.Range(0, Math.Min(6, general - sold)).Select(i => Passenger($"Traveller {(char)('A' + i)}")).ToArray();
            Assert.Equal(HttpStatusCode.Created, (await Book(client, Request(date, "AAA", "CCC", passengers: group))).StatusCode);
        }

        Assert.Equal(0, await Available(date, "AAA", "CCC"));
        Assert.Equal(0, await Available(date, "BBB", "DDD"));
        Assert.Equal(general, await Available(date, "CCC", "EEE"));

        var overlapping = await Book(client, Request(date, "BBB", "DDD"));
        Assert.Equal(HttpStatusCode.Conflict, overlapping.StatusCode);
        Assert.Equal("not_available", await Code(overlapping));
        Assert.Equal(HttpStatusCode.Created, (await Book(client, Request(date, "CCC", "EEE"))).StatusCode);
    }

    [Fact]
    public async Task Confirming_a_hold_confirms_it_once()
    {
        using var client = factory.ClientFor();
        var pnr = (await Json(await Book(client, Request(FreshDate())))).GetProperty("pnr").GetString();

        var confirmed = await client.PostAsync(new Uri($"/api/bookings/{pnr}/confirm", UriKind.Relative), null, Ct);
        var again = await client.PostAsync(new Uri($"/api/bookings/{pnr}/confirm", UriKind.Relative), null, Ct);

        var ticket = await Json(confirmed);
        Assert.Equal("CONFIRMED", ticket.GetProperty("status").GetString());
        Assert.Equal("CNF", ticket.GetProperty("passengers")[0].GetProperty("status").GetString());
        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
        Assert.Equal("already_confirmed", await Code(again));
    }

    [Fact]
    public async Task Expired_holds_cannot_be_paid_and_their_berths_return_to_sale()
    {
        var date = FreshDate();
        using var client = factory.ClientFor();
        var before = await Available(date);
        var pnr = (await Json(await Book(client, Request(date, passengers: [Passenger(), Passenger("Ravi Verma", 36, "M")])))).GetProperty("pnr").GetString();
        Assert.Equal(before - 2, await Available(date));

        factory.Clock.Advance(TimeSpan.FromMinutes(11));
        var late = await client.PostAsync(new Uri($"/api/bookings/{pnr}/confirm", UriKind.Relative), null, Ct);
        await factory.Services.GetRequiredService<Bookings.HoldSweeper>().SweepAsync(Ct);

        Assert.Equal(HttpStatusCode.Conflict, late.StatusCode);
        Assert.Equal("hold_expired", await Code(late));
        var booking = await client.GetFromJsonAsync<JsonElement>($"/api/bookings/{pnr}", Ct);
        Assert.Equal("EXPIRED", booking.GetProperty("status").GetString());
        Assert.Equal(before, await Available(date));
    }

    [Fact]
    public async Task Releasing_a_hold_frees_its_berths_immediately()
    {
        var date = FreshDate();
        using var client = factory.ClientFor();
        var before = await Available(date);
        var pnr = (await Json(await Book(client, Request(date)))).GetProperty("pnr").GetString();

        var released = await client.PostAsync(new Uri($"/api/bookings/{pnr}/release", UriKind.Relative), null, Ct);

        Assert.Equal("RELEASED", (await Json(released)).GetProperty("status").GetString());
        Assert.Equal(before, await Available(date));
    }

    [Fact]
    public async Task Bookings_are_private_to_their_owner_and_public_pnr_status_hides_names()
    {
        using var owner = factory.ClientFor();
        using var stranger = factory.ClientFor();
        using var anonymous = factory.CreateClient();
        var pnr = (await Json(await Book(owner, Request(FreshDate())))).GetProperty("pnr").GetString();

        var peek = await stranger.GetAsync(new Uri($"/api/bookings/{pnr}", UriKind.Relative), Ct);
        var status = await anonymous.GetFromJsonAsync<JsonElement>($"/api/pnr/{pnr}", Ct);
        var mine = await owner.GetFromJsonAsync<JsonElement[]>("/api/bookings", Ct);

        Assert.Equal(HttpStatusCode.NotFound, peek.StatusCode);
        var passenger = status.GetProperty("passengers")[0];
        Assert.Equal(JsonValueKind.Null, passenger.GetProperty("name").ValueKind);
        Assert.Equal(JsonValueKind.Null, status.GetProperty("fare").ValueKind);
        Assert.Equal("HELD", passenger.GetProperty("status").GetString());
        Assert.Single(mine!);
    }

    [Fact]
    public async Task Tatkal_is_closed_until_the_day_before_departure()
    {
        using var client = factory.ClientFor();

        var response = await Book(client, Request(FreshDate(), quota: "TQ"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("tatkal_not_open", await Code(response));
    }

    [Fact]
    public async Task Tatkal_adds_the_tatkal_charge_and_allows_at_most_four_passengers()
    {
        using var client = factory.ClientFor();
        var today = DateOnly.FromDateTime(FakeCatalog.SameDayDeparture(factory.Clock));

        var booked = await Book(client, Request(today, train: "10002", quota: "TQ"));
        var tooMany = await Book(client, Request(today, train: "10002", quota: "TQ",
            passengers: [Passenger("A Kumar"), Passenger("B Kumar"), Passenger("C Kumar"), Passenger("D Kumar"), Passenger("E Kumar")]));

        Assert.Equal(HttpStatusCode.Created, booked.StatusCode);
        var fare = (await Json(booked)).GetProperty("fare");
        Assert.Equal(150m, fare.GetProperty("tatkalCharge").GetDecimal()); // 30% of 500, within 100..200
        Assert.Equal(650m, fare.GetProperty("total").GetDecimal());
        Assert.Equal("too_many_passengers", await Code(tooMany));
    }

    [Theory]
    [InlineData("SS", 59, "M", "senior_quota")]
    [InlineData("SS", 57, "F", "senior_quota")]
    [InlineData("LD", 30, "M", "ladies_quota")]
    public async Task Concession_quotas_check_who_is_travelling(string quota, int age, string gender, string code)
    {
        using var client = factory.ClientFor();

        var response = await Book(client, Request(FreshDate(), quota: quota, passengers: [Passenger("Kiran Rao", age, gender)]));

        Assert.Equal(code, await Code(response));
    }

    [Fact]
    public async Task Senior_citizens_get_lower_berths_from_their_quota()
    {
        using var client = factory.ClientFor();

        var response = await Book(client, Request(FreshDate(), quota: "SS", passengers: [Passenger("Kamala Iyer", 64, "F")]));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal("LB", (await Json(response)).GetProperty("passengers")[0].GetProperty("berth").GetString());
    }

    [Fact]
    public async Task A_single_passengers_berth_preference_is_honoured_when_free()
    {
        using var client = factory.ClientFor();

        var response = await Book(client, Request(FreshDate(), passengers: [Passenger(pref: "SU")]));

        Assert.Equal("SU", (await Json(response)).GetProperty("passengers")[0].GetProperty("berth").GetString());
    }

    [Fact]
    public async Task Group_members_get_their_preferred_berths_when_free()
    {
        using var client = factory.ClientFor();

        var response = await Book(client, Request(FreshDate(), passengers: [Passenger("Meera Nair", pref: "LB"), Passenger("Arjun Nair", 44, "M", "UB"), Passenger("Dev Nair", 12, "M")]));
        var berths = (await Json(response)).GetProperty("passengers").EnumerateArray().Select(p => p.GetProperty("berth").GetString()).ToList();

        Assert.Equal("LB", berths[0]);
        Assert.Equal("UB", berths[1]);
    }

    [Fact]
    public async Task A_group_stays_in_one_coach_even_when_preferences_differ()
    {
        using var client = factory.ClientFor();
        var date = FreshDate();
        // Take B1's remaining General lower berths, so the next lower berth is in B2.
        while (true)
        {
            var single = await Json(await Book(client, Request(date, cls: "3A", passengers: [Passenger(pref: "LB")])));
            var first = single.GetProperty("passengers")[0];
            if (first.GetProperty("coach").GetString() == "B2" || first.GetProperty("berth").GetString() != "LB")
            {
                break;
            }
        }

        var response = await Book(client, Request(date, cls: "3A", passengers: [Passenger("Priya Sharma", 29, "F", "LB"), Passenger("Kabir Sharma", 7, "M", "UB"), Passenger("Ira Sharma", 9, "F")]));
        var passengers = (await Json(response)).GetProperty("passengers").EnumerateArray().ToList();

        Assert.Equal("B2", passengers[0].GetProperty("coach").GetString());
        Assert.Equal("LB", passengers[0].GetProperty("berth").GetString());
        Assert.All(passengers, p => Assert.Equal("B2", p.GetProperty("coach").GetString()));
    }

    [Fact]
    public async Task Invalid_passengers_get_field_errors()
    {
        using var client = factory.ClientFor();

        var response = await Book(client, Request(FreshDate(), passengers: [Passenger("X", 3, "Q")]));
        var problem = await Json(response);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.True(problem.GetProperty("errors").EnumerateObject().Count() >= 3);
    }

    [Fact]
    public async Task Catalog_errors_reach_the_client_unchanged()
    {
        using var client = factory.ClientFor();

        var response = await Book(client, Request(FreshDate(), train: "99999"));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("train_not_found", await Code(response));
    }
}
