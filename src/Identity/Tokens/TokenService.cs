using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using RailBook.BuildingBlocks.Auth;
using RailBook.Identity.Data;

namespace RailBook.Identity.Tokens;

public sealed class JwtTokenOptions
{
    public const string Section = "Tokens";
    public int AccessTokenMinutes { get; set; } = 15;
    public int RefreshTokenDays { get; set; } = 14;
    public int SigningKeyRotationDays { get; set; } = 30;
}

public sealed record IssuedTokens(string AccessToken, DateTimeOffset AccessTokenExpiresAt, string RefreshToken, DateTimeOffset RefreshTokenExpiresAt);

public enum RefreshFailure
{
    None,
    Invalid,
    Expired,
    Reused,
}

public sealed class TokenService(
    IdentityDb db,
    SigningKeyStore keys,
    IOptions<JwtTokenOptions> tokenOptions,
    IOptions<AuthOptions> authOptions,
    TimeProvider clock)
{
    /// <summary>Two tabs refreshing at the same moment is not an attack.</summary>
    private static readonly TimeSpan ReuseGracePeriod = TimeSpan.FromSeconds(30);

    private static readonly JsonWebTokenHandler Handler = new();

    /// <summary>Issues tokens for a fresh login (new token family). Caller saves changes.</summary>
    public IssuedTokens IssueForLogin(User user) => Issue(user, Guid.CreateVersion7(), out _);

    /// <summary>Rotates a refresh token. Caller saves changes on success and on reuse.</summary>
    public async Task<(IssuedTokens? Tokens, User? User, RefreshFailure Failure)> RotateAsync(string rawToken, CancellationToken ct)
    {
        var hash = Hash(rawToken);
        var now = clock.GetUtcNow();
        var existing = await db.RefreshTokens.SingleOrDefaultAsync(t => t.TokenHash == hash, ct);
        if (existing is null)
        {
            return (null, null, RefreshFailure.Invalid);
        }

        if (existing.RevokedAt is { } revokedAt)
        {
            if (now - revokedAt > ReuseGracePeriod)
            {
                // A rotated token came back: assume theft, end every session in this family.
                await db.RefreshTokens
                    .Where(t => t.FamilyId == existing.FamilyId && t.RevokedAt == null)
                    .ExecuteUpdateAsync(s => s.SetProperty(t => t.RevokedAt, now), ct);
            }
            return (null, null, RefreshFailure.Reused);
        }

        if (existing.ExpiresAt <= now)
        {
            return (null, null, RefreshFailure.Expired);
        }

        var user = await db.Users.SingleAsync(u => u.Id == existing.UserId, ct);
        var tokens = Issue(user, existing.FamilyId, out var replacement);
        existing.RevokedAt = now;
        existing.ReplacedById = replacement.Id;
        return (tokens, user, RefreshFailure.None);
    }

    public async Task RevokeAsync(string rawToken, CancellationToken ct)
    {
        var hash = Hash(rawToken);
        var now = clock.GetUtcNow();
        var token = await db.RefreshTokens.SingleOrDefaultAsync(t => t.TokenHash == hash, ct);
        if (token is not null)
        {
            await db.RefreshTokens
                .Where(t => t.FamilyId == token.FamilyId && t.RevokedAt == null)
                .ExecuteUpdateAsync(s => s.SetProperty(t => t.RevokedAt, now), ct);
        }
    }

    private IssuedTokens Issue(User user, Guid familyId, out RefreshToken refresh)
    {
        var now = clock.GetUtcNow();
        var accessExpires = now.AddMinutes(tokenOptions.Value.AccessTokenMinutes);
        var refreshExpires = now.AddDays(tokenOptions.Value.RefreshTokenDays);

        var descriptor = new SecurityTokenDescriptor
        {
            Issuer = authOptions.Value.Issuer,
            Audience = authOptions.Value.Audience,
            IssuedAt = now.UtcDateTime,
            NotBefore = now.UtcDateTime,
            Expires = accessExpires.UtcDateTime,
            SigningCredentials = new SigningCredentials(keys.CurrentSigningKey, SecurityAlgorithms.RsaSha256),
            Subject = new ClaimsIdentity(
            [
                new Claim(RailBookClaims.Subject, user.Id.ToString()),
                new Claim(RailBookClaims.Name, user.FullName),
                new Claim(RailBookClaims.Email, user.Email),
                new Claim(RailBookClaims.Role, user.Role),
                new Claim(JwtRegisteredClaimNames.Jti, Guid.CreateVersion7().ToString()),
            ]),
        };
        var accessToken = Handler.CreateToken(descriptor);

        var raw = Base64UrlEncoder.Encode(RandomNumberGenerator.GetBytes(32));
        refresh = new RefreshToken
        {
            UserId = user.Id,
            FamilyId = familyId,
            TokenHash = Hash(raw),
            CreatedAt = now,
            ExpiresAt = refreshExpires,
        };
        db.RefreshTokens.Add(refresh);

        return new IssuedTokens(accessToken, accessExpires, raw, refreshExpires);
    }

    private static string Hash(string raw) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(raw)));
}
