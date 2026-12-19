using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Identity;
using Microsoft.IdentityModel.Tokens;
using RailBook.BuildingBlocks;
using RailBook.BuildingBlocks.Auth;
using RailBook.BuildingBlocks.Persistence;
using RailBook.Identity.Data;
using RailBook.Identity.Endpoints;
using RailBook.Identity.Tokens;

var builder = WebApplication.CreateBuilder(args);
var migrating = MigrationCommand.IsRequested(args);

builder.AddServiceDefaults("identity");
builder.AddServiceDatabase<IdentityDb>(IdentityDb.Schema);
builder.AddRailBookAuthentication();
builder.Services.AddValidation();

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.Configure<JwtTokenOptions>(builder.Configuration.GetSection(JwtTokenOptions.Section));
builder.Services.Configure<LoginLockoutOptions>(builder.Configuration.GetSection(LoginLockoutOptions.Section));
builder.Services.AddScoped<TokenService>();

// PBKDF2-HMAC-SHA512, 210k iterations (OWASP 2023+ guidance). Hashes are
// versioned, so raising this later transparently rehashes on next login.
builder.Services.Configure<PasswordHasherOptions>(o => o.IterationCount = 210_000);
builder.Services.AddSingleton<IPasswordHasher<User>, PasswordHasher<User>>();

builder.Services.AddSingleton<SigningKeyStore>();
if (!migrating)
{
    builder.Services.AddHostedService(sp => sp.GetRequiredService<SigningKeyStore>());
    builder.Services.Configure<AdminBootstrapOptions>(builder.Configuration.GetSection(AdminBootstrapOptions.Section));
    builder.Services.AddHostedService<AdminBootstrap>();
    builder.Services.Configure<DemoAccountsOptions>(builder.Configuration.GetSection(DemoAccountsOptions.Section));
    builder.Services.AddHostedService<DemoAccountsBootstrap>();
}

// Identity validates its own tokens straight from the in-memory key store,
// and checks lifetimes against the same clock it uses to issue them.
builder.Services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
    .Configure<SigningKeyStore, TimeProvider>((jwt, store, clock) =>
    {
        var tvp = jwt.TokenValidationParameters;
        tvp.IssuerSigningKeyResolver = (_, _, kid, _) =>
            store.ValidationKeys.Where(k => kid is null || k.KeyId == kid).Cast<SecurityKey>();
        tvp.LifetimeValidator = (notBefore, expires, _, p) =>
        {
            var now = clock.GetUtcNow().UtcDateTime;
            return (notBefore is null || notBefore <= now + p.ClockSkew)
                && expires is not null && expires > now - p.ClockSkew;
        };
    });

var app = builder.Build();

if (migrating)
{
    return await MigrationCommand.RunAsync(app, args);
}

app.UseServiceDefaults();
app.UseAuthentication();
app.UseAuthorization();

app.MapDefaultEndpoints();
app.MapWellKnownEndpoints();
app.MapAuthEndpoints();
app.MapAdminEndpoints();

await app.RunAsync();
return 0;

public partial class Program;
