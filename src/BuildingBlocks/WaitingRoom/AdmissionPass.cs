using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.WebUtilities;

namespace RailBook.BuildingBlocks.WaitingRoom;

/// <summary>
/// A short-lived, user-bound proof that the holder left the waiting room:
/// <c>base64url("{userId}|{windowId}|{expiresUnix}") + "." + base64url(HMAC-SHA256)</c>.
/// Verified statelessly at the gateway, so admission costs no lookups on the hot path.
/// </summary>
public static class AdmissionPass
{
    public const string Header = "X-Admission-Pass";

    public static string Issue(string secret, Guid userId, string windowId, DateTimeOffset expiresAt)
    {
        var payload = string.Create(CultureInfo.InvariantCulture, $"{userId:D}|{windowId}|{expiresAt.ToUnixTimeSeconds()}");
        var body = WebEncoders.Base64UrlEncode(Encoding.UTF8.GetBytes(payload));
        return $"{body}.{Sign(secret, body)}";
    }

    /// <summary>True when the pass is authentic, unexpired, for this user and for this window.</summary>
    public static bool IsValid(string secret, string? pass, Guid userId, string windowId, DateTimeOffset now)
    {
        if (string.IsNullOrEmpty(pass) || string.IsNullOrEmpty(secret))
        {
            return false;
        }

        var dot = pass.IndexOf('.', StringComparison.Ordinal);
        if (dot <= 0 || dot == pass.Length - 1)
        {
            return false;
        }

        var body = pass[..dot];
        byte[] given;
        try
        {
            given = WebEncoders.Base64UrlDecode(pass[(dot + 1)..]);
        }
        catch (FormatException)
        {
            return false;
        }

        if (!CryptographicOperations.FixedTimeEquals(given, Mac(secret, body)))
        {
            return false;
        }

        var parts = Encoding.UTF8.GetString(WebEncoders.Base64UrlDecode(body)).Split('|');
        return parts.Length == 3
            && Guid.TryParse(parts[0], out var passUser) && passUser == userId
            && string.Equals(parts[1], windowId, StringComparison.Ordinal)
            && long.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out var expires)
            && now.ToUnixTimeSeconds() < expires;
    }

    private static string Sign(string secret, string body) => WebEncoders.Base64UrlEncode(Mac(secret, body));

    private static byte[] Mac(string secret, string body) =>
        HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes(body));
}
