using System.Globalization;
using System.Threading.RateLimiting;
using RailBook.BuildingBlocks;
using RailBook.BuildingBlocks.Auth;
using RailBook.BuildingBlocks.WaitingRoom;
using RailBook.Gateway;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults("gateway");

// Validates tokens when present so rate limits key on the user, and so
// routes marked AuthorizationPolicy=default reject anonymous calls early.
builder.AddRailBookAuthentication();

builder.Services.AddReverseProxy()
    .LoadFromConfig(builder.Configuration.GetSection("ReverseProxy"));

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddOptions<WaitingRoomOptions>()
    .Bind(builder.Configuration.GetSection(WaitingRoomOptions.Section))
    .Validate(o => !o.Enabled || !string.IsNullOrWhiteSpace(o.PassSecret), "WaitingRoom:PassSecret is required while the waiting room is enabled.")
    .ValidateOnStart();

var rateLimits = builder.Configuration.GetSection(RateLimitOptions.Section).Get<RateLimitOptions>() ?? new RateLimitOptions();
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.OnRejected = (ctx, _) =>
    {
        if (ctx.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
        {
            ctx.HttpContext.Response.Headers.RetryAfter =
                ((int)Math.Ceiling(retryAfter.TotalSeconds)).ToString(CultureInfo.InvariantCulture);
        }
        return ValueTask.CompletedTask;
    };

    // Per-client token bucket: authenticated users by user id, anonymous by IP.
    // Payment webhooks are signed and all arrive from the provider's few addresses,
    // so a per-client bucket would throttle every customer's payment at once.
    options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(ctx =>
        ctx.Request.Path.StartsWithSegments("/api/payments/webhook", StringComparison.OrdinalIgnoreCase)
            || ctx.Request.Path.StartsWithSegments("/api/payments/razorpay/webhook", StringComparison.OrdinalIgnoreCase)
        ? RateLimitPartition.GetNoLimiter("webhook")
        : RateLimitPartition.GetTokenBucketLimiter(ClientKey.For(ctx), _ => new TokenBucketRateLimiterOptions
        {
            TokenLimit = rateLimits.BurstPerClient,
            TokensPerPeriod = rateLimits.RequestsPerSecondPerClient,
            ReplenishmentPeriod = TimeSpan.FromSeconds(1),
            QueueLimit = 0,
            AutoReplenishment = true,
        }));

    // Tighter per-route budgets on top of the global bucket.
    options.AddPolicy(RateLimitPolicies.Auth, ctx => PerMinute(ClientKey.Ip(ctx), rateLimits.AuthPerMinutePerIp));
    options.AddPolicy(RateLimitPolicies.BookingCreate, ctx => PerMinute(ClientKey.For(ctx), rateLimits.BookingsPerMinutePerUser));
    options.AddPolicy(RateLimitPolicies.QueueJoin, ctx => PerMinute(ClientKey.For(ctx), rateLimits.QueueJoinsPerMinutePerUser));
});

var app = builder.Build();

app.UseServiceDefaults();
app.UseAuthentication();
app.UseRateLimiter();
app.UseAuthorization();

app.MapDefaultEndpoints();
app.MapGet("/api", () => Results.Ok(new { service = "railbook-gateway", status = "ok" }))
    .DisableRateLimiting();
// A custom pipeline replaces YARP's default one, so the standard steps are listed again.
app.MapReverseProxy(proxy =>
{
    proxy.Use(Admission.CheckAsync);
    proxy.UseSessionAffinity();
    proxy.UseLoadBalancing();
    proxy.UsePassiveHealthChecks();
});

app.Run();

static RateLimitPartition<string> PerMinute(string key, int limit) =>
    RateLimitPartition.GetSlidingWindowLimiter(key, _ => new SlidingWindowRateLimiterOptions
    {
        PermitLimit = limit,
        Window = TimeSpan.FromMinutes(1),
        SegmentsPerWindow = 6,
        QueueLimit = 0,
    });

public partial class Program;
