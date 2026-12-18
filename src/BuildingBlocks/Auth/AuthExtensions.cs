using System.Security.Claims;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.IdentityModel.Tokens;

namespace RailBook.BuildingBlocks.Auth;

public sealed class AuthOptions
{
    public const string Section = "Auth";

    /// <summary>Value of the <c>iss</c> claim. Same in every service.</summary>
    public string Issuer { get; set; } = "railbook";

    /// <summary>Value of the <c>aud</c> claim for API access tokens.</summary>
    public string Audience { get; set; } = "railbook-api";

    /// <summary>
    /// Base URL of the identity service, used to fetch signing keys from
    /// <c>/.well-known/openid-configuration</c>. Empty in the identity service
    /// itself, which validates against its own key store.
    /// </summary>
    public string? Authority { get; set; }
}

public static class RailBookClaims
{
    public const string Subject = "sub";
    public const string Name = "name";
    public const string Email = "email";
    public const string Role = "role";

    public static Guid UserId(this ClaimsPrincipal user)
    {
        var value = user.FindFirstValue(Subject);
        return Guid.TryParse(value, out var id) ? id : throw new InvalidOperationException("Authenticated user has no valid 'sub' claim.");
    }
}

public static class RailBookPolicies
{
    /// <summary>Policy for /api/admin/* endpoints in every service.</summary>
    public const string Admin = "admin";

    public const string AdminRole = "admin";

    /// <summary>
    /// Admin list endpoints page with <c>page</c> (1-based) and <c>size</c>; both are clamped.
    /// </summary>
    public static (int Skip, int Take) Page(int? page, int? size)
    {
        var take = Math.Clamp(size ?? 25, 1, 100);
        return ((Math.Max(page ?? 1, 1) - 1) * take, take);
    }
}

public static class AuthExtensions
{
    public static IHostApplicationBuilder AddRailBookAuthentication(this IHostApplicationBuilder builder)
    {
        var options = builder.Configuration.GetSection(AuthOptions.Section).Get<AuthOptions>() ?? new AuthOptions();
        builder.Services.Configure<AuthOptions>(builder.Configuration.GetSection(AuthOptions.Section));

        builder.Services
            .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
            .AddJwtBearer(jwt =>
            {
                jwt.MapInboundClaims = false;
                if (!string.IsNullOrWhiteSpace(options.Authority))
                {
                    var authority = options.Authority.TrimEnd('/');
                    jwt.MetadataAddress = $"{authority}/.well-known/openid-configuration";
                    jwt.RequireHttpsMetadata = authority.StartsWith("https://", StringComparison.OrdinalIgnoreCase);
                    jwt.RefreshOnIssuerKeyNotFound = true;
                }

                jwt.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidIssuer = options.Issuer,
                    ValidAudience = options.Audience,
                    ValidateIssuer = true,
                    ValidateAudience = true,
                    ValidateLifetime = true,
                    ValidateIssuerSigningKey = true,
                    ValidAlgorithms = [SecurityAlgorithms.RsaSha256],
                    NameClaimType = RailBookClaims.Name,
                    RoleClaimType = RailBookClaims.Role,
                    ClockSkew = TimeSpan.FromSeconds(30),
                };
            });

        builder.Services.AddAuthorizationBuilder()
            .AddPolicy(RailBookPolicies.Admin, policy => policy.RequireAuthenticatedUser().RequireRole(RailBookPolicies.AdminRole));
        return builder;
    }
}
