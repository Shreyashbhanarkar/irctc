using System.Security.Claims;

namespace RailBook.Gateway;

public sealed class RateLimitOptions
{
    public const string Section = "RateLimiting";

    /// <summary>Sustained requests per second allowed for one client.</summary>
    public int RequestsPerSecondPerClient { get; init; } = 10;

    /// <summary>Short burst allowance on top of the sustained rate.</summary>
    public int BurstPerClient { get; init; } = 20;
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

        return $"ip:{ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown"}";
    }
}
