using System.Security.Claims;

namespace RailBook.Gateway;

public sealed class RateLimitOptions
{
    public const string Section = "RateLimiting";

    /// <summary>Sustained requests per second allowed for one client.</summary>
    public int RequestsPerSecondPerClient { get; init; } = 10;

    /// <summary>Short burst allowance on top of the sustained rate.</summary>
    public int BurstPerClient { get; init; } = 20;

    /// <summary>Sign-in and sign-up attempts per minute from one IP (credential stuffing).</summary>
    public int AuthPerMinutePerIp { get; init; } = 20;

    /// <summary>Booking attempts per minute for one account (seat hoarding by scripts).</summary>
    public int BookingsPerMinutePerUser { get; init; } = 6;

    /// <summary>Queue joins per minute for one account.</summary>
    public int QueueJoinsPerMinutePerUser { get; init; } = 10;
}

internal static class RateLimitPolicies
{
    public const string Auth = "auth";
    public const string BookingCreate = "booking-create";
    public const string QueueJoin = "queue-join";
}

internal static class ClientKey
{
    /// <summary>
    /// Identity used for rate limiting: the authenticated user id when present
    /// (so one account can't spread load over many IPs), otherwise the client IP
    /// (already resolved from X-Forwarded-For by the forwarded-headers middleware).
    /// </summary>
    public static string For(HttpContext ctx)
    {
        var userId = ctx.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? ctx.User.FindFirstValue("sub");
        if (!string.IsNullOrEmpty(userId))
        {
            return $"user:{userId}";
        }

        return Ip(ctx);
    }

    public static string Ip(HttpContext ctx) => $"ip:{ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown"}";
}
