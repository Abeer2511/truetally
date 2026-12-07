using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Shouldly;
using TrueTally.Api.Auth;
using TrueTally.Api.Hosting;
using TrueTally.Api.Tests.Logging;
using TrueTally.Api.Tests.TestSupport;
using TrueTally.Core;
using TrueTally.Data;
using TrueTally.Security;

namespace TrueTally.Api.Tests.Auth;

public sealed class SessionUnlockTests
{
    [Fact]
    public async Task Protected_api_paths_return_401_locked_without_cookie()
    {
        await using var harness = await ApiTestHostHarness.StartAsync();

        using var sessionResponse = await harness.Client.GetAsync("/api/session");
        sessionResponse.StatusCode.ShouldBe(HttpStatusCode.OK);
        var sessionState = await sessionResponse.Content.ReadFromJsonAsync<SessionStateResponse>();
        sessionState.ShouldNotBeNull();
        sessionState.Unlocked.ShouldBeFalse();
        sessionState.IdleExpiresAt.ShouldBeNull();
        sessionState.LockedOutUntil.ShouldBeNull();

        foreach (var path in new[] { "/api/accounts", "/api/settings", "/api/does-not-exist" })
        {
            using var response = await harness.Client.GetAsync(path);
            response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
            response.Headers.CacheControl?.NoStore.ShouldBeTrue();
            response.Content.Headers.ContentType?.MediaType.ShouldBe("application/problem+json");

            using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            doc.RootElement.GetProperty("code").GetString().ShouldBe("locked");
            doc.RootElement.GetProperty("status").GetInt32().ShouldBe(401);
        }

        LogScan.AssertClean(harness.LogSink);
    }

    [Fact]
    public async Task Unlock_sets_hardened_cookie_and_lock_clears_it()
    {
        var clock = new FakeTimeProvider();
        await using var harness = await ApiTestHostHarness.StartAsync(
            timeProvider: clock,
            configureEndpoints: endpoints =>
            {
                endpoints.MapGet("/api/test-protected", static () => Results.Ok(new { ok = true }));
            });

        using var unlockResponse = await harness.Client.PostAsJsonAsync("/api/session/unlock", new { passphrase = "dev" });
        unlockResponse.StatusCode.ShouldBe(HttpStatusCode.NoContent);

        var setCookieHeaders = unlockResponse.Headers.GetValues("Set-Cookie").ToArray();
        setCookieHeaders.Length.ShouldBe(1);
        var setCookie = setCookieHeaders[0];
        setCookie.ShouldContain("tt_session=");
        setCookie.ShouldContain("httponly", Case.Insensitive);
        setCookie.ShouldContain("samesite=strict", Case.Insensitive);
        setCookie.ShouldContain("path=/", Case.Insensitive);
        setCookie.ShouldNotContain("expires=", Case.Insensitive);
        setCookie.ShouldNotContain("max-age=", Case.Insensitive);

        var cookies = harness.Cookies.GetCookies(harness.Address);
        var sessionCookie = cookies["tt_session"];
        sessionCookie.ShouldNotBeNull();
        sessionCookie.HttpOnly.ShouldBeTrue();
        sessionCookie.Expires.ShouldBe(DateTime.MinValue);

        using var protectedResponse = await harness.Client.GetAsync("/api/test-protected");
        protectedResponse.StatusCode.ShouldBe(HttpStatusCode.OK);

        using var stateResponse = await harness.Client.GetAsync("/api/session");
        var state = await stateResponse.Content.ReadFromJsonAsync<SessionStateResponse>();
        state.ShouldNotBeNull();
        state.Unlocked.ShouldBeTrue();
        state.IdleExpiresAt.ShouldBe(clock.GetUtcNow().AddMinutes(30));

        using var lockResponse = await harness.Client.PostAsync("/api/session/lock", content: null);
        lockResponse.StatusCode.ShouldBe(HttpStatusCode.NoContent);

        using var postLockResponse = await harness.Client.GetAsync("/api/test-protected");
        postLockResponse.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);

        using var postLockStateResponse = await harness.Client.GetAsync("/api/session");
        var lockedState = await postLockStateResponse.Content.ReadFromJsonAsync<SessionStateResponse>();
        lockedState.ShouldNotBeNull();
        lockedState.Unlocked.ShouldBeFalse();
        lockedState.IdleExpiresAt.ShouldBeNull();

