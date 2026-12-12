using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace RailBook.Gateway.Tests;

public sealed class GatewayTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    [Theory]
    [InlineData("/health/live")]
    [InlineData("/health/ready")]
    public async Task Health_probes_return_200(string path)
    {
        using var client = factory.CreateClient();

        var response = await client.GetAsync(new Uri(path, UriKind.Relative), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Api_root_reports_status()
    {
        using var client = factory.CreateClient();

        var body = await client.GetFromJsonAsync<Dictionary<string, string>>(new Uri("/api", UriKind.Relative), TestContext.Current.CancellationToken);

        Assert.NotNull(body);
        Assert.Equal("ok", body["status"]);
    }

    [Fact]
    public async Task Unknown_route_returns_problem_details()
    {
        using var client = factory.CreateClient();

        var response = await client.GetAsync(new Uri("/api/does-not-exist", UriKind.Relative), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task Client_over_rate_limit_gets_429_with_retry_after()
    {
        using var limited = factory.WithWebHostBuilder(b => b
            .UseSetting("RateLimiting:BurstPerClient", "3")
            .UseSetting("RateLimiting:RequestsPerSecondPerClient", "1"));
        using var client = limited.CreateClient();

        var statuses = new List<HttpStatusCode>();
        HttpResponseMessage? rejected = null;
        for (var i = 0; i < 6; i++)
        {
            var response = await client.GetAsync(new Uri("/health/live", UriKind.Relative), TestContext.Current.CancellationToken);
            statuses.Add(response.StatusCode);
            if (response.StatusCode == HttpStatusCode.TooManyRequests)
            {
                rejected = response;
            }
        }

        Assert.Equal(3, statuses.Count(s => s == HttpStatusCode.OK));
        Assert.NotNull(rejected);
        Assert.True(rejected.Headers.Contains("Retry-After"));
    }

    [Theory]
    [InlineData("/api/me")]
    [InlineData("/api/bookings")]
    [InlineData("/api/bookings/1234567890")]
    public async Task Protected_route_rejects_anonymous_callers_at_the_gateway(string path)
    {
        using var client = factory.CreateClient();

        var response = await client.GetAsync(new Uri(path, UriKind.Relative), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }
}
