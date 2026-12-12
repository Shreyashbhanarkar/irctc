using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using RailBook.Identity.Data;

namespace RailBook.Identity.Tokens;

/// <summary>
/// Keeps the RSA signing keys in memory, loaded from the database. Every
/// replica reads the same keys, so a token signed by one pod validates on all.
/// Rotates automatically: a new key is created when the current one reaches
/// its sign-until date; old keys keep validating until retired.
/// </summary>
/// <remarks>
/// Production hardening (phase 8): wrap the private key with AWS KMS, or sign
/// with a KMS asymmetric key so the private key never leaves KMS.
/// </remarks>
public sealed partial class SigningKeyStore(
    IServiceScopeFactory scopes,
    IOptions<JwtTokenOptions> options,
    TimeProvider clock,
    ILogger<SigningKeyStore> logger) : BackgroundService
{
    private static readonly TimeSpan RefreshInterval = TimeSpan.FromMinutes(5);

    private volatile KeySet _keys = KeySet.Empty;

    public RsaSecurityKey CurrentSigningKey =>
        _keys.Signing ?? throw new InvalidOperationException("Signing keys are not loaded yet.");

    public IReadOnlyList<RsaSecurityKey> ValidationKeys => _keys.Validation;

    public bool IsReady => _keys.Signing is not null;

    public override async Task StartAsync(CancellationToken cancellationToken)
    {
        // Load before the app starts serving, retrying while the DB comes up.
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                await RefreshAsync(cancellationToken);
                break;
            }
            catch (Exception ex) when (attempt < 10 && ex is not OperationCanceledException)
            {
                LogRetry(logger, ex, attempt);
                await Task.Delay(TimeSpan.FromSeconds(3), clock, cancellationToken);
            }
        }

        await base.StartAsync(cancellationToken);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(RefreshInterval, clock);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await RefreshAsync(stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LogRefreshFailed(logger, ex);
            }
        }
    }

    public async Task RefreshAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<IdentityDb>();
        var now = clock.GetUtcNow();

        var keys = await db.SigningKeys.AsNoTracking()
            .Where(k => k.RetireAt > now)
            .OrderByDescending(k => k.CreatedAt)
            .ToListAsync(cancellationToken);

        if (!keys.Any(k => k.SignUntil > now))
        {
            var created = CreateKey(now);
            db.SigningKeys.Add(created);
            await db.SaveChangesAsync(cancellationToken);
            LogKeyCreated(logger, created.Id);
            keys.Insert(0, created);
        }

        var validation = keys.Select(ToSecurityKey).ToList();
        var signing = validation[keys.FindIndex(k => k.SignUntil > now)];
        _keys = new KeySet(signing, validation);
    }

    private SigningKey CreateKey(DateTimeOffset now)
    {
        using var rsa = RSA.Create(2048);
        var rotation = TimeSpan.FromDays(options.Value.SigningKeyRotationDays);
        return new SigningKey
        {
            Id = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(8)),
            PrivateKeyPkcs8 = rsa.ExportPkcs8PrivateKey(),
            CreatedAt = now,
            SignUntil = now + rotation,
            // Keep validating for one more rotation period plus max token lifetime.
            RetireAt = now + rotation + rotation + TimeSpan.FromMinutes(options.Value.AccessTokenMinutes),
        };
    }

    private static RsaSecurityKey ToSecurityKey(SigningKey key)
    {
        var rsa = RSA.Create();
        rsa.ImportPkcs8PrivateKey(key.PrivateKeyPkcs8, out _);
        return new RsaSecurityKey(rsa) { KeyId = key.Id };
    }

    private sealed record KeySet(RsaSecurityKey? Signing, IReadOnlyList<RsaSecurityKey> Validation)
    {
        public static readonly KeySet Empty = new(null, []);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Signing keys not loaded (attempt {Attempt}), retrying")]
    private static partial void LogRetry(ILogger logger, Exception exception, int attempt);

    [LoggerMessage(Level = LogLevel.Error, Message = "Refreshing signing keys failed; keeping current keys")]
    private static partial void LogRefreshFailed(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Information, Message = "Created signing key {KeyId}")]
    private static partial void LogKeyCreated(ILogger logger, string keyId);
}
