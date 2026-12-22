using Microsoft.EntityFrameworkCore;
using TrueTally.Core;
using TrueTally.Data.Entities;

namespace TrueTally.Data;

/// <summary>
/// Shared ledger persistence helpers for account creation and opening-balance entries.
/// </summary>
public static class AccountLedgerOperations
{
    public static async Task PostOpeningBalanceEntryAsync(
        TrueTallyDbContext db,
        AccountEntity account,
        Money delta,
        string description,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(account);

        var equityCategory = await db.Categories
            .AsNoTracking()
            .SingleAsync(
                static c => c.Kind == CategoryKinds.Equity && c.Name == SystemNames.OpeningBalanceCategory,
                cancellationToken)
            .ConfigureAwait(false);

        var built = EntryBuilder
            .Create(account.OpeningDate, EntryKinds.OpeningBalance, EntryOrigins.Manual, description)
            .AddAccountPosting(account.Id, account.Kind, delta)
            .AddCategoryPosting(
                equityCategory.Id,
                equityCategory.Kind,
                equityCategory.Name,
                LedgerSignConventions.OpeningBalanceEquityPosting(delta))
            .Build();

        var entry = new EntryEntity
        {
            EntryDate = built.EntryDate,
            Kind = built.Kind,
            Origin = built.Origin,
            Description = built.Description,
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
    }

    public static async Task DeleteUnusedOpeningBalanceEntriesAsync(
        TrueTallyDbContext db,
        int accountId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);

        var openingEntries = await db.Entries
            .Where(e => e.Kind == EntryKinds.OpeningBalance
                && e.Origin == EntryOrigins.Manual
                && db.Postings.Any(p => p.EntryId == e.Id && p.AccountId == accountId))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        if (openingEntries.Count == 0)
        {
            return;
        }

        await db.Database
            .ExecuteSqlInterpolatedAsync(
                $"EXEC sys.sp_set_session_context @key = N'tt.cleanup_account_opening', @value = {accountId};",
                cancellationToken)
            .ConfigureAwait(false);

        try
        {
            db.Entries.RemoveRange(openingEntries);
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            await db.Database
                .ExecuteSqlRawAsync(
                    "EXEC sys.sp_set_session_context @key = N'tt.cleanup_account_opening', @value = NULL;",
                    CancellationToken.None)
                .ConfigureAwait(false);
        }
    }

    public static async Task<int> DeleteAllManualEntriesForResetAsync(
        TrueTallyDbContext db,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);

        await db.Entries
            .Where(static e => e.ReversesEntryId != null)
            .ExecuteUpdateAsync(
                static setters => setters.SetProperty(static e => e.ReversesEntryId, static _ => (long?)null),
                cancellationToken)
            .ConfigureAwait(false);

        await db.Database
            .ExecuteSqlRawAsync(
                "EXEC sys.sp_set_session_context @key = N'tt.reset_manual_entries', @value = 1;",
                cancellationToken)
            .ConfigureAwait(false);

        try
        {
            return await db.Entries
                .Where(static e => e.Origin == EntryOrigins.Manual)
                .ExecuteDeleteAsync(cancellationToken)
                .ConfigureAwait(false);
        }
        finally
        {
            await db.Database
                .ExecuteSqlRawAsync(
                    "EXEC sys.sp_set_session_context @key = N'tt.reset_manual_entries', @value = NULL;",
                    CancellationToken.None)
                .ConfigureAwait(false);
        }
    }
}
