using System.Globalization;
using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using TrueTally.Api.Endpoints;
using TrueTally.Api.Hosting;
using TrueTally.Core;
using TrueTally.Data;
using TrueTally.Data.Backups;
using TrueTally.Data.Entities;
using TrueTally.Security;

namespace TrueTally.Api.Backups;

public sealed record BackupRunResult(
    int BackupRunId,
    string FileName,
    long SizeBytes,
    bool CopiedToExternal);

public sealed class BackupService(
    IDbContextFactory<TrueTallyDbContext> dbFactory,
    ISqlBackupOperations sqlBackup,
    DataKeyStore dataKeyStore,
    EncryptedDocumentStore documentStore,
    IConfiguration configuration,
    TimeProvider timeProvider,
    Serilog.ILogger logger)
{
    public const int LocalRetentionCount = 14;
    public const string MarkerFileName = "truetally-backup.marker";
    private static readonly byte[] BackupContextAad = "truetally-backup-v1"u8.ToArray();

    private string BackupsDirectory => TrueTallyPaths.ResolveBackupsDirectory(configuration);

    public async Task<BackupRunResult> RunBackupAsync(
        string reason,
        CancellationToken cancellationToken = default)
    {
        if (!BackupReasons.All.Contains(reason))
        {
            throw new ArgumentException($"Invalid backup reason '{reason}'.", nameof(reason));
        }

        Directory.CreateDirectory(BackupsDirectory);
        var startedAt = timeProvider.GetUtcNow();

        int runId;
        await using (var db = await dbFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false))
        {
            var run = new BackupRunEntity
            {
                Reason = reason,
                StartedAt = startedAt,
                Status = BackupStatuses.Running,
                CopiedToExternal = false,
                CreatedAt = startedAt,
                UpdatedAt = startedAt,
            };
            db.BackupRuns.Add(run);
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            runId = run.Id;
        }

        logger.Information("Event {EventCode} backup {BackupRunId} reason {Reason}", LogEvents.BackupStarted, runId, reason);

        var token = Guid.NewGuid().ToString("N");
        var plainTempPath = Path.Combine(BackupsDirectory, $"tmp.{token}.bak");
        var encTempPath = Path.Combine(BackupsDirectory, $"tmp.{token}.bak.enc");

        try
        {
            await sqlBackup.BackupToDiskAsync(plainTempPath, cancellationToken).ConfigureAwait(false);

            var dataKey = dataKeyStore.GetOrCreateDataKey();
            try
            {
                await using var plainIn = new FileStream(plainTempPath, FileMode.Open, FileAccess.Read, FileShare.None);
                await using var encOut = new FileStream(encTempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                await AesGcmFileCipher.EncryptStreamAsync(
                    plainIn,
                    encOut,
                    dataKey,
                    BackupContextAad,
                    cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(dataKey);
            }

            if (File.Exists(plainTempPath))
            {
                File.Delete(plainTempPath);
            }

            byte[] encSha256;
            long encSizeBytes;
            await using (var hashStream = new FileStream(encTempPath, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                encSha256 = await SHA256.HashDataAsync(hashStream, cancellationToken).ConfigureAwait(false);
                encSizeBytes = hashStream.Length;
            }

            var fileName = ChooseUniqueBackupFileName(startedAt, runId);
            var finalEncPath = Path.Combine(BackupsDirectory, fileName);
            File.Move(encTempPath, finalEncPath, overwrite: false);

            var copiedExternal = await TryCopyToExternalDriveAsync(finalEncPath, fileName, cancellationToken)
                .ConfigureAwait(false);

            var finishedAt = timeProvider.GetUtcNow();
            await using (var db = await dbFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false))
            {
                var run = await db.BackupRuns.SingleAsync(r => r.Id == runId, cancellationToken).ConfigureAwait(false);
                run.Status = BackupStatuses.Done;
                run.FinishedAt = finishedAt;
                run.FileName = fileName;
                run.SizeBytes = encSizeBytes;
                run.Sha256 = encSha256;
                run.CopiedToExternal = copiedExternal;
                run.UpdatedAt = finishedAt;
                await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            }

            await EnforceRetentionAsync(cancellationToken).ConfigureAwait(false);

            logger.Information(
                "Event {EventCode} backup {BackupRunId} bytes {SizeBytes} external {CopiedExternal}",
                LogEvents.BackupCompleted,
                runId,
                encSizeBytes,
                copiedExternal);

            return new BackupRunResult(runId, fileName, encSizeBytes, copiedExternal);
        }
        catch (Exception ex)
        {
            logger.Error(
                "Event {EventCode} backup {BackupRunId} error {ErrorType}",
                LogEvents.BackupFailed,
                runId,
                ex.GetType().Name);

            var failedAt = timeProvider.GetUtcNow();
            await using var db = await dbFactory.CreateDbContextAsync(CancellationToken.None).ConfigureAwait(false);
            await db.BackupRuns
                .Where(r => r.Id == runId)
                .ExecuteUpdateAsync(
                    setters => setters
                        .SetProperty(static r => r.Status, BackupStatuses.Failed)
                        .SetProperty(static r => r.FinishedAt, failedAt)
                        .SetProperty(static r => r.UpdatedAt, failedAt),
                    CancellationToken.None)
                .ConfigureAwait(false);
            throw;
        }
        finally
        {
            if (File.Exists(plainTempPath))
            {
                File.Delete(plainTempPath);
            }

            if (File.Exists(encTempPath))
            {
                File.Delete(encTempPath);
            }
        }
    }

    public Task DecryptBackupFileAsync(
        string encryptedBackupPath,
        string outputBakPath,
        CancellationToken cancellationToken = default) =>
        DecryptBackupAsync(dataKeyStore, encryptedBackupPath, outputBakPath, cancellationToken);

    public static async Task DecryptBackupAsync(
        DataKeyStore dataKeyStore,
        string encryptedBackupPath,
        string outputBakPath,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(dataKeyStore);

        if (string.IsNullOrWhiteSpace(encryptedBackupPath) || !File.Exists(encryptedBackupPath))
        {
            throw new FileNotFoundException("Encrypted backup file was not found.", encryptedBackupPath);
        }

        if (string.IsNullOrWhiteSpace(outputBakPath))
        {
            throw new ArgumentException("Output path cannot be empty.", nameof(outputBakPath));
        }

        var fullOut = Path.GetFullPath(outputBakPath);
        Directory.CreateDirectory(Path.GetDirectoryName(fullOut)!);

        var tempOut = $"{fullOut}.{Guid.NewGuid():N}.tmp";
        var dataKey = dataKeyStore.GetOrCreateDataKey();
        try
        {
            await using (var encIn = new FileStream(encryptedBackupPath, FileMode.Open, FileAccess.Read, FileShare.Read))
            await using (var plainOut = new FileStream(tempOut, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                await AesGcmFileCipher.DecryptStreamAsync(
                    encIn,
                    plainOut,
                    dataKey,
                    BackupContextAad,
                    cancellationToken).ConfigureAwait(false);
            }

            File.Move(tempOut, fullOut, overwrite: true);
        }
        catch
        {
            if (File.Exists(tempOut))
            {
                File.Delete(tempOut);
            }

            throw;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(dataKey);
        }
    }

    public async Task<RestoreVerificationResult> RunRestoreTestAsync(
        string? scratchDatabaseName = null,
        CancellationToken cancellationToken = default)
    {
        BackupRunEntity? latest;
        await using (var db = await dbFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false))
        {
            latest = await db.BackupRuns
                .AsNoTracking()
                .Where(static r => r.Status == BackupStatuses.Done && r.FileName != null)
                .OrderByDescending(static r => r.Id)
                .FirstOrDefaultAsync(cancellationToken)
                .ConfigureAwait(false);
        }

        if (latest?.FileName is null)
        {
            throw new InvalidOperationException("No completed backup exists to restore-test.");
        }

        var encryptedPath = Path.Combine(BackupsDirectory, latest.FileName);
        if (!File.Exists(encryptedPath))
        {
            throw new FileNotFoundException("Latest encrypted backup file was not found.", latest.FileName);
        }

        var scratchName = string.IsNullOrWhiteSpace(scratchDatabaseName)
            ? $"TrueTally_RestoreTest_{Guid.NewGuid():N}"
            : scratchDatabaseName;

        var tempPlainBak = Path.Combine(BackupsDirectory, $"restore.{Guid.NewGuid():N}.bak");
        try
        {
            await DecryptBackupFileAsync(encryptedPath, tempPlainBak, cancellationToken).ConfigureAwait(false);

            var result = await sqlBackup.RestoreAndVerifyAsync(tempPlainBak, scratchName, cancellationToken)
                .ConfigureAwait(false);

            if (result.Matched)
            {
                var verifiedAt = timeProvider.GetUtcNow();
                await using var db = await dbFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
                await db.BackupRuns
                    .Where(r => r.Id == latest.Id)
                    .ExecuteUpdateAsync(
                        setters => setters
                            .SetProperty(static r => r.RestoreVerifiedAt, verifiedAt)
                            .SetProperty(static r => r.UpdatedAt, verifiedAt),
                        cancellationToken)
                    .ConfigureAwait(false);

                logger.Information(
                    "Event {EventCode} backup {BackupRunId}",
                    LogEvents.BackupRestoreVerified,
                    latest.Id);
            }
            else
            {
                logger.Warning(
                    "Event {EventCode} backup {BackupRunId} reason {Reason}",
                    LogEvents.BackupFailed,
                    latest.Id,
                    result.MismatchReason ?? "restore_mismatch");
            }

            return result;
        }
        finally
        {
            if (File.Exists(tempPlainBak))
            {
                File.Delete(tempPlainBak);
            }
        }
    }

    private string ChooseUniqueBackupFileName(DateTimeOffset utcNow, int runId)
    {
        var stamp = utcNow.UtcDateTime.ToString("yyyyMMdd-HHmmss'Z'", CultureInfo.InvariantCulture);
        var candidate = $"truetally-{stamp}.bak.enc";
        if (!File.Exists(Path.Combine(BackupsDirectory, candidate)))
        {
            return candidate;
        }

        return $"truetally-{stamp}-{runId}.bak.enc";
    }

    private async Task<bool> TryCopyToExternalDriveAsync(
        string localEncPath,
        string fileName,
        CancellationToken cancellationToken)
    {
        string? externalPath;
        await using (var db = await dbFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false))
        {
            var settings = await SettingsEndpoints.ReadSettingsAsync(db, cancellationToken).ConfigureAwait(false);
            externalPath = settings.ExternalBackupPath;
        }

        if (string.IsNullOrWhiteSpace(externalPath)
            || !Directory.Exists(externalPath)
            || !File.Exists(Path.Combine(externalPath, MarkerFileName)))
        {
            return false;
        }

        var destBackup = Path.Combine(externalPath, fileName);
        var tempBackup = Path.Combine(externalPath, $"{fileName}.{Guid.NewGuid():N}.tmp");
        try
        {
            await CopyFileAsync(localEncPath, tempBackup, cancellationToken).ConfigureAwait(false);
            File.Move(tempBackup, destBackup, overwrite: true);

            var externalDocsDir = Path.Combine(externalPath, "documents");
            var storedHashes = documentStore.ListStoredHashes();
            if (storedHashes.Count > 0)
            {
                Directory.CreateDirectory(externalDocsDir);
                foreach (var hash in storedHashes)
                {
                    var targetDoc = Path.Combine(externalDocsDir, hash);
                    if (File.Exists(targetDoc))
                    {
                        continue;
                    }

                    var tempDoc = Path.Combine(externalDocsDir, $"{hash}.{Guid.NewGuid():N}.tmp");
                    try
                    {
                        await CopyFileAsync(documentStore.ResolvePath(hash), tempDoc, cancellationToken)
                            .ConfigureAwait(false);
                        File.Move(tempDoc, targetDoc, overwrite: false);
                    }
                    catch
                    {
                        if (File.Exists(tempDoc))
                        {
                            File.Delete(tempDoc);
                        }

                        throw;
                    }
                }
            }

            logger.Information("Event {EventCode}", LogEvents.BackupCopiedExternal);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            if (File.Exists(tempBackup))
            {
                File.Delete(tempBackup);
            }

            logger.Warning("Event {EventCode} error {ErrorType}", LogEvents.BackupFailed, ex.GetType().Name);
            return false;
        }
    }

    private async Task EnforceRetentionAsync(CancellationToken cancellationToken)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        var olderFiles = await db.BackupRuns
            .AsNoTracking()
            .Where(static r => r.Status == BackupStatuses.Done && r.FileName != null)
            .OrderByDescending(static r => r.Id)
            .Skip(LocalRetentionCount)
            .Select(static r => r.FileName!)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        foreach (var fileName in olderFiles)
        {
            var path = Path.Combine(BackupsDirectory, fileName);
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
    }

    private static async Task CopyFileAsync(string sourcePath, string destinationPath, CancellationToken cancellationToken)
    {
        await using var source = new FileStream(sourcePath, FileMode.Open, FileAccess.Read, FileShare.Read);
        await using var destination = new FileStream(destinationPath, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        await source.CopyToAsync(destination, cancellationToken).ConfigureAwait(false);
    }
}

public sealed class BackupJobHandler(BackupService backupService) : IJobHandler
{
    public const int ScheduledSubjectMarker = 1;

    public string Kind => JobKinds.Backup;

    public async Task ExecuteAsync(int jobId, int? subjectId, CancellationToken cancellationToken)
    {
        var reason = subjectId == ScheduledSubjectMarker
            ? BackupReasons.Scheduled
            : BackupReasons.Manual;

        try
        {
            await backupService.RunBackupAsync(reason, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not JobFailureException and not OperationCanceledException)
        {
            throw new JobFailureException("backup_failed", ex.GetType().Name, ex);
        }
    }
}
