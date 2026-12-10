using System.Data.Common;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using TrueTally.Core;
using TrueTally.Data;
using TrueTally.Security;

namespace TrueTally.Api.Auth;

public sealed record SessionStateResponse(
    [property: JsonPropertyName("unlocked")] bool Unlocked,
    [property: JsonPropertyName("idleExpiresAt")] DateTimeOffset? IdleExpiresAt,
    [property: JsonPropertyName("lockedOutUntil")] DateTimeOffset? LockedOutUntil);

public sealed record UnlockAttemptRequest(
    [property: JsonPropertyName("passphrase")] string? Passphrase);

public enum UnlockOutcome
{
    Unlocked,
    WrongPassphrase,
    TooManyAttempts,
}

public sealed record UnlockAttemptResult(
    UnlockOutcome Outcome,
    string? SessionToken,
    DateTimeOffset? IdleExpiresAt,
    DateTimeOffset? LockedOutUntil);

public interface IIdleTimeoutProvider
{
    Task<int> GetIdleMinutesAsync(CancellationToken cancellationToken = default);
}

public sealed class DatabaseIdleTimeoutProvider(
    IServiceProvider serviceProvider) : IIdleTimeoutProvider
{
    public const int DefaultIdleMinutes = 30;
    public const int MinIdleMinutes = 5;
    public const int MaxIdleMinutes = 240;

    private int _cachedMinutes = -1;

    public void InvalidateCache() => Volatile.Write(ref _cachedMinutes, -1);

    public async Task<int> GetIdleMinutesAsync(CancellationToken cancellationToken = default)
    {
        var cached = Volatile.Read(ref _cachedMinutes);
        if (cached > 0)
        {
            return cached;
        }

        var dbFactory = serviceProvider.GetService<IDbContextFactory<TrueTallyDbContext>>();
        if (dbFactory is null
            || serviceProvider.GetService<ISchemaReadiness>() is { IsReady: false })
        {
            return DefaultIdleMinutes;
        }

        try
        {
            await using var db = await dbFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
            var raw = await db.Settings
                .AsNoTracking()
                .Where(static s => s.Key == "session.idle_minutes")
                .Select(static s => s.ValueJson)
                .FirstOrDefaultAsync(cancellationToken)
                .ConfigureAwait(false);

            if (!string.IsNullOrWhiteSpace(raw)
                && JsonSerializer.Deserialize<int?>(raw) is int minutes
                && minutes is >= MinIdleMinutes and <= MaxIdleMinutes)
            {
                Volatile.Write(ref _cachedMinutes, minutes);
                return minutes;
            }
        }
        catch (Exception ex) when (ex is DbException or InvalidOperationException or JsonException)
        {
            return DefaultIdleMinutes;
        }

        return DefaultIdleMinutes;
    }
}

