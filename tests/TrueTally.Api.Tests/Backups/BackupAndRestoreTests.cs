using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Shouldly;
using TrueTally.Api.Backups;
using TrueTally.Api.Endpoints;
using TrueTally.Api.Hosting;
using TrueTally.Api.Tests.Logging;
using TrueTally.Api.Tests.TestSupport;
using TrueTally.Core;
using TrueTally.Data;
using TrueTally.Data.Backups;
using TrueTally.Jobs;
using TrueTally.Security;

namespace TrueTally.Api.Tests.Backups;

public sealed class BackupAndRestoreTests
{
    [Fact]
    public async Task Backup_encrypts_deletes_plain_bak_copies_with_marker_and_restore_tests_cleanly()
    {
        await using var dbOwner = new TemporaryLocalDbDatabase();
        await dbOwner.InitializeAsync();

        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 7, 10, 0, 0, TimeSpan.Zero));
        await using var harness = await ApiTestHostHarness.StartAsync(
            connectionString: dbOwner.ConnectionString,
            timeProvider: clock);
        await harness.UnlockAsync();

        // Populate a real ledger account + opening balance entry before backing up.
        using var createAcc = await harness.Client.PostAsJsonAsync("/api/accounts", new
        {
            kind = "savings",
            name = "Backup Savings",
            institution = "sbi",
            maskedIdentifier = "1001",
            openingDate = "2026-01-01",
            openingBalance = "12345.67",
        });
        createAcc.StatusCode.ShouldBe(HttpStatusCode.Created);
        var account = await createAcc.Content.ReadFromJsonAsync<AccountDto>();

        // External folder WITHOUT marker file yet -> backup runs, external copy is skipped.
        var externalDir = Path.Combine(harness.TempRoot, "external_drive");
        Directory.CreateDirectory(externalDir);
        using (var patchExt = await harness.Client.PatchAsJsonAsync("/api/settings", new { externalBackupPath = externalDir }))
        {
            patchExt.StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        // Trigger manual backup via POST /api/backups -> executes through JobRunner.
        using var startResponse = await harness.Client.PostAsync("/api/backups", content: null);
        startResponse.StatusCode.ShouldBe(HttpStatusCode.Accepted);
        var jobRef = await startResponse.Content.ReadFromJsonAsync<JobRefDto>();
        jobRef.ShouldNotBeNull();

        var jobRunner = harness.Services.GetRequiredService<JobRunner>();
        (await jobRunner.ProcessNextPendingJobAsync()).ShouldBeTrue();

        var backups = await harness.Client.GetFromJsonAsync<List<BackupRunDto>>("/api/backups");
        backups.ShouldNotBeNull();
        backups.Count.ShouldBe(1);
        backups[0].Reason.ShouldBe(BackupReasons.Manual);
        backups[0].Status.ShouldBe(BackupStatuses.Done);
        backups[0].CopiedToMirror.ShouldBeFalse();
        backups[0].CopiedToExternal.ShouldBeFalse();
        backups[0].ExternalConfirmedAt.ShouldBeNull();
        backups[0].RestoreVerifiedAt.ShouldBeNull();
        backups[0].SizeBytes.ShouldNotBeNull();
        backups[0].SizeBytes!.Value.ShouldBeGreaterThan(0);

        var backupsDir = Path.Combine(harness.DataDirectory, "backups");
        Directory.GetFiles(backupsDir, "*.bak").ShouldBeEmpty();
        var encFiles = Directory.GetFiles(backupsDir, "*.bak.enc");
        encFiles.Length.ShouldBe(1);
        Directory.GetFiles(externalDir, "*.bak.enc").ShouldBeEmpty();

        // Add marker file -> next backup mirrors automatically without marking manual external copy confirmed.
        await File.WriteAllTextAsync(Path.Combine(externalDir, BackupService.MarkerFileName), string.Empty);
        clock.Advance(TimeSpan.FromMinutes(2));

        using var secondStart = await harness.Client.PostAsync("/api/backups", content: null);
        secondStart.StatusCode.ShouldBe(HttpStatusCode.Accepted);
        (await jobRunner.ProcessNextPendingJobAsync()).ShouldBeTrue();

        backups = await harness.Client.GetFromJsonAsync<List<BackupRunDto>>("/api/backups");
        backups!.Count.ShouldBe(2);
        backups[0].CopiedToMirror.ShouldBeTrue();
        backups[0].CopiedToExternal.ShouldBeFalse();
        backups[0].ExternalConfirmedAt.ShouldBeNull();
        Directory.GetFiles(externalDir, "*.bak.enc").Length.ShouldBe(1);
        Directory.Exists(Path.Combine(externalDir, "documents")).ShouldBeFalse();

        // Run restore-test via BackupService -> restores into scratch DB, checks counts & sums, drops scratch DB.
        clock.Advance(TimeSpan.FromMinutes(5));
        var scratchName = $"tt_restore_test_{Guid.NewGuid():N}";
        var backupService = harness.Services.GetRequiredService<BackupService>();
        var restoreResult = await backupService.RunRestoreTestAsync(scratchName);

        restoreResult.Matched.ShouldBeTrue(restoreResult.MismatchReason);
        restoreResult.AccountPostingSums[account!.Id].ShouldBe(12345.67m);
        restoreResult.TableRowCounts["accounts"].ShouldBe(4); // 3 clearing + 1 created
        restoreResult.TableRowCounts["backup_runs"].ShouldBe(2);

        Directory.GetFiles(backupsDir, "*.bak").ShouldBeEmpty();

        // Scratch DB MUST have been dropped cleanly.
        var masterCsb = new SqlConnectionStringBuilder(dbOwner.ConnectionString) { InitialCatalog = "master" };
        await using (var masterConn = new SqlConnection(masterCsb.ConnectionString))
        {
            await masterConn.OpenAsync();
            await using var cmd = masterConn.CreateCommand();
            cmd.CommandText = "SELECT DB_ID(@name);";
            cmd.Parameters.AddWithValue("@name", scratchName);
            var dbIdObj = await cmd.ExecuteScalarAsync();
            dbIdObj.ShouldBe(DBNull.Value);
        }

        // Verify restoreVerifiedAt updated on newest backup_runs row.
        backups = await harness.Client.GetFromJsonAsync<List<BackupRunDto>>("/api/backups");
        backups![0].RestoreVerifiedAt.ShouldBe(clock.GetUtcNow());

        // Owner manually confirms (and can uncheck / re-confirm) copying the backup to an external drive.
        clock.Advance(TimeSpan.FromMinutes(1));
        using var confirmExt = await harness.Client.PatchAsJsonAsync($"/api/backups/{backups[0].Id}", new { copiedToExternal = true });
        confirmExt.StatusCode.ShouldBe(HttpStatusCode.OK);
        var confirmedRun = await confirmExt.Content.ReadFromJsonAsync<BackupRunDto>();
        confirmedRun!.CopiedToExternal.ShouldBeTrue();
        confirmedRun.ExternalConfirmedAt.ShouldBe(clock.GetUtcNow());

        using var unconfirmExt = await harness.Client.PatchAsJsonAsync($"/api/backups/{backups[0].Id}", new { copiedToExternal = false });
        unconfirmExt.StatusCode.ShouldBe(HttpStatusCode.OK);
        var unconfirmedRun = await unconfirmExt.Content.ReadFromJsonAsync<BackupRunDto>();
        unconfirmedRun!.CopiedToExternal.ShouldBeFalse();
        unconfirmedRun.ExternalConfirmedAt.ShouldBeNull();

        clock.Advance(TimeSpan.FromMinutes(1));
        using var reconfirmExt = await harness.Client.PatchAsJsonAsync($"/api/backups/{backups[0].Id}", new { copiedToExternal = true });
        reconfirmExt.StatusCode.ShouldBe(HttpStatusCode.OK);

        // Test decrypt-backup task on the encrypted backup file (and reject tampered file).
        var newestEnc = Path.Combine(backupsDir, Path.GetFileName(encFiles[0]));
        var decryptedBakOut = Path.Combine(harness.TempRoot, "manual_restore", "out.bak");
        var decryptCode = await TrueTallyApiHost.RunAsync(
            [
                "--task", "decrypt-backup",
                "--in", newestEnc,
                "--out", decryptedBakOut,
                $"--TrueTally:DataDirectory={harness.DataDirectory}",
                $"--TrueTally:LogDirectory={harness.LogDirectory}",
            ],
            new TrueTallyHostOptions
            {
                AdditionalLogSink = harness.LogSink,
                EnvironmentName = Environments.Development,
            });
        decryptCode.ShouldBe(0);
        File.Exists(decryptedBakOut).ShouldBeTrue();
        new FileInfo(decryptedBakOut).Length.ShouldBeGreaterThan(0);

        // Tamper encrypted copy -> decrypt MUST throw CryptographicException.
        var tamperedEnc = Path.Combine(harness.TempRoot, "tampered.bak.enc");
        var encBytes = await File.ReadAllBytesAsync(newestEnc);
        encBytes[^1] ^= 0xFF;
        await File.WriteAllBytesAsync(tamperedEnc, encBytes);
        await Should.ThrowAsync<CryptographicException>(() =>
            backupService.DecryptBackupFileAsync(tamperedEnc, Path.Combine(harness.TempRoot, "should_not_exist.bak")));

        LogScan.AssertClean(harness.LogSink, ["Backup Savings"]);
    }

    [Fact]
    public async Task Backup_retention_keeps_at_most_14_local_encrypted_backups()
    {
        await using var dbOwner = new TemporaryLocalDbDatabase();
        await dbOwner.InitializeAsync();

        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 7, 8, 0, 0, TimeSpan.Zero));
        await using var harness = await ApiTestHostHarness.StartAsync(
            connectionString: dbOwner.ConnectionString,
            timeProvider: clock);

        var backupService = harness.Services.GetRequiredService<BackupService>();
        for (var i = 0; i < 15; i++)
        {
            clock.Advance(TimeSpan.FromSeconds(10));
            await backupService.RunBackupAsync(BackupReasons.Manual);
        }

        var backupsDir = Path.Combine(harness.DataDirectory, "backups");
        Directory.GetFiles(backupsDir, "*.bak.enc").Length.ShouldBe(14);
        Directory.GetFiles(backupsDir, "*.bak").ShouldBeEmpty();

        LogScan.AssertClean(harness.LogSink);
    }

    [Fact]
    public async Task BackupScheduler_enqueues_once_per_day_at_or_after_21_00_local_time()
    {
        await using var dbOwner = new TemporaryLocalDbDatabase();
        await dbOwner.InitializeAsync();

        // IST is UTC+5:30; 15:29 UTC == 20:59 IST.
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 7, 15, 29, 0, TimeSpan.Zero));
        await using var harness = await ApiTestHostHarness.StartAsync(
            connectionString: dbOwner.ConnectionString,
            timeProvider: clock);

        var scheduler = harness.Services.GetRequiredService<BackupScheduler>();

        // 20:59 IST -> does not enqueue
        (await scheduler.TryEnqueueDailyBackupAsync()).ShouldBeNull();

        // Advance 1 minute -> 21:00 IST -> enqueues 1 scheduled job
        clock.Advance(TimeSpan.FromMinutes(1));
        var firstJobId = await scheduler.TryEnqueueDailyBackupAsync();
        firstJobId.ShouldNotBeNull();

        // Same day at 21:30 IST -> does not duplicate while pending/done
        clock.Advance(TimeSpan.FromMinutes(30));
        (await scheduler.TryEnqueueDailyBackupAsync()).ShouldBeNull();

        // Execute scheduled job -> records backup_runs row with reason = scheduled
        var runner = harness.Services.GetRequiredService<JobRunner>();
        (await runner.ProcessNextPendingJobAsync()).ShouldBeTrue();

        // Same day at 23:00 IST -> already ran today, does not duplicate
        clock.Advance(TimeSpan.FromMinutes(90));
        (await scheduler.TryEnqueueDailyBackupAsync()).ShouldBeNull();

        // Next day at 21:00 IST -> enqueues new scheduled job
        clock.Advance(TimeSpan.FromHours(22));
        var nextDayJobId = await scheduler.TryEnqueueDailyBackupAsync();
        nextDayJobId.ShouldNotBeNull();
        nextDayJobId.Value.ShouldBeGreaterThan(firstJobId.Value);

        await using (var db = dbOwner.CreateContext())
        {
            var run = await db.BackupRuns.SingleAsync();
            run.Reason.ShouldBe(BackupReasons.Scheduled);
            run.Status.ShouldBe(BackupStatuses.Done);
        }

        LogScan.AssertClean(harness.LogSink);
    }

    [Fact]
    public async Task RestoreAndVerifyAsync_surfaces_scratch_cleanup_failure_without_marking_restore_verified()
    {
        await using var dbOwner = new TemporaryLocalDbDatabase();
        await dbOwner.InitializeAsync();

        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 7, 10, 0, 0, TimeSpan.Zero));
        await using var harness = await ApiTestHostHarness.StartAsync(
            connectionString: dbOwner.ConnectionString,
            timeProvider: clock);

        var originalBackupService = harness.Services.GetRequiredService<BackupService>();
        await originalBackupService.RunBackupAsync(BackupReasons.Manual);

        var dbFactory = harness.Services.GetRequiredService<IDbContextFactory<TrueTallyDbContext>>();
        var scratchName = $"tt_cleanup_fail_{Guid.NewGuid():N}";
        var failingDropOps = new SqlBackupOperations(
            dbFactory,
            dropScratchAsync: async (masterConn, name) =>
            {
                await SqlBackupOperations.DropScratchDatabaseCoreAsync(masterConn, name);
                throw new InvalidOperationException("Simulated scratch drop failure");
            });

        var failingBackupService = new BackupService(
            dbFactory,
            failingDropOps,
            harness.Services.GetRequiredService<DataKeyStore>(),
            harness.Services.GetRequiredService<IConfiguration>(),
            clock,
            harness.Services.GetRequiredService<Serilog.ILogger>());

        await Should.ThrowAsync<InvalidOperationException>(() =>
            failingBackupService.RunRestoreTestAsync(scratchName));

        await using (var db = dbOwner.CreateContext())
        {
            var run = await db.BackupRuns.SingleAsync();
            run.RestoreVerifiedAt.ShouldBeNull();
        }

        LogScan.AssertClean(harness.LogSink);
    }

    [Fact]
    public async Task Patch_backup_run_validates_payload_missing_run_and_non_completed_status()
    {
        await using var dbOwner = new TemporaryLocalDbDatabase();
        await dbOwner.InitializeAsync();

        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 8, 10, 0, 0, TimeSpan.Zero));
        await using var harness = await ApiTestHostHarness.StartAsync(
            connectionString: dbOwner.ConnectionString,
            timeProvider: clock);
        await harness.UnlockAsync();

        // 404 when backup run does not exist
        using var missing = await harness.Client.PatchAsJsonAsync("/api/backups/999999", new { copiedToExternal = true });
        missing.StatusCode.ShouldBe(HttpStatusCode.NotFound);

        // 400 when copiedToExternal is missing or non-boolean
        foreach (var badJson in new[] { "{}", """{"copiedToExternal":"true"}""", """{"copiedToExternal":null}""" })
        {
            using var badResp = await harness.Client.PatchAsync(
                "/api/backups/1",
                new StringContent(badJson, System.Text.Encoding.UTF8, "application/json"));
            badResp.StatusCode.ShouldBe(HttpStatusCode.BadRequest, badJson);
        }

        // 409 when backup run is running or failed
        var dbFactory = harness.Services.GetRequiredService<IDbContextFactory<TrueTallyDbContext>>();
        int failedRunId;
        await using (var db = await dbFactory.CreateDbContextAsync())
        {
            var run = new TrueTally.Data.Entities.BackupRunEntity
            {
                Reason = BackupReasons.Manual,
                StartedAt = clock.GetUtcNow(),
                FinishedAt = clock.GetUtcNow(),
                Status = BackupStatuses.Failed,
                CopiedToMirror = false,
                CopiedToExternal = false,
                CreatedAt = clock.GetUtcNow(),
                UpdatedAt = clock.GetUtcNow(),
            };
            db.BackupRuns.Add(run);
            await db.SaveChangesAsync();
            failedRunId = run.Id;
        }

        using var conflict = await harness.Client.PatchAsJsonAsync($"/api/backups/{failedRunId}", new { copiedToExternal = true });
        conflict.StatusCode.ShouldBe(HttpStatusCode.Conflict);

        LogScan.AssertClean(harness.LogSink);
    }
}
