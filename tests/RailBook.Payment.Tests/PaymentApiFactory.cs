using System.Collections.Concurrent;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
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
using RailBook.BuildingBlocks.Persistence;
using RailBook.Messaging.Contracts;
using RailBook.Payment.Data;
using RailBook.Payment.Gateway;
using RailBook.Payment.Payments;
using Testcontainers.PostgreSql;

namespace RailBook.Payment.Tests;

/// <summary>
/// Payment API on a real Postgres with an in-memory bus. Booking is faked, and
/// the mock provider's webhooks are delivered straight back into the test server.
/// </summary>
public class PaymentApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    public const string WebhookSecret = "test-webhook-secret";

    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:17-alpine").Build();
    private static readonly RsaSecurityKey SigningKey = new(RSA.Create(2048)) { KeyId = "test" };
    private readonly SemaphoreSlim _eventsGate = new(1, 1);
    private Events? _events;

    public FakeTimeProvider Clock { get; } = new(DateTimeOffset.UtcNow);

    public FakeBookingClient Bookings { get; } = new();

    public async ValueTask InitializeAsync()
    {
        await _postgres.StartAsync();
        await using var db = NewDb();
        await db.Database.MigrateAsync();
    }

    public PaymentDb NewDb()
    {
        var options = new DbContextOptionsBuilder<PaymentDb>();
        PersistenceExtensions.Configure(options, _postgres.GetConnectionString(), PaymentDb.Schema);
        return new PaymentDb(options.Options);
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("ConnectionStrings:Postgres", _postgres.GetConnectionString());
        builder.UseSetting("Auth:Authority", "");
        builder.UseSetting("PaymentGateway:WebhookSecret", WebhookSecret);

        builder.ConfigureTestServices(services =>
        {
            services.AddSingleton<TimeProvider>(Clock);
            services.AddSingleton<IBookingClient>(Bookings);
            services.AddSingleton<IWebhookSender>(new LoopbackWebhookSender(this));
            services.AddMassTransitTestHarness();
            services.PostConfigure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme,
                o => o.TokenValidationParameters.IssuerSigningKey = SigningKey);
            ConfigureProvider(services);
        });
        ConfigureProvider(builder);
    }

    /// <summary>Hooks for factories that swap the payment provider.</summary>
    protected virtual void ConfigureProvider(IWebHostBuilder builder)
    {
    }

    protected virtual void ConfigureProvider(IServiceCollection services)
    {
    }

    public HttpClient ClientFor(Guid userId, string role = "user")
    {
        var client = CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = "railbook",
            Audience = "railbook-api",
            Subject = new ClaimsIdentity([new Claim("sub", userId.ToString()), new Claim("name", "Test User"), new Claim("role", role)]),
            Expires = DateTime.UtcNow.AddHours(1),
            SigningCredentials = new SigningCredentials(SigningKey, SecurityAlgorithms.RsaSha256),
        }));
        return client;
    }

    public ITestHarness Harness => Services.GetTestHarness();

    /// <summary>Events payment has published, as a subscriber receives them (subscribed on first use).</summary>
    public async Task<Events> EventsAsync()
    {
        await _eventsGate.WaitAsync();
        try
        {
            if (_events is null)
            {
                var events = new Events();
                var handle = Harness.Bus.ConnectReceiveEndpoint($"test-sink-{Guid.NewGuid():N}", e =>
                {
                    e.Handler<PaymentSucceeded>(c =>
                    {
                        events.Succeeded.Enqueue(c.Message);
                        return Task.CompletedTask;
                    });
                    e.Handler<PaymentRefunded>(c =>
                    {
                        events.Refunded.Enqueue(c.Message);
                        return Task.CompletedTask;
                    });
                });
                await handle.Ready;
                _events = events;
            }
            return _events;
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
        _eventsGate.Dispose();
        GC.SuppressFinalize(this);
    }

    public sealed class Events
    {
        public ConcurrentQueue<PaymentSucceeded> Succeeded { get; } = new();
        public ConcurrentQueue<PaymentRefunded> Refunded { get; } = new();
    }

    /// <summary>Posts webhooks to the test server itself, as the real provider would over the network.</summary>
    private sealed class LoopbackWebhookSender(PaymentApiFactory factory) : IWebhookSender
    {
        public async Task SendAsync(string body, string signature, CancellationToken ct)
        {
            using var client = factory.CreateClient();
            using var content = new StringContent(body, Encoding.UTF8, new MediaTypeHeaderValue("application/json"));
            using var request = new HttpRequestMessage(HttpMethod.Post, "/api/payments/webhook") { Content = content };
            request.Headers.Add(WebhookSignature.Header, signature);
            using var response = await client.SendAsync(request, ct);
            response.EnsureSuccessStatusCode();
        }
    }
}

public sealed class FakeBookingClient : IBookingClient
{
    private readonly ConcurrentDictionary<string, BookingSummary> _bookings = new();

    public BookingSummary Add(BookingSummary booking) => _bookings[booking.Pnr] = booking;

    public Task<BookingSummary?> GetAsync(string pnr, CancellationToken ct) =>
        Task.FromResult(_bookings.TryGetValue(pnr, out var b) ? b : null);
}
