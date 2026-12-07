namespace TrueTally.Core;

public sealed record JobSnapshot(
    int Id,
    string Kind,
    int? SubjectId,
    string Status,
    byte Attempts,
    string? ErrorCode,
    string? ErrorDetail,
    DateTimeOffset? HeartbeatAt,
    DateTimeOffset? StartedAt,
    DateTimeOffset? FinishedAt);

/// <summary>
/// Exception thrown by a job handler with a safe, non-PII error code and optional check/location detail (D-063).
/// </summary>
public sealed class JobFailureException : Exception
{
    public string ErrorCode { get; }

    public string? ErrorDetail { get; }

    public JobFailureException(string errorCode, string? errorDetail = null, Exception? innerException = null)
        : base(errorCode, innerException)
    {
        if (string.IsNullOrWhiteSpace(errorCode))
        {
            throw new ArgumentException("Error code cannot be empty.", nameof(errorCode));
        }

        ErrorCode = errorCode.Trim();
        ErrorDetail = errorDetail;
    }
}

public interface IJobHandler
{
    string Kind { get; }

    Task ExecuteAsync(int jobId, int? subjectId, CancellationToken cancellationToken);
}

public interface IJobStore
{
    Task<int> ResetStaleRunningJobsAsync(DateTimeOffset now, CancellationToken cancellationToken);

    Task<JobSnapshot?> ClaimNextPendingJobAsync(DateTimeOffset now, CancellationToken cancellationToken);

    Task UpdateHeartbeatAsync(int jobId, DateTimeOffset now, CancellationToken cancellationToken);

    Task MarkDoneAsync(int jobId, DateTimeOffset now, CancellationToken cancellationToken);

    Task MarkFailedAsync(
        int jobId,
        string errorCode,
        string? errorDetail,
        DateTimeOffset now,
        CancellationToken cancellationToken);

    Task<int> EnqueueAsync(string kind, int? subjectId, DateTimeOffset now, CancellationToken cancellationToken);
}
