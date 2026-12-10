using Microsoft.EntityFrameworkCore;
using Shouldly;
using TrueTally.Core;
using TrueTally.Data.Entities;

namespace TrueTally.Data.Tests;

public sealed class Stage3SchemaTests(LocalDbDatabaseFixture fixture)
    : LocalDbTestBase(fixture)
{
    private static readonly DateTimeOffset SampleNow = new(2026, 12, 10, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Stage3_tables_and_transfer_link_matched_amount_persist_valid_rows()
    {
        await using var db = CreateDbContext();

        var account = new AccountEntity
        {
            Kind = AccountKinds.CreditCard,
            Name = "Axis Card Test",
            Institution = Institutions.Axis,
            Currency = "INR",
            OpeningDate = new DateOnly(2026, 1, 1),
            OpeningBalance = 0m,
            IsSpendingAccount = true,
            CreatedAt = SampleNow,
            UpdatedAt = SampleNow,
        };
        db.Accounts.Add(account);

        var session = new ImportSessionEntity
        {
            StartedAt = SampleNow,
            EndedAt = SampleNow.AddMinutes(22),
            TargetMonth = "2026-11",
            DocumentsCount = 3,
        };
        db.ImportSessions.Add(session);
        await db.SaveChangesAsync();

        db.MonthCloses.Add(new MonthCloseEntity
        {
            YearMonth = "2026-11",
            State = MonthCloseStates.Closed,
            ClosedAt = SampleNow.AddMinutes(22),
            ImportSessionId = session.Id,
        });

        db.CoverageExemptions.Add(new CoverageExemptionEntity
        {
            AccountId = account.Id,
            YearMonth = "2026-11",
            Reason = "No statement this cycle",
        });

        var fromKey = new string('a', 64);
        var toKey = new string('b', 64);
        db.TransferLinks.Add(new TransferLinkEntity
        {
            Kind = TransferKinds.LoanGiven,
            FromAccountId = account.Id,
            FromLineKey = fromKey,
            ToAccountId = account.Id,
            ToLineKey = toKey,
            State = TransferStates.Confirmed,
            MatchedOn = TransferMatchedOn.Manual,
            MatchedAmount = 750.50m,
            DecidedAt = SampleNow,
            CreatedAt = SampleNow,
            UpdatedAt = SampleNow,
        });

        await db.SaveChangesAsync();

        var savedClose = await db.MonthCloses.SingleAsync(x => x.YearMonth == "2026-11");
        savedClose.State.ShouldBe(MonthCloseStates.Closed);
        savedClose.ImportSessionId.ShouldBe(session.Id);

        var savedExemption = await db.CoverageExemptions.SingleAsync(x => x.AccountId == account.Id && x.YearMonth == "2026-11");
        savedExemption.Reason.ShouldBe("No statement this cycle");

        var savedLink = await db.TransferLinks.SingleAsync(x => x.FromLineKey == fromKey);
        savedLink.MatchedAmount.ShouldBe(750.50m);
    }

    [Theory]
    [InlineData("2026-1", MonthCloseStates.Open)]
    [InlineData("2026-11", "bogus")]
    public async Task Month_closes_rejects_invalid_year_month_or_state(string yearMonth, string state)
    {
        await using var db = CreateDbContext();

        db.MonthCloses.Add(new MonthCloseEntity
        {
            YearMonth = yearMonth,
            State = state,
        });

        await Should.ThrowAsync<DbUpdateException>(() => db.SaveChangesAsync());
    }

    [Theory]
    [InlineData("2026-1", 0)]
    [InlineData("2026-11", -1)]
    public async Task Import_sessions_rejects_invalid_target_month_or_negative_count(string targetMonth, int documentsCount)
    {
        await using var db = CreateDbContext();

        db.ImportSessions.Add(new ImportSessionEntity
        {
            StartedAt = SampleNow,
            TargetMonth = targetMonth,
            DocumentsCount = documentsCount,
        });

        await Should.ThrowAsync<DbUpdateException>(() => db.SaveChangesAsync());
    }

    [Fact]
    public async Task Coverage_exemptions_rejects_invalid_year_month_and_restricts_account_delete()
    {
        await using var db = CreateDbContext();

        var account = new AccountEntity
        {
            Kind = AccountKinds.CreditCard,
            Name = "Exemption Card",
            Institution = Institutions.SbiCard,
            Currency = "INR",
            OpeningDate = new DateOnly(2026, 1, 1),
            OpeningBalance = 0m,
            IsSpendingAccount = true,
            CreatedAt = SampleNow,
            UpdatedAt = SampleNow,
        };
        db.Accounts.Add(account);
        await db.SaveChangesAsync();

        await using (var badDb = CreateDbContext())
        {
            badDb.CoverageExemptions.Add(new CoverageExemptionEntity
            {
                AccountId = account.Id,
                YearMonth = "26-11",
            });
            await Should.ThrowAsync<DbUpdateException>(() => badDb.SaveChangesAsync());
        }

        db.CoverageExemptions.Add(new CoverageExemptionEntity
        {
            AccountId = account.Id,
            YearMonth = "2026-10",
            Reason = "Dormant",
        });
        await db.SaveChangesAsync();

        await using var deleteDb = CreateDbContext();
        await Should.ThrowAsync<Microsoft.Data.SqlClient.SqlException>(
            () => deleteDb.Accounts.Where(a => a.Id == account.Id).ExecuteDeleteAsync());
    }

    [Fact]
    public async Task Transfer_links_rejects_non_positive_matched_amount()
    {
        await using var db = CreateDbContext();

        db.TransferLinks.Add(new TransferLinkEntity
        {
            Kind = TransferKinds.LoanGiven,
            FromAccountId = 1,
            FromLineKey = new string('c', 64),
            State = TransferStates.Unmatched,
            MatchedAmount = 0m,
            CreatedAt = SampleNow,
            UpdatedAt = SampleNow,
        });

        await Should.ThrowAsync<DbUpdateException>(() => db.SaveChangesAsync());
    }
}
