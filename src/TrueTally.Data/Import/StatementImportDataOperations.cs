using Microsoft.EntityFrameworkCore;
using TrueTally.Core;
using TrueTally.Data.Entities;

namespace TrueTally.Data.Import;

/// <summary>
/// Database persistence primitives for derived entries during import commit and undo,
/// preserving ledger triggers and session-context rules (D-055).
/// </summary>
public static class StatementImportDataOperations
{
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