        LogScan.AssertClean(harness.LogSink);
    }

    [Fact]
    public async Task Sliding_idle_expiry_with_fake_clock_extends_on_activity_and_expires_when_idle()
    {
        var clock = new FakeTimeProvider();
        await using var harness = await ApiTestHostHarness.StartAsync(
            timeProvider: clock,
            configureEndpoints: endpoints =>
            {
                endpoints.MapGet("/api/test-protected", static () => Results.Ok(new { ok = true }));
            });

        await harness.UnlockAsync();

        // Advance 25 minutes and hit a protected endpoint: timer slides by another 30 minutes.
        clock.Advance(TimeSpan.FromMinutes(25));
        (await harness.Client.GetAsync("/api/test-protected")).StatusCode.ShouldBe(HttpStatusCode.OK);

        // 10 more minutes (35 total since unlock, 10 since last activity): still unlocked.
        clock.Advance(TimeSpan.FromMinutes(10));
        (await harness.Client.GetAsync("/api/test-protected")).StatusCode.ShouldBe(HttpStatusCode.OK);

        // Checking /api/session does NOT extend idle timer; after 29 minutes still valid, at 30 minutes expired.
        clock.Advance(TimeSpan.FromMinutes(29));
        var stillActiveState = await (await harness.Client.GetAsync("/api/session")).Content.ReadFromJsonAsync<SessionStateResponse>();
        stillActiveState!.Unlocked.ShouldBeTrue();

        clock.Advance(TimeSpan.FromMinutes(1));
        var expiredState = await (await harness.Client.GetAsync("/api/session")).Content.ReadFromJsonAsync<SessionStateResponse>();
        expiredState!.Unlocked.ShouldBeFalse();
        expiredState.IdleExpiresAt.ShouldBeNull();

        using var afterExpiryResponse = await harness.Client.GetAsync("/api/test-protected");
        afterExpiryResponse.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        using var doc = JsonDocument.Parse(await afterExpiryResponse.Content.ReadAsStringAsync());
        doc.RootElement.GetProperty("code").GetString().ShouldBe("locked");

        LogScan.AssertClean(harness.LogSink);
    }

    [Fact]
    public async Task Idle_timeout_setting_from_database_controls_session_expiry()
    {
        var dbName = $"tt_test_{Guid.NewGuid():N}";
        var connectionString = LocalDbGuard.BuildLocalDbConnectionString(dbName);
        await using var dbOwner = new TemporaryLocalDbDatabase(connectionString);
        await dbOwner.InitializeAsync();

        await using (var db = dbOwner.CreateContext())
        {
            var setting = await db.Settings.SingleAsync(s => s.Key == "session.idle_minutes");
            setting.ValueJson = "10";
            await db.SaveChangesAsync();
        }

        var clock = new FakeTimeProvider();
        await using var harness = await ApiTestHostHarness.StartAsync(
            connectionString: connectionString,
            timeProvider: clock,
            configureEndpoints: endpoints =>
            {
                endpoints.MapGet("/api/test-protected", static () => Results.Ok(new { ok = true }));
            });

        await harness.UnlockAsync();

        clock.Advance(TimeSpan.FromMinutes(9));
        (await harness.Client.GetAsync("/api/test-protected")).StatusCode.ShouldBe(HttpStatusCode.OK);

        clock.Advance(TimeSpan.FromMinutes(10));
        (await harness.Client.GetAsync("/api/test-protected")).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);

        LogScan.AssertClean(harness.LogSink);
    }

    [Fact]
    public async Task Five_wrong_attempts_lock_unlocking_for_five_minutes()
    {
        var clock = new FakeTimeProvider();
        await using var harness = await ApiTestHostHarness.StartAsync(timeProvider: clock);
        const string wrong = "not-right-passphrase";

        for (var i = 0; i < 4; i++)
        {
            using var attempt = await harness.Client.PostAsJsonAsync("/api/session/unlock", new { passphrase = wrong });
            attempt.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
            using var doc = JsonDocument.Parse(await attempt.Content.ReadAsStringAsync());
            doc.RootElement.GetProperty("code").GetString().ShouldBe("wrong_passphrase");
        }

        using var fifthAttempt = await harness.Client.PostAsJsonAsync("/api/session/unlock", new { passphrase = wrong });
        fifthAttempt.StatusCode.ShouldBe(HttpStatusCode.TooManyRequests);
        using (var doc = JsonDocument.Parse(await fifthAttempt.Content.ReadAsStringAsync()))
        {
            doc.RootElement.GetProperty("code").GetString().ShouldBe("too_many_attempts");
        }

        var lockedState = await (await harness.Client.GetAsync("/api/session")).Content.ReadFromJsonAsync<SessionStateResponse>();
        lockedState.ShouldNotBeNull();
        lockedState.LockedOutUntil.ShouldBe(clock.GetUtcNow().AddMinutes(5));

        // Even the right passphrase is rejected during the 5-minute lockout.
        clock.Advance(TimeSpan.FromMinutes(4));
        using var duringLockout = await harness.Client.PostAsJsonAsync("/api/session/unlock", new { passphrase = "dev" });
        duringLockout.StatusCode.ShouldBe(HttpStatusCode.TooManyRequests);

        // Once 5 minutes elapse, unlocking succeeds again.
        clock.Advance(TimeSpan.FromMinutes(1));
        await harness.UnlockAsync();

        harness.LogSink.Entries.ShouldContain(e => e.EventCode == LogEvents.AuthLockedOut);
        harness.LogSink.Entries.ShouldContain(e => e.EventCode == LogEvents.AuthUnlockFailed);
        harness.LogSink.Entries.ShouldContain(e => e.EventCode == LogEvents.AuthUnlocked);
        LogScan.AssertClean(harness.LogSink, [wrong]);
    }

    [Fact]
    public async Task Set_passphrase_task_writes_pbkdf2_hash_without_echo_and_unlock_uses_it()
    {
        const string secretPassphrase = "correct horse battery staple test";
        var tempRoot = Path.Combine(Path.GetTempPath(), "truetally_set_passphrase", Guid.NewGuid().ToString("N"));
        var dataDir = Path.Combine(tempRoot, "data");
        var logDir = Path.Combine(tempRoot, "logs");

        try
        {
            var sink = new CapturingLogSink();
            var prompt = new QueuedConsolePrompt(secretPassphrase, secretPassphrase);

            var exitCode = await TrueTallyApiHost.RunAsync(
                ["--task", "set-passphrase", $"--TrueTally:DataDirectory={dataDir}", $"--TrueTally:LogDirectory={logDir}"],
                new TrueTallyHostOptions
                {
                    AdditionalLogSink = sink,
                    EnvironmentName = Environments.Development,
                    ConsolePrompt = prompt,
                });

            exitCode.ShouldBe(0);

            var unlockJsonPath = Path.Combine(dataDir, "keys", UnlockPassphraseStore.UnlockFileName);
            File.Exists(unlockJsonPath).ShouldBeTrue();

            var rawJson = await File.ReadAllTextAsync(unlockJsonPath);
            rawJson.ShouldNotContain(secretPassphrase);

            var stored = JsonSerializer.Deserialize<UnlockHashDocument>(rawJson);
            stored.ShouldNotBeNull();
            stored.Algorithm.ShouldBe("PBKDF2-SHA256");
            stored.Iterations.ShouldBe(600_000);
            Convert.FromBase64String(stored.SaltBase64).Length.ShouldBe(16);
            Convert.FromBase64String(stored.HashBase64).Length.ShouldBe(32);

            await using var harness = await ApiTestHostHarness.StartAsync(existingTempRoot: tempRoot);

            using var oldDevFail = await harness.Client.PostAsJsonAsync("/api/session/unlock", new { passphrase = "dev" });
            oldDevFail.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);

            await harness.UnlockAsync(secretPassphrase);
            LogScan.AssertClean(sink, [secretPassphrase]);
            LogScan.AssertClean(harness.LogSink, [secretPassphrase]);
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }

    [Fact]
    public async Task Set_passphrase_task_rejects_mismatched_and_empty_inputs()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), "truetally_set_pass_fail", Guid.NewGuid().ToString("N"));
        var dataDir = Path.Combine(tempRoot, "data");
        var logDir = Path.Combine(tempRoot, "logs");

        try
        {
            var mismatchCode = await TrueTallyApiHost.RunAsync(
                ["--task", "set-passphrase", $"--TrueTally:DataDirectory={dataDir}", $"--TrueTally:LogDirectory={logDir}"],
                new TrueTallyHostOptions
                {
                    AdditionalLogSink = new CapturingLogSink(),
                    EnvironmentName = Environments.Development,
                    ConsolePrompt = new QueuedConsolePrompt("first-value", "second-value"),
                });
            mismatchCode.ShouldNotBe(0);

            var emptyCode = await TrueTallyApiHost.RunAsync(
                ["--task", "set-passphrase", $"--TrueTally:DataDirectory={dataDir}", $"--TrueTally:LogDirectory={logDir}"],
                new TrueTallyHostOptions
                {
                    AdditionalLogSink = new CapturingLogSink(),
                    EnvironmentName = Environments.Development,
                    ConsolePrompt = new QueuedConsolePrompt(string.Empty),
                });
            emptyCode.ShouldNotBe(0);

            File.Exists(Path.Combine(dataDir, "keys", UnlockPassphraseStore.UnlockFileName)).ShouldBeFalse();
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }

    private sealed class QueuedConsolePrompt(params string[] responses) : IConsolePrompt
    {
        private readonly Queue<string> _queue = new(responses);

        public ValueTask<string> ReadSecretAsync(string prompt, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(_queue.Dequeue());
    }
}
