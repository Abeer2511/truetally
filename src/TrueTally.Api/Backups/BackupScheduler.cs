using Microsoft.EntityFrameworkCore;
using TrueTally.Core;
using TrueTally.Data;

namespace TrueTally.Api.Backups;

/// <summary>
/// Enqueues a daily scheduled backup once per local day at or after 21:00 (architecture §6).
/// </summary>
public sealed class BackupScheduler(
    IDbContextFactory<TrueTallyDbContext> dbFactory,
    IJobStore jobStore,
    TimeProvider timeProvider,
    ISchemaReadiness? schemaReadiness = null) : BackgroundService
{
    public static readonly TimeSpan ScheduledTimeOfDay = new(21, 0, 0);
    public static readonly TimeSpan CheckInterval = TimeSpan.FromMinutes(1);

    public async Task<int?> TryEnqueueDailyBackupAsync(CancellationToken cancellationToken = default)
    {
        var localNow = timeProvider.GetLocalNow();
        if (localNow.TimeOfDay < ScheduledTimeOfDay)
        {
            return null;
        }

        var localDayStart = new DateTimeOffset(localNow.Year, localNow.Month, localNow.Day, 0, 0, 0, localNow.Offset);
        var localDayEnd = localDayStart.AddDays(1);
        var utcStart = localDayStart.ToUniversalTime();
        var utcEnd = localDayEnd.ToUniversalTime();

        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);

        var alreadyRanToday = await db.BackupRuns
            .AsNoTracking()
            .AnyAsync(
                r => r.Reason == BackupReasons.Scheduled
                    && r.StartedAt >= utcStart
                    && r.StartedAt < utcEnd,
                cancellationToken)
            .ConfigureAwait(false);

        if (alreadyRanToday)
        {
            return null;
        }

        var alreadyQueuedToday = await db.Jobs
            .AsNoTracking()
            .AnyAsync(
                j => j.Kind == JobKinds.Backup
                    && j.SubjectId == BackupJobHandler.ScheduledSubjectMarker
                    && j.CreatedAt >= utcStart
                    && j.CreatedAt < utcEnd
                    && (j.Status == JobStatuses.Pending || j.Status == JobStatuses.Running || j.Status == JobStatuses.Done),
                cancellationToken)
            .ConfigureAwait(false);

        if (alreadyQueuedToday)
        {
            return null;
        }

        return await jobStore
            .EnqueueAsync(
                JobKinds.Backup,
                BackupJobHandler.ScheduledSubjectMarker,
                timeProvider.GetUtcNow(),
                cancellationToken)
            .ConfigureAwait(false);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(CheckInterval, timeProvider);
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                if (schemaReadiness is null
                    || await schemaReadiness.EnsureReadyAsync(stoppingToken).ConfigureAwait(false))
                {
                    await TryEnqueueDailyBackupAsync(stoppingToken).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex) when (ex is System.Data.Common.DbException or InvalidOperationException)
            {
                // Retry on next tick if DB is temporarily unavailable.
            }

            if (!await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
            {
                break;
            }
        }
    }
}