public sealed class SessionService(
    UnlockPassphraseStore passphraseStore,
    IIdleTimeoutProvider idleTimeoutProvider,
    Serilog.ILogger logger,
    IHostEnvironment environment,
    IConfiguration configuration,
    TimeProvider timeProvider)
{
    public const string SessionCookieName = "tt_session";
    public const int MaxFailedAttempts = 5;
    public static readonly TimeSpan LockoutDuration = TimeSpan.FromMinutes(5);

    private readonly Lock _sync = new();
    private readonly Dictionary<string, SessionRecord> _sessions = new(StringComparer.Ordinal);
    private int _failedAttempts;
    private DateTimeOffset? _lockedOutUntil;

    private sealed class SessionRecord(DateTimeOffset expiresAt)
    {
        public DateTimeOffset ExpiresAt { get; set; } = expiresAt;
    }

    public SessionStateResponse GetState(string? token)
    {
        var now = timeProvider.GetUtcNow();
        lock (_sync)
        {
            PruneExpiredStateLocked(now);

            DateTimeOffset? idleExpiresAt = null;
            var unlocked = false;
            if (!string.IsNullOrWhiteSpace(token) && _sessions.TryGetValue(token, out var session))
            {
                unlocked = true;
                idleExpiresAt = session.ExpiresAt;
            }

            return new SessionStateResponse(unlocked, idleExpiresAt, _lockedOutUntil);
        }
    }

    public async Task<UnlockAttemptResult> UnlockAsync(
        string? passphrase,
        CancellationToken cancellationToken = default)
    {
        var verification = await VerifyPassphraseAttemptAsync(passphrase, cancellationToken).ConfigureAwait(false);
        if (verification.Outcome != UnlockOutcome.Unlocked)
        {
            return verification;
        }

        var postCheckNow = timeProvider.GetUtcNow();
        var idleMinutes = await idleTimeoutProvider.GetIdleMinutesAsync(cancellationToken).ConfigureAwait(false);
        var expiresAt = postCheckNow + TimeSpan.FromMinutes(idleMinutes);
        var token = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));

        lock (_sync)
        {
            PruneExpiredStateLocked(postCheckNow);
            if (_lockedOutUntil is { } concurrentLockout)
            {
                return new UnlockAttemptResult(UnlockOutcome.TooManyAttempts, null, null, concurrentLockout);
            }

            _failedAttempts = 0;
            _lockedOutUntil = null;
            _sessions[token] = new SessionRecord(expiresAt);
        }

        logger.Information("Event {EventCode}", LogEvents.AuthUnlocked);
        return new UnlockAttemptResult(UnlockOutcome.Unlocked, token, expiresAt, null);
    }

    public async Task<UnlockAttemptResult> VerifyPassphraseAsync(
        string? passphrase,
        CancellationToken cancellationToken = default)
    {
        var verification = await VerifyPassphraseAttemptAsync(passphrase, cancellationToken).ConfigureAwait(false);
        if (verification.Outcome != UnlockOutcome.Unlocked)
        {
            return verification;
        }

        var postCheckNow = timeProvider.GetUtcNow();
        lock (_sync)
        {
            PruneExpiredStateLocked(postCheckNow);
            if (_lockedOutUntil is { } concurrentLockout)
            {
                return new UnlockAttemptResult(UnlockOutcome.TooManyAttempts, null, null, concurrentLockout);
            }

            _failedAttempts = 0;
            _lockedOutUntil = null;
        }

        return new UnlockAttemptResult(UnlockOutcome.Unlocked, null, null, null);
    }

    private async Task<UnlockAttemptResult> VerifyPassphraseAttemptAsync(
        string? passphrase,
        CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        lock (_sync)
        {
            PruneExpiredStateLocked(now);
            if (_lockedOutUntil is { } until)
            {
                return new UnlockAttemptResult(UnlockOutcome.TooManyAttempts, null, null, until);
            }
        }

        if (environment.IsDevelopment() && !passphraseStore.Exists)
        {
            var devPassphrase = configuration["TrueTally:DevelopmentPassphrase"];
            if (!string.IsNullOrEmpty(devPassphrase))
            {
                await passphraseStore.EnsureInitializedIfMissingAsync(devPassphrase, cancellationToken)
                    .ConfigureAwait(false);
            }
        }

        var isValid = !string.IsNullOrEmpty(passphrase)
            && passphrase.Length <= 200
            && await passphraseStore.VerifyAsync(passphrase, cancellationToken).ConfigureAwait(false);

        var postCheckNow = timeProvider.GetUtcNow();

        if (!isValid)
        {
            lock (_sync)
            {
                PruneExpiredStateLocked(postCheckNow);
                if (_lockedOutUntil is { } alreadyLockedUntil)
                {
                    return new UnlockAttemptResult(UnlockOutcome.TooManyAttempts, null, null, alreadyLockedUntil);
                }

                _failedAttempts++;
                if (_failedAttempts >= MaxFailedAttempts)
                {
                    _failedAttempts = 0;
                    _lockedOutUntil = postCheckNow + LockoutDuration;
                    logger.Warning("Event {EventCode}", LogEvents.AuthLockedOut);
                    return new UnlockAttemptResult(UnlockOutcome.TooManyAttempts, null, null, _lockedOutUntil);
                }

                logger.Warning("Event {EventCode}", LogEvents.AuthUnlockFailed);
                return new UnlockAttemptResult(UnlockOutcome.WrongPassphrase, null, null, null);
            }
        }

        return new UnlockAttemptResult(UnlockOutcome.Unlocked, null, null, null);
    }

    public async Task<bool> ValidateAndRefreshAsync(
        string? token,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return false;
        }

        var now = timeProvider.GetUtcNow();
        lock (_sync)
        {
            PruneExpiredStateLocked(now);
            if (!_sessions.ContainsKey(token))
            {
                return false;
            }
        }

        var idleMinutes = await idleTimeoutProvider.GetIdleMinutesAsync(cancellationToken).ConfigureAwait(false);
        var refreshNow = timeProvider.GetUtcNow();

        lock (_sync)
        {
            PruneExpiredStateLocked(refreshNow);
            if (!_sessions.TryGetValue(token, out var session))
            {
                return false;
            }

            session.ExpiresAt = refreshNow + TimeSpan.FromMinutes(idleMinutes);
            return true;
        }
    }

    public void Lock(string? token)
    {
        var removed = false;
        lock (_sync)
        {
            if (!string.IsNullOrWhiteSpace(token))
            {
                removed = _sessions.Remove(token);
            }
        }

        if (removed)
        {
            logger.Information("Event {EventCode}", LogEvents.AuthLocked);
        }
    }

    public static CookieOptions BuildSessionCookieOptions() => new()
    {
        HttpOnly = true,
        SameSite = SameSiteMode.Strict,
        Path = "/",
        IsEssential = true,
        Secure = false,
        Expires = null,
        MaxAge = null,
    };

    private void PruneExpiredStateLocked(DateTimeOffset now)
    {
        if (_lockedOutUntil is { } until && now >= until)
        {
            _lockedOutUntil = null;
            _failedAttempts = 0;
        }

        List<string>? expired = null;
        foreach (var kvp in _sessions)
        {
            if (now >= kvp.Value.ExpiresAt)
            {
                expired ??= [];
                expired.Add(kvp.Key);
            }
        }

        if (expired is not null)
        {
            foreach (var key in expired)
            {
                _sessions.Remove(key);
            }
        }
    }
}
