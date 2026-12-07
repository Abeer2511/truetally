using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using TrueTally.Core;

namespace TrueTally.Jobs;

/// <summary>
/// Single-threaded background job runner polling <c>jobs</c> every 2s with 10s heartbeats (architecture §5, D-016).
/// </summary>
public sealed partial class JobRunner : BackgroundService
{
    public static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(2);
    public static readonly TimeSpan HeartbeatInterval = TimeSpan.FromSeconds(10);

    private readonly IJobStore _jobStore;
    private readonly Dictionary<string, IJobHandler> _handlers;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<JobRunner> _logger;
    private readonly ISchemaReadiness? _schemaReadiness;

    public JobRunner(
        IJobStore jobStore,
        IEnumerable<IJobHandler> handlers,
        TimeProvider timeProvider,
        ILogger<JobRunner> logger,
        ISchemaReadiness? schemaReadiness = null)
    {
        ArgumentNullException.ThrowIfNull(jobStore);
        ArgumentNullException.ThrowIfNull(handlers);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(logger);

        _jobStore = jobStore;
        _timeProvider = timeProvider;
        _logger = logger;
        _schemaReadiness = schemaReadiness;
        _handlers = new Dictionary<string, IJobHandler>(StringComparer.Ordinal);
        foreach (var handler in handlers)
        {
            _handlers[handler.Kind] = handler;
        }
    }

    public async Task<int> ResetStaleRunningJobsAsync(CancellationToken cancellationToken = default)
    {
        var resetCount = await _jobStore
            .ResetStaleRunningJobsAsync(_timeProvider.GetUtcNow(), cancellationToken)
            .ConfigureAwait(false);

        if (resetCount > 0)
        {
            LogStaleReset(_logger, LogEvents.JobStaleReset, resetCount);
        }

        return resetCount;
    }

    public async Task<bool> ProcessNextPendingJobAsync(CancellationToken cancellationToken = default)
    {
        var job = await _jobStore
            .ClaimNextPendingJobAsync(_timeProvider.GetUtcNow(), cancellationToken)
            .ConfigureAwait(false);

        if (job is null)
        {
            return false;
        }

        LogJobStarted(_logger, LogEvents.JobStarted, job.Id, job.Kind);

        if (!_handlers.TryGetValue(job.Kind, out var handler))
        {
            await _jobStore
                .MarkFailedAsync(
                    job.Id,
                    "unknown_job_kind",
                    null,
                    _timeProvider.GetUtcNow(),
                    cancellationToken)
                .ConfigureAwait(false);

            LogJobFailed(_logger, LogEvents.JobFailed, job.Id, job.Kind, "unknown_job_kind");
            return true;
        }

        using var heartbeatCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var heartbeatTask = RunHeartbeatLoopAsync(job.Id, heartbeatCts.Token);

        try
        {
            await handler.ExecuteAsync(job.Id, job.SubjectId, cancellationToken).ConfigureAwait(false);
            await StopHeartbeatAsync(heartbeatCts, heartbeatTask).ConfigureAwait(false);

            await _jobStore
                .MarkDoneAsync(job.Id, _timeProvider.GetUtcNow(), cancellationToken)
                .ConfigureAwait(false);

            LogJobCompleted(_logger, LogEvents.JobCompleted, job.Id, job.Kind);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            await StopHeartbeatAsync(heartbeatCts, heartbeatTask).ConfigureAwait(false);
            throw;
        }
        catch (JobFailureException ex)
        {
            await StopHeartbeatAsync(heartbeatCts, heartbeatTask).ConfigureAwait(false);

            await _jobStore
                .MarkFailedAsync(job.Id, ex.ErrorCode, ex.ErrorDetail, _timeProvider.GetUtcNow(), CancellationToken.None)
                .ConfigureAwait(false);

            LogJobFailed(_logger, LogEvents.JobFailed, job.Id, job.Kind, ex.ErrorCode);
        }
        catch (Exception ex)
        {
            await StopHeartbeatAsync(heartbeatCts, heartbeatTask).ConfigureAwait(false);

            await _jobStore
                .MarkFailedAsync(job.Id, "unexpected_error", ex.GetType().Name, _timeProvider.GetUtcNow(), CancellationToken.None)
                .ConfigureAwait(false);

            LogJobFailed(_logger, LogEvents.JobFailed, job.Id, job.Kind, "unexpected_error");
        }

        return true;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var staleResetDone = false;
        var pausedLogged = false;
        using var timer = new PeriodicTimer(PollInterval, _timeProvider);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                if (_schemaReadiness is not null
                    && !await _schemaReadiness.EnsureReadyAsync(stoppingToken).ConfigureAwait(false))
                {
                    if (!pausedLogged)
                    {
                        LogWorkerPaused(_logger, LogEvents.HostSchemaBehind);
                        pausedLogged = true;
                    }
                }
                else
                {
                    pausedLogged = false;
                    if (!staleResetDone)
                    {
                        await ResetStaleRunningJobsAsync(stoppingToken).ConfigureAwait(false);
                        staleResetDone = true;
                    }

                    while (!stoppingToken.IsCancellationRequested
                        && await ProcessNextPendingJobAsync(stoppingToken).ConfigureAwait(false))
                    {
                    }
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                LogPollError(_logger, LogEvents.JobFailed, ex.GetType().Name);
            }

            if (!await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
            {
                break;
            }
        }
    }

    private async Task RunHeartbeatLoopAsync(int jobId, CancellationToken cancellationToken)
    {
        using var timer = new PeriodicTimer(HeartbeatInterval, _timeProvider);
        try
        {
            while (await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false))
            {
                await _jobStore
                    .UpdateHeartbeatAsync(jobId, _timeProvider.GetUtcNow(), cancellationToken)
                    .ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    private static async Task StopHeartbeatAsync(CancellationTokenSource cts, Task heartbeatTask)
    {
        await cts.CancelAsync().ConfigureAwait(false);
        try
        {
            await heartbeatTask.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }
    }

    [LoggerMessage(EventId = 1, Level = LogLevel.Information, Message = "Event {EventCode} reset {ResetCount} stale jobs")]
    private static partial void LogStaleReset(ILogger logger, string eventCode, int resetCount);

    [LoggerMessage(EventId = 2, Level = LogLevel.Information, Message = "Event {EventCode} job {JobId} kind {Kind}")]
    private static partial void LogJobStarted(ILogger logger, string eventCode, int jobId, string kind);

    [LoggerMessage(EventId = 3, Level = LogLevel.Information, Message = "Event {EventCode} job {JobId} kind {Kind}")]
    private static partial void LogJobCompleted(ILogger logger, string eventCode, int jobId, string kind);

    [LoggerMessage(EventId = 4, Level = LogLevel.Warning, Message = "Event {EventCode} job {JobId} kind {Kind} error {ErrorCode}")]
    private static partial void LogJobFailed(ILogger logger, string eventCode, int jobId, string kind, string errorCode);

    [LoggerMessage(EventId = 5, Level = LogLevel.Error, Message = "Event {EventCode} error {ErrorType}")]
    private static partial void LogPollError(ILogger logger, string eventCode, string errorType);

    [LoggerMessage(EventId = 6, Level = LogLevel.Information, Message = "Event {EventCode} worker job_runner paused")]
    private static partial void LogWorkerPaused(ILogger logger, string eventCode);
}
