namespace RailBook.Identity.Data;

public static class Roles
{
    public const string User = "user";
    public const string Admin = "admin";
}

public sealed class User
{
    public Guid Id { get; init; } = Guid.CreateVersion7();
    public required string FullName { get; set; }

    /// <summary>Stored lower-cased; uniqueness is enforced on this value.</summary>
    public required string Email { get; set; }

    /// <summary>10-digit Indian mobile number.</summary>
    public required string Mobile { get; set; }

    public string PasswordHash { get; set; } = "";
    public string Role { get; set; } = Roles.User;
    public int FailedLoginCount { get; set; }
    public DateTimeOffset? LockoutEndsAt { get; set; }
    public DateTimeOffset CreatedAt { get; init; }
    public DateTimeOffset? LastLoginAt { get; set; }

    public static string NormalizeEmail(string email) => email.Trim().ToLowerInvariant();
}

/// <summary>
/// Opaque refresh token. Only the SHA-256 hash is stored. Tokens rotate on
/// every use; all tokens descending from one login share a FamilyId so a
/// replayed (stolen) token can revoke the whole chain.
/// </summary>
public sealed class RefreshToken
{
    public Guid Id { get; init; } = Guid.CreateVersion7();
    public Guid UserId { get; init; }
    public Guid FamilyId { get; init; }
    public required string TokenHash { get; init; }
    public DateTimeOffset CreatedAt { get; init; }
    public DateTimeOffset ExpiresAt { get; init; }
    public DateTimeOffset? RevokedAt { get; set; }
    public Guid? ReplacedById { get; set; }
}

/// <summary>
/// RSA key used to sign access tokens. Public halves are published via JWKS
/// so other services can verify tokens without sharing a secret.
/// </summary>
public sealed class SigningKey
{
    public required string Id { get; init; }
    public required byte[] PrivateKeyPkcs8 { get; init; }
    public DateTimeOffset CreatedAt { get; init; }

    /// <summary>After this the key no longer signs, but still validates until <see cref="RetireAt"/>.</summary>
    public DateTimeOffset SignUntil { get; init; }

    public DateTimeOffset RetireAt { get; init; }
}
