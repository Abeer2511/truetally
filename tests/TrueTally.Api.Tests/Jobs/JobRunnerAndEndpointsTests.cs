using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;
using TrueTally.Api.Endpoints;
using TrueTally.Api.Tests.Logging;
using TrueTally.Api.Tests.TestSupport;
using TrueTally.Core;
using TrueTally.Data.Entities;
using TrueTally.Jobs;

namespace TrueTally.Api.Tests.Jobs;

public sealed class JobRunnerAndEndpointsTests
{
    [Fact]
    public async Task JobRunner_runs_pending_job_writes_10s_heartbeats_and_marks_done_with_fake_clock()
    {
        await using var dbOwner = new TemporaryLocalDbDatabase();
        await dbOwner.InitializeAsync();

        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 7, 10, 0, 0, TimeSpan.Zero));
        var releaseJob = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var enteredJob = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var recordedSubjectId = -1;

        var handler = new DelegateJobHandler(JobKinds.ParseDocument, async (_, subjectId, ct) =>
        {
            recordedSubjectId = subjectId ?? -1;
            enteredJob.TrySetResult();
            await releaseJob.Task.WaitAsync(ct);
        });

        await using var harness = await ApiTestHostHarness.StartAsync(
            connectionString: dbOwner.ConnectionString,
            timeProvider: clock,
            configureServices: (services, _) => services.AddSingleton<IJobHandler>(handler));
        await harness.UnlockAsync();

        var jobStore = harness.Services.GetRequiredService<IJobStore>();
        var runner = harness.Services.GetRequiredService<JobRunner>();

        var jobId = await jobStore.EnqueueAsync(JobKinds.ParseDocument, 42, clock.GetUtcNow(), CancellationToken.None);

        var runTask = runner.ProcessNextPendingJobAsync();
        await enteredJob.Task.WaitAsync(TimeSpan.FromSeconds(5));

        recordedSubjectId.ShouldBe(42);

        await using (var db = dbOwner.CreateContext())
        {
            var runningRow = await db.Jobs.AsNoTracking().SingleAsync(j => j.Id == jobId);
            runningRow.Status.ShouldBe(JobStatuses.Running);
            runningRow.Attempts.ShouldBe((byte)1);
            runningRow.HeartbeatAt.ShouldBe(clock.GetUtcNow());
        }

        // Advance fake clock 10 seconds -> heartbeat fires and writes updated HeartbeatAt.
        clock.Advance(TimeSpan.FromSeconds(10));
        var expectedHeartbeat = clock.GetUtcNow();

        for (var i = 0; i < 40; i++)
        {
            await using var db = dbOwner.CreateContext();
            var hb = await db.Jobs.Where(j => j.Id == jobId).Select(j => j.HeartbeatAt).SingleAsync();
            if (hb == expectedHeartbeat)
            {
                break;
            }

            await Task.Delay(25);
        }

        await using (var db = dbOwner.CreateContext())
        {
            var hb = await db.Jobs.Where(j => j.Id == jobId).Select(j => j.HeartbeatAt).SingleAsync();
            hb.ShouldBe(expectedHeartbeat);
        }

        clock.Advance(TimeSpan.FromSeconds(3));
        releaseJob.TrySetResult();
        (await runTask).ShouldBeTrue();

        var fetched = await harness.Client.GetFromJsonAsync<JobDto>($"/api/jobs/{jobId}");
        fetched.ShouldNotBeNull();
        fetched.Status.ShouldBe(JobStatuses.Done);
        fetched.Attempts.ShouldBe(1);
        fetched.ErrorCode.ShouldBeNull();
        fetched.FinishedAt.ShouldBe(clock.GetUtcNow());

        harness.LogSink.Entries.ShouldContain(e => e.EventCode == LogEvents.JobStarted);
        harness.LogSink.Entries.ShouldContain(e => e.EventCode == LogEvents.JobCompleted);
        LogScan.AssertClean(harness.LogSink);
    }

    [Fact]
    public async Task JobRunner_records_failure_and_retry_endpoint_requeues_only_failed_jobs()
    {
        await using var dbOwner = new TemporaryLocalDbDatabase();
        await dbOwner.InitializeAsync();

        var clock = new FakeTimeProvider();
        var shouldFail = true;
        var handler = new DelegateJobHandler(JobKinds.Rederive, (_, _, _) =>
        {
            if (shouldFail)
            {
                throw new JobFailureException("balance_mismatch", "page 2, row 5");
            }

            return Task.CompletedTask;
        });

        await using var harness = await ApiTestHostHarness.StartAsync(
            connectionString: dbOwner.ConnectionString,
            timeProvider: clock,
            configureServices: (services, _) => services.AddSingleton<IJobHandler>(handler));
        await harness.UnlockAsync();

        var jobStore = harness.Services.GetRequiredService<IJobStore>();
        var runner = harness.Services.GetRequiredService<JobRunner>();

        var jobId = await jobStore.EnqueueAsync(JobKinds.Rederive, 7, clock.GetUtcNow(), CancellationToken.None);

        // Retrying a pending job returns 409 Conflict
        using var pendingRetry = await harness.Client.PostAsync($"/api/jobs/{jobId}/retry", content: null);
        pendingRetry.StatusCode.ShouldBe(HttpStatusCode.Conflict);

        // Execute -> fails with balance_mismatch
        clock.Advance(TimeSpan.FromSeconds(5));
        (await runner.ProcessNextPendingJobAsync()).ShouldBeTrue();

        var failedList = await harness.Client.GetFromJsonAsync<List<JobDto>>("/api/jobs?status=failed");
        failedList.ShouldNotBeNull();
        failedList.ShouldContain(j => j.Id == jobId && j.ErrorCode == "balance_mismatch" && j.ErrorDetail == "page 2, row 5");

        // Retry failed job -> 202 Accepted, status resets to pending
        shouldFail = false;
        clock.Advance(TimeSpan.FromSeconds(5));
        using var retryOk = await harness.Client.PostAsync($"/api/jobs/{jobId}/retry", content: null);
        retryOk.StatusCode.ShouldBe(HttpStatusCode.Accepted);
        var refDto = await retryOk.Content.ReadFromJsonAsync<JobRefDto>();
        refDto!.JobId.ShouldBe(jobId);

        var retriedPending = await harness.Client.GetFromJsonAsync<JobDto>($"/api/jobs/{jobId}");
        retriedPending!.Status.ShouldBe(JobStatuses.Pending);
        retriedPending.UpdatedAt.ShouldBe(clock.GetUtcNow());

        (await runner.ProcessNextPendingJobAsync()).ShouldBeTrue();
        var completed = await harness.Client.GetFromJsonAsync<JobDto>($"/api/jobs/{jobId}");
        completed!.Status.ShouldBe(JobStatuses.Done);
        completed.Attempts.ShouldBe(2);
        completed.ErrorCode.ShouldBeNull();

        // Retrying a done job returns 409 Conflict
        using var doneRetry = await harness.Client.PostAsync($"/api/jobs/{jobId}/retry", content: null);
        doneRetry.StatusCode.ShouldBe(HttpStatusCode.Conflict);

        harness.LogSink.Entries.ShouldContain(e => e.EventCode == LogEvents.JobFailed);
        LogScan.AssertClean(harness.LogSink);
    }

    [Fact]
    public async Task Stale_running_jobs_reset_on_start_except_llm_extract_which_fails_interrupted()
    {
        await using var dbOwner = new TemporaryLocalDbDatabase();
        await dbOwner.InitializeAsync();

        var clock = new FakeTimeProvider();
        int parseJobId;
        int llmJobId;

        await using (var db = dbOwner.CreateContext())
        {
            var parseJob = new JobEntity
            {
                Kind = JobKinds.ParseDocument,
                SubjectId = 1,
                Status = JobStatuses.Running,
                Attempts = 1,
                StartedAt = clock.GetUtcNow().AddMinutes(-10),
                HeartbeatAt = clock.GetUtcNow().AddMinutes(-9),
                CreatedAt = clock.GetUtcNow().AddMinutes(-10),
                UpdatedAt = clock.GetUtcNow().AddMinutes(-9),
            };
            var llmJob = new JobEntity
            {
                Kind = JobKinds.LlmExtract,
                SubjectId = 2,
                Status = JobStatuses.Running,
                Attempts = 1,
                StartedAt = clock.GetUtcNow().AddMinutes(-10),
                HeartbeatAt = clock.GetUtcNow().AddMinutes(-9),
                CreatedAt = clock.GetUtcNow().AddMinutes(-10),
                UpdatedAt = clock.GetUtcNow().AddMinutes(-9),
            };

            db.Jobs.AddRange(parseJob, llmJob);
            await db.SaveChangesAsync();
            parseJobId = parseJob.Id;
            llmJobId = llmJob.Id;
        }

        await using var harness = await ApiTestHostHarness.StartAsync(
            connectionString: dbOwner.ConnectionString,
            timeProvider: clock);
        await harness.UnlockAsync();

        var runner = harness.Services.GetRequiredService<JobRunner>();
        var resetCount = await runner.ResetStaleRunningJobsAsync();
        resetCount.ShouldBe(2);

        var parseAfter = await harness.Client.GetFromJsonAsync<JobDto>($"/api/jobs/{parseJobId}");
        parseAfter!.Status.ShouldBe(JobStatuses.Pending);
        parseAfter.ErrorCode.ShouldBeNull();

        var llmAfter = await harness.Client.GetFromJsonAsync<JobDto>($"/api/jobs/{llmJobId}");
        llmAfter!.Status.ShouldBe(JobStatuses.Failed);
        llmAfter.ErrorCode.ShouldBe("interrupted");
        llmAfter.FinishedAt.ShouldBe(clock.GetUtcNow());

        harness.LogSink.Entries.ShouldContain(e => e.EventCode == LogEvents.JobStaleReset);
        LogScan.AssertClean(harness.LogSink);
    }

    private sealed class DelegateJobHandler(
        string kind,
        Func<int, int?, CancellationToken, Task> execute) : IJobHandler
    {
        public string Kind { get; } = kind;

        public Task ExecuteAsync(int jobId, int? subjectId, CancellationToken cancellationToken) =>
            execute(jobId, subjectId, cancellationToken);
    }
}
