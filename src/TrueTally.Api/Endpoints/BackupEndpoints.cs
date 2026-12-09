using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using TrueTally.Api.Http;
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
    [property: JsonPropertyName("copiedToMirror")] bool CopiedToMirror,
    [property: JsonPropertyName("copiedToExternal")] bool CopiedToExternal,
    [property: JsonPropertyName("externalConfirmedAt")] DateTimeOffset? ExternalConfirmedAt,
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

        endpoints.MapPatch("/api/backups/{backupId:int}", async (
            int backupId,
            HttpContext context,
            TrueTallyDbContext db,
            Serilog.ILogger logger,
            TimeProvider timeProvider) =>
        {
            JsonDocument doc;
            try
            {
                doc = await JsonDocument.ParseAsync(context.Request.Body, cancellationToken: context.RequestAborted)
                    .ConfigureAwait(false);
            }
            catch (JsonException)
            {
                return TrueTallyProblem.Result(
                    StatusCodes.Status400BadRequest,
                    "validation_failed",
                    "Validation failed",
                    "Request body must be valid JSON.");
            }

            bool copiedToExternal;
            using (doc)
            {
                var root = doc.RootElement;
                if (root.ValueKind != JsonValueKind.Object
                    || !root.TryGetProperty("copiedToExternal", out var copiedEl)
                    || copiedEl.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                {
                    return TrueTallyProblem.Result(
                        StatusCodes.Status400BadRequest,
                        "validation_failed",
                        "Validation failed",
                        "copiedToExternal must be a boolean.");
                }

                copiedToExternal = copiedEl.GetBoolean();
            }

            var run = await db.BackupRuns
                .FirstOrDefaultAsync(b => b.Id == backupId, context.RequestAborted)
                .ConfigureAwait(false);

            if (run is null)
            {
                return TrueTallyProblem.Result(StatusCodes.Status404NotFound, "not_found", "Backup run not found");
            }

            if (!string.Equals(run.Status, BackupStatuses.Done, StringComparison.Ordinal))
            {
                return TrueTallyProblem.Result(
                    StatusCodes.Status409Conflict,
                    "conflict",
                    "Backup not completed",
                    "Only completed backups can be confirmed as copied to an external drive.");
            }

            var now = timeProvider.GetUtcNow();
            var beforeJson = JsonSerializer.Serialize(new
            {
                copiedToExternal = run.CopiedToExternal,
                externalConfirmedAt = run.ExternalConfirmedAt,
            });

            run.CopiedToExternal = copiedToExternal;
            run.ExternalConfirmedAt = copiedToExternal ? now : null;
            run.UpdatedAt = now;

            db.AuditLog.Add(new AuditLogEntity
            {
                At = now,
                Actor = AuditActors.Owner,
                Action = "backup.external_confirmed",
                SubjectTable = "backup_runs",
                SubjectId = run.Id.ToString(CultureInfo.InvariantCulture),
                BeforeJson = beforeJson,
                AfterJson = JsonSerializer.Serialize(new
                {
                    copiedToExternal = run.CopiedToExternal,
                    externalConfirmedAt = run.ExternalConfirmedAt,
                }),
                CreatedAt = now,
            });

            await db.SaveChangesAsync(context.RequestAborted).ConfigureAwait(false);

            logger.Information(
                "Event {EventCode} backup {BackupRunId} confirmed {CopiedToExternal}",
                LogEvents.BackupExternalConfirmed,
                run.Id,
                run.CopiedToExternal);

            return Results.Ok(ToDto(run));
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
        CopiedToMirror: b.CopiedToMirror,
        CopiedToExternal: b.CopiedToExternal,
        ExternalConfirmedAt: b.ExternalConfirmedAt,
        RestoreVerifiedAt: b.RestoreVerifiedAt);
}
