using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Npgsql;
using RailBook.BuildingBlocks.Auth;
using RailBook.BuildingBlocks.Errors;
using RailBook.Identity.Data;
using RailBook.Identity.Tokens;

namespace RailBook.Identity.Endpoints;

public sealed class LoginLockoutOptions
{
    public const string Section = "Lockout";
    public int MaxFailedAttempts { get; set; } = 5;
    public int Minutes { get; set; } = 15;
}

public static class AuthEndpoints
{
    public const string RefreshCookie = "rb_refresh";
    private const string CookiePath = "/api/auth";

    public static IEndpointRouteBuilder MapAuthEndpoints(this IEndpointRouteBuilder app)
    {
        var auth = app.MapGroup("/api/auth").WithTags("Auth");
        auth.MapPost("/register", Register);
        auth.MapPost("/login", Login);
        auth.MapPost("/refresh", Refresh);
        auth.MapPost("/logout", Logout);

        app.MapGet("/api/me", Me).RequireAuthorization().WithTags("Account");
        return app;
    }

    private static async Task<IResult> Register(
        RegisterRequest request,
        IdentityDb db,
        IPasswordHasher<User> hasher,
        TokenService tokens,
        TimeProvider clock,
        HttpContext http,
        CancellationToken ct)
    {
        var email = User.NormalizeEmail(request.Email);
        if (await db.Users.AnyAsync(u => u.Email == email, ct))
        {
            throw AppException.Conflict("email_taken", "An account with this email already exists.");
        }
        if (await db.Users.AnyAsync(u => u.Mobile == request.Mobile, ct))
        {
            throw AppException.Conflict("mobile_taken", "An account with this mobile number already exists.");
        }

        var now = clock.GetUtcNow();
        var user = new User
        {
            FullName = request.FullName.Trim(),
            Email = email,
            Mobile = request.Mobile,
            CreatedAt = now,
            LastLoginAt = now,
        };
        user.PasswordHash = hasher.HashPassword(user, request.Password);
        db.Users.Add(user);
        var issued = tokens.IssueForLogin(user);

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // Lost a race with a concurrent registration for the same email/mobile.
            throw AppException.Conflict("account_exists", "An account with this email or mobile number already exists.");
        }

        SetRefreshCookie(http, issued);
        return Results.Created("/api/me", new AuthResponse(issued.AccessToken, issued.AccessTokenExpiresAt, UserResponse.From(user)));
    }

    private static async Task<IResult> Login(
        LoginRequest request,
        IdentityDb db,
        IPasswordHasher<User> hasher,
        TokenService tokens,
        TimeProvider clock,
        IOptions<LoginLockoutOptions> lockout,
        HttpContext http,
        CancellationToken ct)
    {
        var email = User.NormalizeEmail(request.Email);
        var now = clock.GetUtcNow();
        var user = await db.Users.SingleOrDefaultAsync(u => u.Email == email, ct);

        // Same message for unknown email and wrong password: don't reveal which accounts exist.
        var invalid = AppException.Unauthorized("invalid_credentials", "Email or password is incorrect.");
        if (user is null)
        {
            // Spend comparable time to a real check so timing doesn't leak account existence.
            hasher.HashPassword(new User { FullName = "", Email = "", Mobile = "" }, request.Password);
            throw invalid;
        }

        if (user.LockoutEndsAt > now)
        {
            throw new AppException(StatusCodes.Status423Locked, "account_locked", "Account locked",
                "Too many failed attempts. Try again in a few minutes.");
        }

        var result = hasher.VerifyHashedPassword(user, user.PasswordHash, request.Password);
        if (result == PasswordVerificationResult.Failed)
        {
            user.FailedLoginCount++;
            if (user.FailedLoginCount >= lockout.Value.MaxFailedAttempts)
            {
                user.LockoutEndsAt = now.AddMinutes(lockout.Value.Minutes);
                user.FailedLoginCount = 0;
            }
            await db.SaveChangesAsync(ct);
            throw invalid;
        }

        if (result == PasswordVerificationResult.SuccessRehashNeeded)
        {
            user.PasswordHash = hasher.HashPassword(user, request.Password);
        }
        user.FailedLoginCount = 0;
        user.LockoutEndsAt = null;
        user.LastLoginAt = now;

        var issued = tokens.IssueForLogin(user);
        await db.SaveChangesAsync(ct);

        SetRefreshCookie(http, issued);
        return Results.Ok(new AuthResponse(issued.AccessToken, issued.AccessTokenExpiresAt, UserResponse.From(user)));
    }

    private static async Task<IResult> Refresh(IdentityDb db, TokenService tokens, HttpContext http, CancellationToken ct)
    {
        if (!http.Request.Cookies.TryGetValue(RefreshCookie, out var raw) || string.IsNullOrEmpty(raw))
        {
            // No cookie is the normal anonymous visit, not an error: the SPA asks on every page load.
            return Results.NoContent();
        }

        var (issued, user, failure) = await tokens.RotateAsync(raw, ct);
        if (issued is null || user is null)
        {
            await db.SaveChangesAsync(ct);
            ClearRefreshCookie(http);
            throw AppException.Unauthorized(failure == RefreshFailure.Expired ? "session_expired" : "invalid_session",
                "Your session has ended. Please sign in again.");
        }

        await db.SaveChangesAsync(ct);
        SetRefreshCookie(http, issued);
        return Results.Ok(new AuthResponse(issued.AccessToken, issued.AccessTokenExpiresAt, UserResponse.From(user)));
    }

    private static async Task<IResult> Logout(TokenService tokens, HttpContext http, CancellationToken ct)
    {
        if (http.Request.Cookies.TryGetValue(RefreshCookie, out var raw) && !string.IsNullOrEmpty(raw))
        {
            await tokens.RevokeAsync(raw, ct);
        }
        ClearRefreshCookie(http);
        return Results.NoContent();
    }

    private static async Task<IResult> Me(HttpContext http, IdentityDb db, CancellationToken ct)
    {
        var id = http.User.UserId();
        var user = await db.Users.AsNoTracking().SingleOrDefaultAsync(u => u.Id == id, ct)
            ?? throw AppException.NotFound("user_not_found", "Account not found.");
        return Results.Ok(UserResponse.From(user));
    }

    private static void SetRefreshCookie(HttpContext http, IssuedTokens issued) =>
        http.Response.Cookies.Append(RefreshCookie, issued.RefreshToken, CookieOptions(http, issued.RefreshTokenExpiresAt));

    private static void ClearRefreshCookie(HttpContext http) =>
        http.Response.Cookies.Delete(RefreshCookie, CookieOptions(http, null));

    // HttpOnly: unreadable by JS. SameSite=Strict + path-scoped: only sent to
    // /api/auth on same-site requests. Secure whenever the request is HTTPS
    // (ALB forwards X-Forwarded-Proto), so local http still works.
    private static CookieOptions CookieOptions(HttpContext http, DateTimeOffset? expires) => new()
    {
        HttpOnly = true,
        Secure = http.Request.IsHttps,
        SameSite = SameSiteMode.Strict,
        Path = CookiePath,
        Expires = expires,
        IsEssential = true,
    };
}
