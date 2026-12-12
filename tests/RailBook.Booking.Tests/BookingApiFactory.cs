using System.Globalization;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Security.Cryptography;
using MassTransit;
using MassTransit.Testing;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using RailBook.Booking.Catalog;
using RailBook.Booking.Data;
using RailBook.BuildingBlocks.Persistence;
using Testcontainers.PostgreSql;

namespace RailBook.Booking.Tests;

/// <summary>
/// Booking API on a real Postgres. Catalog is faked, tokens are signed with a
/// test key, and the clock is controllable (hold expiry).
/// Small rakes keep the numbers easy: one SL coach (72 berths), two 3A coaches.
/// </summary>
public class BookingApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:17-alpine").Build();
    private static readonly RsaSecurityKey SigningKey = new(RSA.Create(2048)) { KeyId = "test" };

    public FakeTimeProvider Clock { get; } = new(DateTimeOffset.UtcNow);

    public string ConnectionString => _postgres.GetConnectionString();

    protected virtual IReadOnlyDictionary<string, string> Settings { get; } = new Dictionary<string, string>
    {
        ["Inventory:Quotas:TQ"] = "0.25",
        ["Inventory:Quotas:SS"] = "0.1",
        ["Inventory:Quotas:LD"] = "0.05",
    };

    public async ValueTask InitializeAsync()
    {
        await _postgres.StartAsync();
        await using var db = NewDb();
        await db.Database.MigrateAsync();
    }

    public BookingDb NewDb()
    {
        var options = new DbContextOptionsBuilder<BookingDb>();
        PersistenceExtensions.Configure(options, ConnectionString, BookingDb.Schema);
        return new BookingDb(options.Options);
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("ConnectionStrings:Postgres", ConnectionString);
        builder.UseSetting("Auth:Authority", "");
        builder.UseSetting("Booking:SweepSeconds", "3600");
        builder.UseSetting("Inventory:Coaches:SL", "1");
        builder.UseSetting("Inventory:Coaches:3A", "2");
        // No RAC berths unless a test asks for them: the seat counts stay round.
        builder.UseSetting("Inventory:RacBerths:SL", "0");
        builder.UseSetting("Inventory:RacBerths:3A", "0");
        foreach (var (key, value) in Settings)
        {
            builder.UseSetting(key, value);
        }

        builder.ConfigureTestServices(services =>
        {
            services.AddSingleton<TimeProvider>(Clock);
            services.AddSingleton<ITrainCatalog>(new FakeCatalog(Clock));
            // RabbitMQ swapped for an in-memory bus; consumers and the outbox stay as configured.
            services.AddMassTransitTestHarness();
            services.Configure<TestHarnessOptions>(o =>
            {
                o.TestTimeout = TimeSpan.FromSeconds(30);
                o.TestInactivityTimeout = TimeSpan.FromSeconds(5);
            });
            services.PostConfigure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme,
                o => o.TokenValidationParameters.IssuerSigningKey = SigningKey);
        });
    }

    /// <summary>A client authenticated as <paramref name="userId"/> (a fresh user by default).</summary>
    public HttpClient ClientFor(Guid? userId = null)
    {
        var client = CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Token(userId ?? Guid.CreateVersion7()));
        return client;
    }

    private static string Token(Guid userId) => new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
    {
        Issuer = "railbook",
        Audience = "railbook-api",
        Subject = new ClaimsIdentity([new Claim("sub", userId.ToString()), new Claim("name", "Test User"), new Claim("email", $"{userId:N}@example.com")]),
        Expires = DateTime.UtcNow.AddHours(1),
        SigningCredentials = new SigningCredentials(SigningKey, SecurityAlgorithms.RsaSha256),
    });

    public ITestHarness Harness => Services.GetTestHarness();

    private readonly SemaphoreSlim _eventsGate = new(1, 1);
    private PublishedEvents? _events;

    /// <summary>Events booking has published (subscribed on first use).</summary>
    public async Task<PublishedEvents> EventsAsync()
    {
        await _eventsGate.WaitAsync();
        try
        {
            return _events ??= await PublishedEvents.ConnectAsync(Harness.Bus);
        }
        finally
        {
            _eventsGate.Release();
        }
    }

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        await _postgres.DisposeAsync();
        GC.SuppressFinalize(this);
    }

    public static string Iso(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}

/// <summary>Same API, but every berth is General quota (for the concurrency tests).</summary>
public sealed class GeneralOnlyBookingApiFactory : BookingApiFactory
{
    protected override IReadOnlyDictionary<string, string> Settings { get; } = new Dictionary<string, string>
    {
        ["Inventory:Quotas:TQ"] = "0",
        ["Inventory:Quotas:SS"] = "0",
        ["Inventory:Quotas:LD"] = "0",
    };
}

/// <summary>
/// One SL coach, all General quota, with 2 RAC berths (4 RAC places) and a
/// waiting list of 3: small enough to fill in a test.
/// 70 berths + 4 RAC + 3 WL.
/// </summary>
public sealed class WaitlistApiFactory : BookingApiFactory
{
    public const int Berths = 70;
    public const int RacPlaces = 4;
    public const int WaitlistLimit = 3;

    protected override IReadOnlyDictionary<string, string> Settings { get; } = new Dictionary<string, string>
    {
        ["Inventory:Quotas:TQ"] = "0",
        ["Inventory:Quotas:SS"] = "0",
        ["Inventory:Quotas:LD"] = "0",
        ["Inventory:RacBerths:SL"] = "2",
        ["Booking:WaitlistLimit"] = "3",
    };
}
