using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using TrueTally.Core;
using TrueTally.Data;
using TrueTally.Data.Entities;

namespace TrueTally.Api.Endpoints;

public sealed record BackupRunDto(
    [property: JsonPropertyName("id")] int Id,
    [property: JsonPropertyName("reason")] string Reason,
    [property: JsonPropertyName("status")] string Status,
    [property: JsonPropertyName("startedAt")] DateTimeOffset StartedAt,
    [property: JsonPropertyName("finishedAt")] DateTimeOffset? FinishedAt,
    [property: JsonPropertyName("sizeBytes")] long? SizeBytes,
    [property: JsonPropertyName("copiedToExternal")] bool CopiedToExternal,
    [property: JsonPropertyName("restoreVerifiedAt")] DateTimeOffset? RestoreVerifiedAt);

public static class BackupEndpoints
{
    public static IEndpointRouteBuilder MapBackupEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/backups", async (
            TrueTallyDbContext db,
            CancellationToken cancellationToken) =>
        {
            var runs = await db.BackupRuns
                .AsNoTracking()
                .OrderByDescending(static b => b.Id)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            return Results.Ok(runs.Select(ToDto).ToList());
        });

        endpoints.MapPost("/api/backups", async (
            IJobStore jobStore,
            TimeProvider timeProvider,
            CancellationToken cancellationToken) =>
        {
            var jobId = await jobStore
                .EnqueueAsync(JobKinds.Backup, null, timeProvider.GetUtcNow(), cancellationToken)
                .ConfigureAwait(false);

            return Results.Accepted($"/api/jobs/{jobId}", new JobRefDto(jobId));
        });

        return endpoints;
    }

    private static BackupRunDto ToDto(BackupRunEntity b) => new(
        Id: b.Id,
        Reason: b.Reason,
        Status: b.Status,
        StartedAt: b.StartedAt,
        FinishedAt: b.FinishedAt,
        SizeBytes: b.SizeBytes,
        CopiedToExternal: b.CopiedToExternal,
        RestoreVerifiedAt: b.RestoreVerifiedAt);
}
