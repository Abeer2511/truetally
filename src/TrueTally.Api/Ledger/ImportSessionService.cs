using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using TrueTally.Core;
using TrueTally.Data;
using TrueTally.Data.Entities;

namespace TrueTally.Api.Ledger;

public sealed record ImportSessionDto(
    [property: JsonPropertyName("id")] int Id,
    [property: JsonPropertyName("startedAt")] string StartedAt,
    [property: JsonPropertyName("endedAt")] string? EndedAt,
    [property: JsonPropertyName("durationMinutes")] double? DurationMinutes,
    [property: JsonPropertyName("targetMonth")] string? TargetMonth,
    [property: JsonPropertyName("documentsCount")] int DocumentsCount);

public sealed partial class ImportSessionService(
    IDbContextFactory<TrueTallyDbContext> dbFactory,
    TimeProvider timeProvider,
    Serilog.ILogger logger)
{
    public async Task<IReadOnlyList<ImportSessionDto>> ListSessionsAsync(CancellationToken cancellationToken)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        var sessions = await db.ImportSessions
            .AsNoTracking()
            .OrderByDescending(static s => s.Id)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return sessions.Select(ToDto).ToList();
    }

    public async Task<ImportSessionDto> StartSessionAsync(
        string? targetMonth,
        CancellationToken cancellationToken)
    {
        if (targetMonth is not null && !YearMonthRegex().IsMatch(targetMonth))
        {
            throw new LineLabelProblemException(400, "validation_failed", "Validation failed", "Target month must be a valid month (YYYY-MM).");
        }

        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        var existingOpen = await db.ImportSessions
            .AsNoTracking()
            .AnyAsync(static s => s.EndedAt == null, cancellationToken)
            .ConfigureAwait(false);

        if (existingOpen)
        {
            throw new LineLabelProblemException(409, "conflict", "An import session is already open.");
        }

        var now = timeProvider.GetUtcNow();
        var session = new ImportSessionEntity
        {
            StartedAt = now,
            EndedAt = null,
            TargetMonth = targetMonth,
            DocumentsCount = 0,
        };

        await using var tx = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        db.ImportSessions.Add(session);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        db.AuditLog.Add(new AuditLogEntity
        {
            At = now,
            Actor = AuditActors.Owner,
            Action = "import_session.start",
            SubjectTable = "import_sessions",
            SubjectId = session.Id.ToString(CultureInfo.InvariantCulture),
            BeforeJson = null,
            AfterJson = JsonSerializer.Serialize(new { session.Id, session.TargetMonth }),
            CreatedAt = now,
        });
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        await tx.CommitAsync(cancellationToken).ConfigureAwait(false);

        logger.Information("Event {EventCode} session {SessionId}", LogEvents.ImportSessionStarted, session.Id);
        return ToDto(session);
    }

    public async Task<ImportSessionDto> EndSessionAsync(int sessionId, CancellationToken cancellationToken)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        var session = await db.ImportSessions
            .FirstOrDefaultAsync(s => s.Id == sessionId, cancellationToken)
            .ConfigureAwait(false)
            ?? throw new LineLabelProblemException(404, "not_found", "Import session not found");

        if (session.EndedAt is not null)
        {
            return ToDto(session);
        }

        var now = timeProvider.GetUtcNow();
        session.EndedAt = now;

        db.AuditLog.Add(new AuditLogEntity
        {
            At = now,
            Actor = AuditActors.Owner,
            Action = "import_session.end",
            SubjectTable = "import_sessions",
            SubjectId = session.Id.ToString(CultureInfo.InvariantCulture),
            BeforeJson = null,
            AfterJson = JsonSerializer.Serialize(new { session.Id, session.DocumentsCount }),
            CreatedAt = now,
        });
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        logger.Information(
            "Event {EventCode} session {SessionId} documents {DocumentsCount}",
            LogEvents.ImportSessionEnded,
            session.Id,
            session.DocumentsCount);

        return ToDto(session);
    }

    public async Task RecordUploadInActiveSessionAsync(
        int queuedDocumentsCount,
        CancellationToken cancellationToken)
    {
        if (queuedDocumentsCount <= 0)
        {
            return;
        }

        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        var openSession = await db.ImportSessions
            .OrderByDescending(static s => s.Id)
            .FirstOrDefaultAsync(static s => s.EndedAt == null, cancellationToken)
            .ConfigureAwait(false);

        var now = timeProvider.GetUtcNow();
        var startedNew = false;

        if (openSession is null)
        {
            openSession = new ImportSessionEntity
            {
                StartedAt = now,
                EndedAt = null,
                TargetMonth = null,
                DocumentsCount = queuedDocumentsCount,
            };
            db.ImportSessions.Add(openSession);
            startedNew = true;
        }
        else
        {
            openSession.DocumentsCount += queuedDocumentsCount;
        }

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        if (startedNew)
        {
            logger.Information("Event {EventCode} session {SessionId}", LogEvents.ImportSessionStarted, openSession.Id);
        }
    }

    internal static ImportSessionDto ToDto(ImportSessionEntity session)
    {
        double? durationMinutes = session.EndedAt is DateTimeOffset ended
            ? Math.Round(Math.Max(0d, (ended - session.StartedAt).TotalMinutes), 2, MidpointRounding.AwayFromZero)
            : null;

        return new ImportSessionDto(
            Id: session.Id,
            StartedAt: session.StartedAt.ToString("O", CultureInfo.InvariantCulture),
            EndedAt: session.EndedAt?.ToString("O", CultureInfo.InvariantCulture),
            DurationMinutes: durationMinutes,
            TargetMonth: session.TargetMonth,
            DocumentsCount: session.DocumentsCount);
    }

    [GeneratedRegex(@"^\d{4}-(0[1-9]|1[0-2])$", RegexOptions.CultureInvariant)]
    private static partial Regex YearMonthRegex();
}
