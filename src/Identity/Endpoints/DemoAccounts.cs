using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using RailBook.Identity.Data;

namespace RailBook.Identity.Endpoints;

public sealed class DemoAccountsOptions
{
    public const string Section = "Demo";

    /// <summary>Off by default. Turned on for local and dev so reviewers can sign in without registering.</summary>
    public bool Enabled { get; set; }

    public string Password { get; set; } = "Demo@2026";

    public IList<DemoAccount> Accounts { get; } =
    [
        new("admin@railbook.demo", "Neha Kapoor (Admin)", "9000000101", Roles.Admin),
        new("traveller@railbook.demo", "Asha Verma", "9000000102", Roles.User),
        new("family@railbook.demo", "Rahul Mehta", "9000000103", Roles.User),
        new("tester@railbook.demo", "QA Tester", "9000000104", Roles.User),
    ];
}

public sealed record DemoAccount(string Email, string FullName, string Mobile, string Role);

/// <summary>
/// Creates the demo accounts listed in <see cref="DemoAccountsOptions"/> and resets their
/// password and role on every start, so a shared demo login always works.
/// </summary>
public sealed partial class DemoAccountsBootstrap(IServiceScopeFactory scopes, IOptions<DemoAccountsOptions> options, TimeProvider clock, ILogger<DemoAccountsBootstrap> logger) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        var config = options.Value;
        if (!config.Enabled)
        {
            return;
        }

        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<IdentityDb>();
        var hasher = scope.ServiceProvider.GetRequiredService<IPasswordHasher<User>>();
        foreach (var account in config.Accounts)
        {
            var email = User.NormalizeEmail(account.Email);
            var user = await db.Users.FirstOrDefaultAsync(u => u.Email == email, cancellationToken);
            if (user is null)
            {
                if (await db.Users.AnyAsync(u => u.Mobile == account.Mobile, cancellationToken))
                {
                    continue;
                }
                user = new User { FullName = account.FullName, Email = email, Mobile = account.Mobile, CreatedAt = clock.GetUtcNow() };
                db.Users.Add(user);
            }
            user.Role = account.Role;
            user.PasswordHash = hasher.HashPassword(user, config.Password);
            user.FailedLoginCount = 0;
            user.LockoutEndsAt = null;
        }
        await db.SaveChangesAsync(cancellationToken);
        LogReady(logger, config.Accounts.Count);
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    [LoggerMessage(Level = LogLevel.Information, Message = "Demo accounts ready ({Count})")]
    private static partial void LogReady(ILogger logger, int count);
}
