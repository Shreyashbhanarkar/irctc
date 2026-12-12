using System.Globalization;
using System.Threading.RateLimiting;
using RailBook.BuildingBlocks;
using RailBook.BuildingBlocks.Auth;
using RailBook.Gateway;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults("gateway");

// Validates tokens when present so rate limits key on the user, and so
// routes marked AuthorizationPolicy=default reject anonymous calls early.
builder.AddRailBookAuthentication();

builder.Services.AddReverseProxy()
    .LoadFromConfig(builder.Configuration.GetSection("ReverseProxy"));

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
    options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(ctx =>
        RateLimitPartition.GetTokenBucketLimiter(ClientKey.For(ctx), _ => new TokenBucketRateLimiterOptions
        {
            TokenLimit = rateLimits.BurstPerClient,
            TokensPerPeriod = rateLimits.RequestsPerSecondPerClient,
            ReplenishmentPeriod = TimeSpan.FromSeconds(1),
            QueueLimit = 0,
            AutoReplenishment = true,
        }));
});

var app = builder.Build();

app.UseServiceDefaults();
app.UseAuthentication();
app.UseRateLimiter();
app.UseAuthorization();

app.MapDefaultEndpoints();
app.MapGet("/api", () => Results.Ok(new { service = "railbook-gateway", status = "ok" }))
    .DisableRateLimiting();
app.MapReverseProxy();

app.Run();

public partial class Program;
