using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Time.Testing;
using RailBook.BuildingBlocks.Time;
using RailBook.Testing;
using RailBook.WaitingRoom.Queue;
using StackExchange.Redis;

namespace RailBook.WaitingRoom.Tests;

/// <summary>
/// Waiting room on a real Valkey with a controllable clock, set to 09:58 IST:
/// inside the 10:00 Tatkal window's lead-in. The background ticker is removed;
/// tests call <see cref="TickAsync"/> so admission happens exactly when they say.
/// </summary>
public sealed class WaitingRoomFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    public const string Secret = "test-admission-secret";
    public const int AdmitPerSecond = 2;

    private readonly IContainer _valkey = new ContainerBuilder("valkey/valkey:8-alpine")
        .WithPortBinding(6379, true)
        .WithWaitStrategy(Wait.ForUnixContainer().UntilMessageIsLogged("Ready to accept connections"))
        .Build();

    public FakeTimeProvider Clock { get; } = new(BeforeOpening(DateTimeOffset.UtcNow));

    /// <summary>Tomorrow, 09:58 IST.</summary>
    private static DateTimeOffset BeforeOpening(DateTimeOffset now)
    {
        var day = DateOnly.FromDateTime(now.ToOffset(IndianTime.Offset).DateTime).AddDays(1);
        return new DateTimeOffset(day.ToDateTime(new TimeOnly(9, 58)), IndianTime.Offset);
    }

    public string ValkeyConnection => $"{_valkey.Hostname}:{_valkey.GetMappedPublicPort(6379)},allowAdmin=true";

    public async ValueTask InitializeAsync() => await _valkey.StartAsync();

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        await _valkey.DisposeAsync();
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("ConnectionStrings:Valkey", ValkeyConnection);
        builder.UseSetting("Auth:Authority", "");
        builder.UseSetting("WaitingRoom:PassSecret", Secret);
        builder.UseSetting("WaitingRoom:AdmitPerSecond", AdmitPerSecond.ToString(System.Globalization.CultureInfo.InvariantCulture));

        builder.ConfigureTestServices(services =>
        {
            services.AddSingleton<TimeProvider>(Clock);
            services.AddSingleton<AdmissionTicker>();
            services.RemoveAll<IHostedService>();
            TestTokens.TrustTestKey(services);
        });
    }

    public HttpClient ClientFor(Guid userId)
    {
        var client = CreateClient();
        TestTokens.SignIn(client, userId);
        return client;
    }

    /// <summary>One admission step for the current second.</summary>
    public Task<long> TickAsync() => Services.GetRequiredService<AdmissionTicker>().TickAsync();

    /// <summary>Empty queue, clock at 09:58 IST on the next day (the fake clock only moves forward). Tests in one class run one at a time.</summary>
    public async Task ResetAsync()
    {
        foreach (var server in Valkey.GetServers())
        {
            await server.FlushAllDatabasesAsync();
        }
        Clock.SetUtcNow(BeforeOpening(Clock.GetUtcNow()));
    }

    public QueueStore Store => Services.GetRequiredService<QueueStore>();

    public IConnectionMultiplexer Valkey => Services.GetRequiredService<IConnectionMultiplexer>();
}
