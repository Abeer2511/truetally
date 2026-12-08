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
}
