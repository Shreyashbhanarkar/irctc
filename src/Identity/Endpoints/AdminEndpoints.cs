using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using RailBook.BuildingBlocks.Auth;
using RailBook.BuildingBlocks.Errors;
using RailBook.Identity.Data;

namespace RailBook.Identity.Endpoints;

public sealed record AdminUser(Guid Id, string FullName, string Email, string Mobile, string Role, bool Locked, DateTimeOffset CreatedAt, DateTimeOffset? LastLoginAt);

public sealed record SetRoleRequest(string Role);

public static class AdminEndpoints
{
    public static IEndpointRouteBuilder MapAdminEndpoints(this IEndpointRouteBuilder app)
    {
        var admin = app.MapGroup("/api/admin/users").WithTags("Admin").RequireAuthorization(RailBookPolicies.Admin);
        admin.MapGet("/", List);
        admin.MapPut("/{id:guid}/role", SetRole);
        admin.MapPost("/{id:guid}/unlock", Unlock);
        return app;
    }

    private static async Task<IResult> List(IdentityDb db, TimeProvider clock, string? q, string? role, int? page, int? size, CancellationToken ct)
    {
        var (skip, take) = RailBookPolicies.Page(page, size);
        var now = clock.GetUtcNow();
        var query = db.Users.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(role))
        {
            query = query.Where(u => u.Role == role);
        }
        if (!string.IsNullOrWhiteSpace(q))
        {
            var term = q.Trim();
            query = query.Where(u => EF.Functions.ILike(u.Email, $"%{term}%") || EF.Functions.ILike(u.FullName, $"%{term}%") || u.Mobile == term);
        }

        var total = await query.CountAsync(ct);
        var items = await query.OrderByDescending(u => u.CreatedAt).Skip(skip).Take(take)
            .Select(u => new AdminUser(u.Id, u.FullName, u.Email, u.Mobile, u.Role, u.LockoutEndsAt != null && u.LockoutEndsAt > now, u.CreatedAt, u.LastLoginAt))
            .ToListAsync(ct);
        var admins = await db.Users.CountAsync(u => u.Role == Roles.Admin, ct);
        return Results.Ok(new { total, admins, items });
    }

    private static async Task<IResult> SetRole(Guid id, SetRoleRequest request, IdentityDb db, HttpContext http, CancellationToken ct)
    {
        if (request.Role is not (Roles.User or Roles.Admin))
        {
            throw AppException.Validation("invalid_role", "Role must be 'user' or 'admin'.");
        }
        if (id == http.User.UserId() && request.Role != Roles.Admin)
        {
            throw AppException.Conflict("self_demotion", "You can't remove your own admin access.");
        }
        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == id, ct)
            ?? throw AppException.NotFound("user_not_found", "No such user.");
        user.Role = request.Role;
        await db.SaveChangesAsync(ct);
        return Results.Ok(new { user.Id, user.Role });
    }

    private static async Task<IResult> Unlock(Guid id, IdentityDb db, CancellationToken ct)
    {
        var updated = await db.Users.Where(u => u.Id == id)
            .ExecuteUpdateAsync(s => s.SetProperty(u => u.FailedLoginCount, 0).SetProperty(u => u.LockoutEndsAt, (DateTimeOffset?)null), ct);
        return updated == 1 ? Results.NoContent() : throw AppException.NotFound("user_not_found", "No such user.");
    }
}

public sealed class AdminBootstrapOptions
{
    public const string Section = "Admin";

    public string Email { get; set; } = "";
    public string Password { get; set; } = "";
    public string FullName { get; set; } = "RailBook Admin";

    /// <summary>Placeholder mobile for a created admin; must stay unique among users.</summary>
    public string Mobile { get; set; } = "9000000000";
}

/// <summary>
/// Makes sure the configured account exists and is an admin, so a fresh
/// environment has a way into the admin panel. An existing account keeps its
/// password; only its role changes. Does nothing when no email is configured.
/// </summary>
public sealed partial class AdminBootstrap(IServiceScopeFactory scopes, IOptions<AdminBootstrapOptions> options, TimeProvider clock, ILogger<AdminBootstrap> logger) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        var config = options.Value;
        if (string.IsNullOrWhiteSpace(config.Email))
        {
            return;
        }

        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<IdentityDb>();
        var email = User.NormalizeEmail(config.Email);
        var user = await db.Users.FirstOrDefaultAsync(u => u.Email == email, cancellationToken);
        if (user is null)
        {
            if (config.Password.Length < 8)
            {
                LogNoPassword(logger, email);
                return;
            }
            user = new User { FullName = config.FullName, Email = email, Mobile = config.Mobile, CreatedAt = clock.GetUtcNow() };
            user.PasswordHash = scope.ServiceProvider.GetRequiredService<IPasswordHasher<User>>().HashPassword(user, config.Password);
            db.Users.Add(user);
        }
        user.Role = Roles.Admin;
        await db.SaveChangesAsync(cancellationToken);
        LogReady(logger, email);
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    [LoggerMessage(Level = LogLevel.Information, Message = "Admin account ready: {Email}")]
    private static partial void LogReady(ILogger logger, string email);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Admin {Email} doesn't exist and Admin:Password is shorter than 8 characters; not created")]
    private static partial void LogNoPassword(ILogger logger, string email);
}
