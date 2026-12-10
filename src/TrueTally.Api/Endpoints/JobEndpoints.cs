using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using TrueTally.Api.Http;
using TrueTally.Core;
using TrueTally.Data;
using TrueTally.Data.Entities;

namespace TrueTally.Api.Endpoints;

public sealed record JobDto(
    [property: JsonPropertyName("id")] int Id,
    [property: JsonPropertyName("kind")] string Kind,
    [property: JsonPropertyName("subjectId")] int? SubjectId,
    [property: JsonPropertyName("status")] string Status,
    [property: JsonPropertyName("attempts")] int Attempts,
    [property: JsonPropertyName("errorCode")] string? ErrorCode,
    [property: JsonPropertyName("errorDetail")] string? ErrorDetail,
    [property: JsonPropertyName("startedAt")] DateTimeOffset? StartedAt,
    [property: JsonPropertyName("finishedAt")] DateTimeOffset? FinishedAt,
    [property: JsonPropertyName("updatedAt")] DateTimeOffset UpdatedAt);

public sealed record JobRefDto(
    [property: JsonPropertyName("jobId")] int JobId);

public static class JobEndpoints
{
    public static IEndpointRouteBuilder MapJobEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/jobs", async (
            string? status,
            TrueTallyDbContext db,
            CancellationToken cancellationToken) =>
        {
            if (status is not null && !JobStatuses.All.Contains(status))
            {
                return TrueTallyProblem.Result(
                    StatusCodes.Status400BadRequest,
                    code: "validation_failed",
                    title: "Validation failed",
                    detail: "status must be pending, running, done, or failed.");
            }

            var query = db.Jobs.AsNoTracking();
            if (status is not null)
            {
                query = query.Where(j => j.Status == status);
            }

            var jobs = await query
                .OrderByDescending(static j => j.Id)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            return Results.Ok(jobs.Select(ToDto).ToList());
        });

        endpoints.MapGet("/api/jobs/{jobId:int}", async (
            int jobId,
            TrueTallyDbContext db,
            CancellationToken cancellationToken) =>
        {
            var job = await db.Jobs
                .AsNoTracking()
                .FirstOrDefaultAsync(j => j.Id == jobId, cancellationToken)
                .ConfigureAwait(false);

            if (job is null)
            {
                return TrueTallyProblem.Result(StatusCodes.Status404NotFound, "not_found", "Job not found");
            }

            return Results.Ok(ToDto(job));
        });

        endpoints.MapPost("/api/jobs/{jobId:int}/retry", async (
            int jobId,
            TrueTallyDbContext db,
            TimeProvider timeProvider,
            CancellationToken cancellationToken) =>
        {
            var job = await db.Jobs
                .FirstOrDefaultAsync(j => j.Id == jobId, cancellationToken)
                .ConfigureAwait(false);

            if (job is null)
            {
                return TrueTallyProblem.Result(StatusCodes.Status404NotFound, "not_found", "Job not found");
            }

            if (!string.Equals(job.Status, JobStatuses.Failed, StringComparison.Ordinal))
            {
                return TrueTallyProblem.Result(
                    StatusCodes.Status409Conflict,
                    code: "conflict",
                    title: "Job is not failed",
                    detail: "Only failed jobs can be retried.");
            }

            var now = timeProvider.GetUtcNow();
            job.Status = JobStatuses.Pending;
            job.ErrorCode = null;
            job.ErrorDetail = null;
            job.HeartbeatAt = null;
            job.StartedAt = null;
            job.FinishedAt = null;
            job.UpdatedAt = now;

            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            return Results.Accepted($"/api/jobs/{job.Id}", new JobRefDto(job.Id));
        });

        return endpoints;
    }

    private static JobDto ToDto(JobEntity job) => new(
        Id: job.Id,
        Kind: job.Kind,
        SubjectId: job.SubjectId,
        Status: job.Status,
        Attempts: job.Attempts,
        ErrorCode: job.ErrorCode,
        ErrorDetail: job.ErrorDetail,
        StartedAt: job.StartedAt,
        FinishedAt: job.FinishedAt,
        UpdatedAt: job.UpdatedAt);
}
