using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;
using TrueTally.Api.Backups;
using TrueTally.Api.Endpoints;
using TrueTally.Api.Tests.Logging;
using TrueTally.Api.Tests.TestSupport;
using TrueTally.Core;
using TrueTally.Security;

namespace TrueTally.Api.Tests.Health;

public sealed class HealthDiagnosticsAndSchemaGuardTests
{
    [Fact]
    public async Task Health_reports_all_seven_components_and_diagnostic_bundle_caps_logs_at_200_and_passes_scan()
    {
        await using var dbOwner = new TemporaryLocalDbDatabase();
        await dbOwner.InitializeAsync();

        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 7, 10, 0, 0, TimeSpan.Zero));
        await using var harness = await ApiTestHostHarness.StartAsync(
            connectionString: dbOwner.ConnectionString,
            timeProvider: clock);
        await harness.UnlockAsync();

        // Populate a failed job, an account with sensitive name (must never leak in bundle!), and a backup with external marker.
        var jobStore = harness.Services.GetRequiredService<IJobStore>();
        var failedJobId = await jobStore.EnqueueAsync(JobKinds.ParseDocument, 99, clock.GetUtcNow(), CancellationToken.None);
        await jobStore.MarkFailedAsync(failedJobId, "balance_break", "page 1, row 3", clock.GetUtcNow(), CancellationToken.None);

        const string secretBankName = "Ravi Secret Savings";
        using (var accResp = await harness.Client.PostAsJsonAsync("/api/accounts", new
        {
            kind = "savings",
            name = secretBankName,
            institution = "sbi",
            maskedIdentifier = "6101",
            openingDate = "2026-01-01",
            openingBalance = "5000.00",
        }))
        {
            accResp.StatusCode.ShouldBe(HttpStatusCode.Created);
        }

        var externalDir = Path.Combine(harness.TempRoot, "external");
        Directory.CreateDirectory(externalDir);
        await File.WriteAllTextAsync(Path.Combine(externalDir, BackupService.MarkerFileName), string.Empty);
        await harness.Client.PatchAsJsonAsync("/api/settings", new { externalBackupPath = externalDir });

        var backupService = harness.Services.GetRequiredService<BackupService>();
        var backupResult = await backupService.RunBackupAsync(BackupReasons.Manual);
        backupResult.CopiedToMirror.ShouldBeTrue();
        var scratchName = $"tt_health_restore_{Guid.NewGuid():N}";
        var restoreRes = await backupService.RunRestoreTestAsync(scratchName);
        restoreRes.Matched.ShouldBeTrue();

        // Mirror ran automatically, so backups is ok, while external_drive warns until manual confirmation.
        var preConfirmHealth = await harness.Client.GetFromJsonAsync<HealthDto>("/api/health");
        preConfirmHealth.ShouldNotBeNull();
        preConfirmHealth.Components.Single(c => c.Name == "backups").Status.ShouldBe("ok");
        preConfirmHealth.Components.Single(c => c.Name == "external_drive").Status.ShouldBe("warn");
        preConfirmHealth.LastExternalCopyAt.ShouldBeNull();

        using (var confirmResp = await harness.Client.PatchAsJsonAsync(
            $"/api/backups/{backupResult.BackupRunId}",
            new { copiedToExternal = true }))
        {
            confirmResp.StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        var health = await harness.Client.GetFromJsonAsync<HealthDto>("/api/health");
        health.ShouldNotBeNull();
        health.FailedJobs.ShouldBe(1);
        health.LastBackupAt.ShouldNotBeNull();
        health.LastExternalCopyAt.ShouldNotBeNull();
        health.LastRestoreVerifiedAt.ShouldNotBeNull();
        health.Components.Count.ShouldBe(8);

        health.Components.Single(c => c.Name == "database").Status.ShouldBe("ok");
        health.Components.Single(c => c.Name == "jobs").Status.ShouldBe("warn");
        health.Components.Single(c => c.Name == "backups").Status.ShouldBe("ok");
        health.Components.Single(c => c.Name == "external_drive").Status.ShouldBe("ok");
        health.Components.Single(c => c.Name == "data_key").Status.ShouldBe("ok");
        health.Components.Single(c => c.Name == "disk_space").Status.ShouldBe("ok");
        health.Components.Single(c => c.Name == "restore_test").Status.ShouldBe("ok");
        health.Components.Single(c => c.Name == "openai_key").Status.ShouldBe("warn");

        // At 29 days, external_drive is still ok; past 30 days without a new external copy, it turns warn.
        clock.Advance(TimeSpan.FromDays(29));
        await harness.UnlockAsync();
        var stillFreshHealth = await harness.Client.GetFromJsonAsync<HealthDto>("/api/health");
        stillFreshHealth!.Components.Single(c => c.Name == "external_drive").Status.ShouldBe("ok");

        clock.Advance(TimeSpan.FromDays(2));
        await harness.UnlockAsync();
        var staleHealth = await harness.Client.GetFromJsonAsync<HealthDto>("/api/health");
        staleHealth!.Components.Single(c => c.Name == "external_drive").Status.ShouldBe("warn");

        // Emit > 200 safe log lines to test trailing 200 line cap.
        var logger = harness.Services.GetRequiredService<Serilog.ILogger>();
        for (var i = 0; i < 210; i++)
        {
            logger.Information("Event {EventCode} seq {Sequence}", LogEvents.JobStarted, i);
        }

        using var bundleResponse = await harness.Client.GetAsync("/api/diagnostics/bundle");
        bundleResponse.StatusCode.ShouldBe(HttpStatusCode.OK);
        var bundleJson = await bundleResponse.Content.ReadAsStringAsync();

        var bundle = JsonSerializer.Deserialize<DiagnosticBundleDto>(bundleJson);
        bundle.ShouldNotBeNull();
        bundle.TableCounts["accounts"].ShouldBe(4);
        bundle.Jobs.ShouldContain(j => j.Id == failedJobId && j.ErrorCode == "balance_break");
        bundle.LogLines.Count.ShouldBe(200);

        // Diagnostic bundle JSON & all logLines must contain zero PII or account names and pass LogScan.
        bundleJson.ShouldNotContain(secretBankName);
        bundleJson.ShouldNotContain("5000.00");
        LogScan.AssertClean(bundle.LogLines, [secretBankName, "5000.00"]);
        LogScan.AssertClean([bundleJson], [secretBankName, "5000.00"]);
    }

    [Fact]
    public async Task Schema_guard_serves_session_and_health_and_returns_503_schema_behind_for_other_endpoints()
    {
        await using var dbOwner = new TemporaryLocalDbDatabase();
        string stage1Migration;
        string latestMigration;

        await using (var db = dbOwner.CreateContext())
        {
            var all = db.Database.GetMigrations().ToList();
            all.Count.ShouldBeGreaterThanOrEqualTo(2);
            stage1Migration = all[^2];
            latestMigration = all[^1];
        }

        // Apply only up to Stage1Schema, leaving LedgerTriggers unapplied so DB schema is behind.
        await dbOwner.InitializeAsync(stage1Migration);

        await using var harness = await ApiTestHostHarness.StartAsync(connectionString: dbOwner.ConnectionString);

        // /api/health/live and /api/session* keep working
        using var live = await harness.Client.GetAsync("/api/health/live");
        live.StatusCode.ShouldBe(HttpStatusCode.OK);

        // Without cookie, protected paths still return 401 locked
        using var lockedAccounts = await harness.Client.GetAsync("/api/accounts");
        lockedAccounts.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);

        await harness.UnlockAsync();

        // /api/health works and reports "Database schema behind: run migration <latest>"
        var health = await harness.Client.GetFromJsonAsync<HealthDto>("/api/health");
        health.ShouldNotBeNull();
        var dbHealth = health.Components.Single(c => c.Name == "database");
        dbHealth.Status.ShouldBe("down");
        dbHealth.Message.ShouldContain($"Database schema behind: run migration {latestMigration}");

        // Every other /api endpoint returns 503 with code schema_behind and Cache-Control: no-store
        foreach (var path in new[] { "/api/accounts", "/api/settings", "/api/jobs", "/api/backups", "/api/diagnostics/bundle" })
        {
            using var resp = await harness.Client.GetAsync(path);
            resp.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
            resp.Headers.CacheControl?.NoStore.ShouldBeTrue();
            resp.Content.Headers.ContentType?.MediaType.ShouldBe("application/problem+json");

            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
            doc.RootElement.GetProperty("code").GetString().ShouldBe("schema_behind");
        }

        harness.LogSink.Entries.ShouldContain(e => e.EventCode == LogEvents.HostSchemaBehind);
        LogScan.AssertClean(harness.LogSink);
    }

    [Fact]
    public async Task Schema_guard_pauses_background_workers_when_jobs_table_is_missing_and_keeps_health_available()
    {
        await using var dbOwner = new TemporaryLocalDbDatabase();
        await dbOwner.InitializeEmptyDatabaseWithoutMigrationsAsync();

        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 7, 21, 5, 0, TimeSpan.Zero));
        await using var harness = await ApiTestHostHarness.StartAsync(
            connectionString: dbOwner.ConnectionString,
            timeProvider: clock,
            runBackgroundWorkers: true);

        // Let JobRunner and BackupScheduler tick while the jobs/backup_runs tables do not exist.
        await Task.Delay(150);
        clock.Advance(TimeSpan.FromMinutes(2));
        await Task.Delay(150);

        using var live = await harness.Client.GetAsync("/api/health/live");
        live.StatusCode.ShouldBe(HttpStatusCode.OK);

        await harness.UnlockAsync();

        var health = await harness.Client.GetFromJsonAsync<HealthDto>("/api/health");
        health.ShouldNotBeNull();
        health.Components.Single(c => c.Name == "database").Status.ShouldBe("down");
        health.Components.Single(c => c.Name == "database").Message.ShouldContain("Database schema behind: run migration");
        health.Components.Single(c => c.Name == "jobs").Status.ShouldBe("warn");
        health.Components.Single(c => c.Name == "backups").Status.ShouldBe("warn");

        using var accounts = await harness.Client.GetAsync("/api/accounts");
        accounts.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);

        harness.LogSink.Entries.ShouldContain(e => e.EventCode == LogEvents.HostSchemaBehind);
        harness.LogSink.Entries.ShouldNotContain(e => e.EventCode == LogEvents.JobFailed);
        harness.LogSink.Entries.ShouldNotContain(e => e.EventCode == LogEvents.HttpUnhandledError);
        LogScan.AssertClean(harness.LogSink);
    }

    [Fact]
    public async Task Health_reports_data_key_down_when_key_file_is_missing_without_creating_one()
    {
        await using var dbOwner = new TemporaryLocalDbDatabase();
        await dbOwner.InitializeAsync();

        await using var harness = await ApiTestHostHarness.StartAsync(connectionString: dbOwner.ConnectionString);
        await harness.UnlockAsync();

        var keyPath = Path.Combine(harness.DataDirectory, "keys", DataKeyStore.DataKeyFileName);
        File.Exists(keyPath).ShouldBeTrue();
        File.Delete(keyPath);
        File.Exists(keyPath).ShouldBeFalse();

        var health = await harness.Client.GetFromJsonAsync<HealthDto>("/api/health");
        health.ShouldNotBeNull();

        var dataKey = health.Components.Single(c => c.Name == "data_key");
        dataKey.Status.ShouldBe("down");
        dataKey.Message.ShouldBe("Backup encryption key could not be read.");
        dataKey.Fix.ShouldBe("Recover the key with your recovery key file (runbooks §15).");

        File.Exists(keyPath).ShouldBeFalse();
        LogScan.AssertClean(harness.LogSink);
    }

    [Fact]
    public async Task Health_warns_on_backups_when_mirror_is_configured_without_marker_and_copy_is_skipped()
    {
        await using var dbOwner = new TemporaryLocalDbDatabase();
        await dbOwner.InitializeAsync();

        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 8, 10, 0, 0, TimeSpan.Zero));
        await using var harness = await ApiTestHostHarness.StartAsync(
            connectionString: dbOwner.ConnectionString,
            timeProvider: clock);
        await harness.UnlockAsync();

        var mirrorWithoutMarker = Path.Combine(harness.TempRoot, "mirror_no_marker");
        Directory.CreateDirectory(mirrorWithoutMarker);
        await harness.Client.PatchAsJsonAsync("/api/settings", new { externalBackupPath = mirrorWithoutMarker });

        var backupService = harness.Services.GetRequiredService<BackupService>();
        var result = await backupService.RunBackupAsync(BackupReasons.Manual);
        result.CopiedToMirror.ShouldBeFalse();

        var health = await harness.Client.GetFromJsonAsync<HealthDto>("/api/health");
        health.ShouldNotBeNull();
        var backupsHealth = health.Components.Single(c => c.Name == "backups");
        backupsHealth.Status.ShouldBe("warn");
        backupsHealth.Message.ShouldContain("mirror");

        LogScan.AssertClean(harness.LogSink, [mirrorWithoutMarker]);
    }
}
