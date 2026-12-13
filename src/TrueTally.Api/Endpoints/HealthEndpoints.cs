using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using TrueTally.Api.Backups;
using TrueTally.Api.Hosting;
using TrueTally.Core;
using TrueTally.Data;
using TrueTally.Security;

namespace TrueTally.Api.Endpoints;

public sealed record HealthComponentDto(
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("status")] string Status,
    [property: JsonPropertyName("message")] string Message,
    [property: JsonPropertyName("fix")] string? Fix);

public sealed record HealthDto(
    [property: JsonPropertyName("components")] IReadOnlyList<HealthComponentDto> Components,
    [property: JsonPropertyName("lastImportAt")] DateTimeOffset? LastImportAt,
    [property: JsonPropertyName("lastBackupAt")] DateTimeOffset? LastBackupAt,
    [property: JsonPropertyName("lastExternalCopyAt")] DateTimeOffset? LastExternalCopyAt,
    [property: JsonPropertyName("lastRestoreVerifiedAt")] DateTimeOffset? LastRestoreVerifiedAt,
    [property: JsonPropertyName("failedJobs")] int FailedJobs,
    [property: JsonPropertyName("appVersion")] string AppVersion);

public static class HealthEndpoints
{
    public static IEndpointRouteBuilder MapHealthEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/health", async (
            TrueTallyDbContext db,
            SchemaGuardService schemaGuard,
            DataKeyStore dataKeyStore,
            OpenAiKeyStore openAiKeyStore,
            IConfiguration configuration,
            TimeProvider timeProvider,
            CancellationToken cancellationToken) =>
        {
            var now = timeProvider.GetUtcNow();
            var schemaStatus = await schemaGuard.RefreshAsync(cancellationToken).ConfigureAwait(false);

            DateTimeOffset? lastImportAt = null;
            DateTimeOffset? lastBackupAt = null;
            DateTimeOffset? lastExternalCopyAt = null;
            DateTimeOffset? lastRestoreVerifiedAt = null;
            var failedJobs = 0;
            var latestBackupFailed = false;
            string? externalBackupPath = null;

            HealthComponentDto databaseComponent;
            HealthComponentDto jobsComponent;
            HealthComponentDto backupsComponent;
            HealthComponentDto externalComponent;
            HealthComponentDto restoreTestComponent;

            if (!schemaStatus.DatabaseReachable)
            {
                databaseComponent = new HealthComponentDto(
                    "database",
                    "down",
                    "Cannot connect to the database.",
                    "Ensure SQL Server Express (TRUETALLY) is running and accessible.");
                jobsComponent = new HealthComponentDto(
                    "jobs",
                    "down",
                    "Job status unavailable while database is down.",
                    "Restore database connectivity.");
                backupsComponent = new HealthComponentDto(
                    "backups",
                    "warn",
                    "Backup history unavailable while database is down.",
                    "Restore database connectivity.");
                externalComponent = new HealthComponentDto(
                    "external_drive",
                    "warn",
                    "External backup status unavailable while database is down.",
                    "Restore database connectivity.");
                restoreTestComponent = new HealthComponentDto(
                    "restore_test",
                    "warn",
                    "Restore test status unavailable while database is down.",
                    "Restore database connectivity.");
            }
            else if (schemaStatus.IsBehind)
            {
                var expectedMigration = schemaStatus.LatestCompiledMigration ?? "latest";
                databaseComponent = new HealthComponentDto(
                    "database",
                    "down",
                    $"Database schema behind: run migration {expectedMigration}",
                    "Run scripts/migrate.ps1 as tt_admin and restart the service.");
                jobsComponent = new HealthComponentDto(
                    "jobs",
                    "warn",
                    "Background jobs are paused until the schema migration is applied.",
                    "Run scripts/migrate.ps1 as tt_admin.");
                backupsComponent = new HealthComponentDto(
                    "backups",
                    "warn",
                    "Backup checks are paused until the schema migration is applied.",
                    "Run scripts/migrate.ps1 as tt_admin.");
                externalComponent = new HealthComponentDto(
                    "external_drive",
                    "warn",
                    "External drive status paused until the schema migration is applied.",
                    "Run scripts/migrate.ps1 as tt_admin.");
                restoreTestComponent = new HealthComponentDto(
                    "restore_test",
                    "warn",
                    "Restore test check paused until the schema migration is applied.",
                    "Run scripts/migrate.ps1 as tt_admin.");
            }
            else
            {
                databaseComponent = new HealthComponentDto(
                    "database",
                    "ok",
                    "Database connected and schema up to date.",
                    null);

                failedJobs = await db.Jobs
                    .AsNoTracking()
                    .CountAsync(static j => j.Status == JobStatuses.Failed, cancellationToken)
                    .ConfigureAwait(false);

                jobsComponent = failedJobs > 0
                    ? new HealthComponentDto(
                        "jobs",
                        "warn",
                        $"{failedJobs} failed job(s) require attention.",
                        "Inspect failed jobs and click Retry.")
                    : new HealthComponentDto("jobs", "ok", "No failed jobs.", null);

                lastImportAt = await db.SourceDocuments
                    .AsNoTracking()
                    .Where(static d => d.Status == DocumentStatuses.Committed)
                    .MaxAsync(static d => d.CommittedAt, cancellationToken)
                    .ConfigureAwait(false);

                var latestRun = await db.BackupRuns
                    .AsNoTracking()
                    .OrderByDescending(static b => b.Id)
                    .FirstOrDefaultAsync(cancellationToken)
                    .ConfigureAwait(false);

                latestBackupFailed = string.Equals(latestRun?.Status, BackupStatuses.Failed, StringComparison.Ordinal);

                var latestDoneRun = await db.BackupRuns
                    .AsNoTracking()
                    .Where(static b => b.Status == BackupStatuses.Done)
                    .OrderByDescending(static b => b.Id)
                    .FirstOrDefaultAsync(cancellationToken)
                    .ConfigureAwait(false);

                lastBackupAt = await db.BackupRuns
                    .AsNoTracking()
                    .Where(static b => b.Status == BackupStatuses.Done)
                    .MaxAsync(static b => b.FinishedAt ?? (DateTimeOffset?)b.StartedAt, cancellationToken)
                    .ConfigureAwait(false);

                lastExternalCopyAt = await db.BackupRuns
                    .AsNoTracking()
                    .Where(static b => b.Status == BackupStatuses.Done && b.CopiedToExternal)
                    .MaxAsync(static b => b.ExternalConfirmedAt ?? b.FinishedAt ?? (DateTimeOffset?)b.StartedAt, cancellationToken)
                    .ConfigureAwait(false);

                lastRestoreVerifiedAt = await db.BackupRuns
                    .AsNoTracking()
                    .MaxAsync(static b => b.RestoreVerifiedAt, cancellationToken)
                    .ConfigureAwait(false);

                var settings = await SettingsEndpoints.ReadSettingsAsync(db, cancellationToken).ConfigureAwait(false);
                externalBackupPath = settings.ExternalBackupPath;

                if (latestBackupFailed)
                {
                    backupsComponent = new HealthComponentDto(
                        "backups",
                        "down",
                        "Latest backup run failed.",
                        "Check free disk space and click Back up now.");
                }
                else if (lastBackupAt is null)
                {
                    backupsComponent = new HealthComponentDto(
                        "backups",
                        "warn",
                        "No completed backup yet.",
                        "Click Back up now.");
                }
                else if ((now - lastBackupAt.Value) > TimeSpan.FromDays(2))
                {
                    backupsComponent = new HealthComponentDto(
                        "backups",
                        "warn",
                        "No local backup in the last 48 hours.",
                        "Click Back up now.");
                }
                else if (!string.IsNullOrWhiteSpace(externalBackupPath) && latestDoneRun is { CopiedToMirror: false })
                {
                    backupsComponent = new HealthComponentDto(
                        "backups",
                        "warn",
                        "Latest local backup did not copy to the configured backup mirror.",
                        $"Ensure your backup mirror folder exists with {BackupService.MarkerFileName} and truetally-svc write access, then click Back up now.");
                }
                else
                {
                    backupsComponent = new HealthComponentDto(
                        "backups",
                        "ok",
                        string.IsNullOrWhiteSpace(externalBackupPath)
                            ? "Local encrypted backups are current."
                            : "Local encrypted backups and secondary mirror are current.",
                        null);
                }

                if (lastExternalCopyAt is { } lastExt && (now - lastExt) <= TimeSpan.FromDays(30))
                {
                    externalComponent = new HealthComponentDto(
                        "external_drive",
                        "ok",
                        "External backup copy confirmed within the last 30 days.",
                        null);
                }
                else
                {
                    var extMsg = lastExternalCopyAt is null
                        ? "No backup has been confirmed copied to an external drive yet."
                        : "More than 30 days since the last external backup copy.";
                    const string extFix =
                        "Copy the latest .bak.enc and recovery-key.json to an external drive, then check Copied to external drive.";
                    externalComponent = new HealthComponentDto("external_drive", "warn", extMsg, extFix);
                }

                if (lastRestoreVerifiedAt is null)
                {
                    restoreTestComponent = new HealthComponentDto(
                        "restore_test",
                        "warn",
                        "Monthly restore test has not been verified yet.",
                        "Run scripts/restore-test.ps1.");
                }
                else if ((now - lastRestoreVerifiedAt.Value) > TimeSpan.FromDays(35))
                {
                    restoreTestComponent = new HealthComponentDto(
                        "restore_test",
                        "warn",
                        "Restore test verification is older than 35 days.",
                        "Run scripts/restore-test.ps1.");
                }
                else
                {
                    restoreTestComponent = new HealthComponentDto(
                        "restore_test",
                        "ok",
                        "Restore test verified within the last 35 days.",
                        null);
                }
            }

            var dataKeyComponent = CheckDataKeyHealth(dataKeyStore);
            var diskSpaceComponent = CheckDiskSpaceHealth(TrueTallyPaths.ResolveDataDirectory(configuration));
            var openAiKeyComponent = await CheckOpenAiKeyHealthAsync(
                db,
                openAiKeyStore,
                schemaStatus.DatabaseReachable && !schemaStatus.IsBehind,
                cancellationToken).ConfigureAwait(false);

            HealthComponentDto[] components =
            [
                databaseComponent,
                jobsComponent,
                backupsComponent,
                externalComponent,
                dataKeyComponent,
                diskSpaceComponent,
                restoreTestComponent,
                openAiKeyComponent,
            ];

            var appVersion = typeof(HealthEndpoints).Assembly.GetName().Version?.ToString() ?? "0.1.0";

            return Results.Ok(new HealthDto(
                Components: components,
                LastImportAt: lastImportAt,
                LastBackupAt: lastBackupAt,
                LastExternalCopyAt: lastExternalCopyAt,
                LastRestoreVerifiedAt: lastRestoreVerifiedAt,
                FailedJobs: failedJobs,
                AppVersion: appVersion));
        });

        return endpoints;
    }

    private static HealthComponentDto CheckDataKeyHealth(DataKeyStore dataKeyStore)
    {
        if (dataKeyStore.CanReadDataKey())
        {
            return new HealthComponentDto(
                "data_key",
                "ok",
                "Backup encryption key is readable.",
                null);
        }

        return new HealthComponentDto(
            "data_key",
            "down",
            "Backup encryption key could not be read.",
            "Recover the key with your recovery key file (runbooks §15).");
    }

    private static HealthComponentDto CheckDiskSpaceHealth(string dataDirectory)
    {
        try
        {
            var root = Path.GetPathRoot(Path.GetFullPath(dataDirectory));
            if (string.IsNullOrWhiteSpace(root))
            {
                return new HealthComponentDto("disk_space", "warn", "Disk drive could not be determined.", null);
            }

            var freeBytes = new DriveInfo(root).AvailableFreeSpace;
            if (freeBytes < 256L * 1024 * 1024)
            {
                return new HealthComponentDto("disk_space", "down", "Free disk space is below 256 MB.", "Free disk space on the data volume.");
            }

            if (freeBytes < 2L * 1024 * 1024 * 1024)
            {
                return new HealthComponentDto("disk_space", "warn", "Free disk space is below 2 GB.", "Free disk space on the data volume.");
            }

            return new HealthComponentDto("disk_space", "ok", "Sufficient free disk space.", null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return new HealthComponentDto("disk_space", "warn", "Disk space check failed.", "Check volume availability.");
        }
    }

    private static async Task<HealthComponentDto> CheckOpenAiKeyHealthAsync(
        TrueTallyDbContext db,
        OpenAiKeyStore openAiKeyStore,
        bool canQueryDatabase,
        CancellationToken cancellationToken)
    {
        if (!openAiKeyStore.CanReadKey())
        {
            return openAiKeyStore.Exists
                ? new HealthComponentDto(
                    "openai_key",
                    "warn",
                    "OpenAI API key file exists but could not be read.",
                    "Re-save the key with --task set-openai-key under the service account.")
                : new HealthComponentDto(
                    "openai_key",
                    "warn",
                    "OpenAI API key is not configured.",
                    "Run --task set-openai-key under the service account to enable card/payslip extraction.");
        }

        if (!canQueryDatabase)
        {
            return new HealthComponentDto(
                "openai_key",
                "ok",
                "OpenAI API key is set.",
                null);
        }

        var latestCall = await db.LlmCalls
            .AsNoTracking()
            .OrderByDescending(static c => c.At)
            .ThenByDescending(static c => c.Id)
            .Select(static c => new { c.Outcome })
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);

        if (latestCall is null)
        {
            return new HealthComponentDto(
                "openai_key",
                "ok",
                "OpenAI API key is set (no AI calls made yet).",
                null);
        }

        return latestCall.Outcome switch
        {
            LlmCallOutcomes.Ok => new HealthComponentDto(
                "openai_key",
                "ok",
                "OpenAI API key is set; last AI call succeeded.",
                null),
            LlmCallOutcomes.HttpError => new HealthComponentDto(
                "openai_key",
                "warn",
                "OpenAI API key is set, but the last AI call failed.",
                "Check your OpenAI API key, billing balance, and model name in Settings, then retry the failed document."),
            LlmCallOutcomes.InvalidJson => new HealthComponentDto(
                "openai_key",
                "ok",
                "OpenAI API key is set (last call returned invalid structured output).",
                null),
            LlmCallOutcomes.RefusedSize => new HealthComponentDto(
                "openai_key",
                "ok",
                "OpenAI API key is set (last call was skipped due to the document token limit).",
                null),
            _ => new HealthComponentDto(
                "openai_key",
                "ok",
                "OpenAI API key is set.",
                null),
        };
    }
}
