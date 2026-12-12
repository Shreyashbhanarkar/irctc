using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using RailBook.BuildingBlocks.WaitingRoom;
using RailBook.Testing;

namespace RailBook.Gateway.Tests;

public sealed class AdmissionTests(GatewayFactory factory) : IClassFixture<GatewayFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static StringContent Body() => new("{}", System.Text.Encoding.UTF8, "application/json");

    private HttpClient Client(Guid user, bool alwaysOn, string? pass = null)
    {
        var client = factory.WithWebHostBuilder(b => b.UseSetting("WaitingRoom:AlwaysOn", alwaysOn ? "true" : "false")).CreateClient();
        TestTokens.SignIn(client, user);
        if (pass is not null)
        {
            client.DefaultRequestHeaders.Add(AdmissionPass.Header, pass);
        }
        return client;
    }

    private string PassFor(Guid user)
    {
        var now = factory.Clock.GetUtcNow();
        var window = WaitingRoomSchedule.Active(new WaitingRoomOptions { AlwaysOn = true }, now)!;
        return AdmissionPass.Issue(GatewayFactory.Secret, user, window.Id, now.AddMinutes(10));
    }

    [Fact]
    public async Task While_the_room_is_open_booking_without_a_pass_is_refused()
    {
        using var client = Client(Guid.CreateVersion7(), alwaysOn: true);

        var response = await client.PostAsync(new Uri("/api/bookings", UriKind.Relative), Body(), Ct);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Equal("admission_required", problem.GetProperty("code").GetString());
    }

    [Fact]
    public async Task A_valid_pass_goes_through_to_booking()
    {
        var user = Guid.CreateVersion7();
        using var client = Client(user, alwaysOn: true, PassFor(user));

        var response = await client.PostAsync(new Uri("/api/bookings", UriKind.Relative), Body(), Ct);

        // No booking service in this test: reaching the proxy step is the pass.
        Assert.Equal(HttpStatusCode.BadGateway, response.StatusCode);
    }

    [Fact]
    public async Task Someone_elses_pass_is_refused()
    {
        using var client = Client(Guid.CreateVersion7(), alwaysOn: true, PassFor(Guid.CreateVersion7()));

        var response = await client.PostAsync(new Uri("/api/bookings", UriKind.Relative), Body(), Ct);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Other_booking_calls_are_never_gated()
    {
        using var client = Client(Guid.CreateVersion7(), alwaysOn: true);

        var response = await client.GetAsync(new Uri("/api/bookings", UriKind.Relative), Ct);

        Assert.Equal(HttpStatusCode.BadGateway, response.StatusCode);
    }

    [Fact]
    public async Task Outside_a_window_booking_needs_no_pass()
    {
        // 15:00 IST: after both Tatkal windows.
        factory.Clock.SetUtcNow(new DateTimeOffset(2027, 1, 20, 9, 30, 0, TimeSpan.Zero));
        using var client = Client(Guid.CreateVersion7(), alwaysOn: false);

        var response = await client.PostAsync(new Uri("/api/bookings", UriKind.Relative), Body(), Ct);

        Assert.Equal(HttpStatusCode.BadGateway, response.StatusCode);
    }

    [Fact]
    public async Task Sign_in_attempts_are_limited_per_ip()
    {
        using var limited = factory.WithWebHostBuilder(b => b.UseSetting("RateLimiting:AuthPerMinutePerIp", "2"));
        using var client = limited.CreateClient();

        var statuses = new List<HttpStatusCode>();
        for (var i = 0; i < 3; i++)
        {
            statuses.Add((await client.PostAsync(new Uri("/api/auth/login", UriKind.Relative), Body(), Ct)).StatusCode);
        }
        var refresh = await client.PostAsync(new Uri("/api/auth/refresh", UriKind.Relative), null, Ct);

        Assert.Equal([HttpStatusCode.BadGateway, HttpStatusCode.BadGateway, HttpStatusCode.TooManyRequests], statuses);
        Assert.NotEqual(HttpStatusCode.TooManyRequests, refresh.StatusCode);
    }
}
