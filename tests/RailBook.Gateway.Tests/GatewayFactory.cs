using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using RailBook.Testing;

namespace RailBook.Gateway.Tests;

/// <summary>Gateway with test-signed tokens, a fixed clock and no upstream services (proxied calls fail with 502).</summary>
public sealed class GatewayFactory : WebApplicationFactory<Program>
{
    public const string Secret = "gateway-test-secret";

    public FakeTimeProvider Clock { get; } = new(DateTimeOffset.UtcNow);

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("Auth:Authority", "");
        builder.UseSetting("WaitingRoom:PassSecret", Secret);
        builder.ConfigureTestServices(services =>
        {
            services.AddSingleton<TimeProvider>(Clock);
            TestTokens.TrustTestKey(services);
        });
    }
}
