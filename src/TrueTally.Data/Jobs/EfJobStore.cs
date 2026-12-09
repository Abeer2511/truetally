using Microsoft.EntityFrameworkCore;
using TrueTally.Core;
using TrueTally.Data.Entities;

namespace TrueTally.Data.Jobs;

public sealed class EfJobStore(IDbContextFactory<TrueTallyDbContext> dbFactory) : IJobStore
{
    public async Task<int> ResetStaleRunningJobsAsync(DateTimeOffset now, CancellationToken cancellationToken)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);

        var staleJobs = await db.Jobs
            .Where(static j => j.Status == JobStatuses.Running)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        foreach (var job in staleJobs)
        {
            if (string.Equals(job.Kind, JobKinds.LlmExtract, StringComparison.Ordinal))
            {
                job.Status = JobStatuses.Failed;
                job.ErrorCode = "interrupted";
                job.ErrorDetail = "Job was interrupted while running.";
                job.FinishedAt = now;
            }
            else
            {
                job.Status = JobStatuses.Pending;
                job.HeartbeatAt = null;
            }

            job.UpdatedAt = now;
        }

        if (staleJobs.Count > 0)
        {
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }

        return staleJobs.Count;
    }

    public async Task<JobSnapshot?> ClaimNextPendingJobAsync(DateTimeOffset now, CancellationToken cancellationToken)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);

        var next = await db.Jobs
            .Where(static j => j.Status == JobStatuses.Pending)
            .OrderBy(static j => j.Id)
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);

        if (next is null)
        {
            return null;
        }

        next.Status = JobStatuses.Running;
        next.Attempts = next.Attempts < byte.MaxValue ? (byte)(next.Attempts + 1) : byte.MaxValue;
        next.StartedAt = now;
        next.HeartbeatAt = now;
        next.FinishedAt = null;
        next.ErrorCode = null;
        next.ErrorDetail = null;
        next.UpdatedAt = now;

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return ToSnapshot(next);
    }

    public async Task UpdateHeartbeatAsync(int jobId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);

        await db.Jobs
            .Where(j => j.Id == jobId && j.Status == JobStatuses.Running)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(static j => j.HeartbeatAt, now)
                    .SetProperty(static j => j.UpdatedAt, now),
                cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task MarkDoneAsync(int jobId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);

        await db.Jobs
            .Where(j => j.Id == jobId)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(static j => j.Status, JobStatuses.Done)
                    .SetProperty(static j => j.ErrorCode, (string?)null)
                    .SetProperty(static j => j.ErrorDetail, (string?)null)
                    .SetProperty(static j => j.HeartbeatAt, now)
                    .SetProperty(static j => j.FinishedAt, now)
                    .SetProperty(static j => j.UpdatedAt, now),
                cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task MarkFailedAsync(
        int jobId,
        string errorCode,
        string? errorDetail,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);

        var trimmedCode = errorCode.Length > 60 ? errorCode[..60] : errorCode;
        var trimmedDetail = errorDetail is { Length: > 400 } ? errorDetail[..400] : errorDetail;

        await db.Jobs
            .Where(j => j.Id == jobId)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(static j => j.Status, JobStatuses.Failed)
                    .SetProperty(static j => j.ErrorCode, trimmedCode)
                    .SetProperty(static j => j.ErrorDetail, trimmedDetail)
                    .SetProperty(static j => j.FinishedAt, now)
                    .SetProperty(static j => j.UpdatedAt, now),
                cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task<int> EnqueueAsync(
        string kind,
        int? subjectId,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        if (!JobKinds.All.Contains(kind))
        {
            throw new ArgumentException($"Unknown job kind '{kind}'.", nameof(kind));
        }

        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        var entity = new JobEntity
        {
            Kind = kind,
            SubjectId = subjectId,
            Status = JobStatuses.Pending,
            Attempts = 0,
            CreatedAt = now,
            UpdatedAt = now,
        };

        db.Jobs.Add(entity);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return entity.Id;
    }

    private static JobSnapshot ToSnapshot(JobEntity j) => new(
        j.Id,
        j.Kind,
        j.SubjectId,
        j.Status,
        j.Attempts,
        j.ErrorCode,
        j.ErrorDetail,
        j.HeartbeatAt,
        j.StartedAt,
        j.FinishedAt);
}
