using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using TrueTally.Core;
using TrueTally.Data.Entities;

namespace TrueTally.Data.Import;

/// <summary>
/// Database persistence primitives for derived entries during import commit, undo, and relabelling,
/// preserving ledger triggers and session-context rules (D-055).
/// </summary>
public static class StatementImportDataOperations
{
    public static async Task<DerivedSystemContext> LoadDerivedSystemContextAsync(
        TrueTallyDbContext db,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);

        var unclassified = await db.Categories
            .AsNoTracking()
            .FirstAsync(
                c => c.Kind == CategoryKinds.Suspense && c.Name == SystemNames.UnclassifiedCategory,
                cancellationToken)
            .ConfigureAwait(false);

        var clearingAccounts = await db.Accounts
            .AsNoTracking()
            .Where(a => a.Kind == AccountKinds.Clearing)
            .ToDictionaryAsync(static a => a.Name, static a => a.Id, StringComparer.Ordinal, cancellationToken)
            .ConfigureAwait(false);

        return new DerivedSystemContext(
            UnclassifiedCategoryId: unclassified.Id,
            SalaryClearingAccountId: clearingAccounts[SystemNames.SalaryClearingAccount],
            CardPaymentsInTransitAccountId: clearingAccounts[SystemNames.CardPaymentsInTransitAccount],
            TransfersInTransitAccountId: clearingAccounts[SystemNames.TransfersInTransitAccount]);
    }

    public static async Task<(long? OldEntryId, long NewEntryId)> ReplaceDerivedEntryAsync(
        TrueTallyDbContext db,
        BuiltEntry built,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(built);

        if (built.StatementLineId is not long lineId)
        {
            throw new InvalidOperationException("Derived entries must reference a statement line.");
        }

        var existing = await db.Entries
            .FirstOrDefaultAsync(e => e.StatementLineId == lineId, cancellationToken)
            .ConfigureAwait(false);

        long? oldEntryId = null;
        string? beforeJson = null;

        if (existing is not null)
        {
            if (existing.Origin != EntryOrigins.Derived)
            {
                throw new InvalidOperationException($"Cannot replace non-derived entry {existing.Id}.");
            }

            oldEntryId = existing.Id;
            beforeJson = JsonSerializer.Serialize(new
            {
                existing.Id,
                existing.Kind,
                EntryDate = existing.EntryDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            });

            await DeleteDerivedEntryWithContextAsync(db, existing, cancellationToken).ConfigureAwait(false);
        }

        var newEntryId = await InsertPostedDerivedEntryAsync(db, built, now, cancellationToken).ConfigureAwait(false);

        if (oldEntryId is not null)
        {
            db.AuditLog.Add(new AuditLogEntity
            {
                At = now,
                Actor = AuditActors.Deriver,
                Action = "entry.replace",
                SubjectTable = "entries",
                SubjectId = newEntryId.ToString(CultureInfo.InvariantCulture),
                BeforeJson = beforeJson,
                AfterJson = JsonSerializer.Serialize(new
                {
                    Id = newEntryId,
                    built.Kind,
                    EntryDate = built.EntryDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                    StatementLineId = lineId,
                }),
                CreatedAt = now,
            });
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }

        return (oldEntryId, newEntryId);
    }
    public static async Task<long> InsertPostedDerivedEntryAsync(
        TrueTallyDbContext db,
        BuiltEntry built,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(built);

        var entry = new EntryEntity
        {
            EntryDate = built.EntryDate,
            Kind = built.Kind,
            Origin = built.Origin,
            Description = built.Description,
            StatementLineId = built.StatementLineId,
            DocumentId = built.DocumentId,
            ReversesEntryId = built.ReversesEntryId,
            RoundingKey = built.RoundingKey,
            Posted = false,
            CreatedAt = now,
            UpdatedAt = now,
        };

        db.Entries.Add(entry);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        foreach (var posting in built.Postings)
        {
            db.Postings.Add(new PostingEntity
            {
                EntryId = entry.Id,
                AccountId = posting.Target is PostingTarget.Account a ? a.AccountId : null,
                CategoryId = posting.Target is PostingTarget.Category c ? c.CategoryId : null,
                Amount = posting.Amount.Amount,
                OriginalAmount = posting.Fx?.OriginalAmount,
                OriginalCurrency = posting.Fx?.OriginalCurrency,
                FxRate = posting.Fx?.FxRate,
                FxSource = posting.Fx?.FxSource,
                BucketOverride = posting.BucketOverride,
                Memo = posting.Memo,
                CreatedAt = now,
            });
        }

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        entry.Posted = true;
        entry.PostedAt = now;
        entry.UpdatedAt = now;
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        return entry.Id;
    }

    public static async Task DeleteDerivedEntryWithContextAsync(
        TrueTallyDbContext db,
        EntryEntity entry,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(entry);

        await db.Database
            .ExecuteSqlInterpolatedAsync(
                $"EXEC sys.sp_set_session_context @key = N'tt.replace_derived', @value = {entry.Id};",
                cancellationToken)
            .ConfigureAwait(false);

        try
        {
            db.Entries.Remove(entry);
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            await db.Database
                .ExecuteSqlRawAsync(
                    "EXEC sys.sp_set_session_context @key = N'tt.replace_derived', @value = NULL;",
                    CancellationToken.None)
                .ConfigureAwait(false);
        }
    }
}
