using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Shouldly;
using TrueTally.Core;
using TrueTally.Data.Entities;

namespace TrueTally.Data.Tests;

public sealed class LedgerTriggerTests(LocalDbDatabaseFixture fixture)
    : LocalDbTestBase(fixture)
{
    private static readonly DateOnly SampleDate = new(2026, 11, 20);
    private static readonly DateTimeOffset SampleNow = new(2026, 11, 20, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Posting_trigger_rejects_unbalanced_under_two_postings_direct_posted_insert_and_unpost()
    {
        var (accountId, _, _) = await SeedAccountAndLineAsync("post");

        // Direct insert with posted = 1 fails
        await using (var db = CreateDbContext())
        {
            db.Entries.Add(new EntryEntity
            {
                EntryDate = SampleDate,
                Kind = EntryKinds.Adjustment,
                Origin = EntryOrigins.Manual,
                Description = "Direct posted insert",
                Posted = true,
                PostedAt = SampleNow,
            });
            await Should.ThrowAsync<DbUpdateException>(() => db.SaveChangesAsync());
        }

        // Flipping posted 0 -> 1 with 0 postings fails
        long zeroPostEntryId;
        await using (var db = CreateDbContext())
        {
            var entry = NewUnpostedManualEntry("Zero postings");
            db.Entries.Add(entry);
            await db.SaveChangesAsync();
            zeroPostEntryId = entry.Id;

            entry.Posted = true;
            entry.PostedAt = SampleNow;
            await Should.ThrowAsync<DbUpdateException>(() => db.SaveChangesAsync());
        }

        // Flipping posted 0 -> 1 with 1 posting fails
        await using (var db = CreateDbContext())
        {
            db.Postings.Add(new PostingEntity { EntryId = zeroPostEntryId, AccountId = accountId, Amount = -100.00m });
            await db.SaveChangesAsync();

            var entry = await db.Entries.SingleAsync(e => e.Id == zeroPostEntryId);
            entry.Posted = true;
            await Should.ThrowAsync<DbUpdateException>(() => db.SaveChangesAsync());
        }

        // Flipping posted 0 -> 1 with unbalanced 2 postings fails
        await using (var db = CreateDbContext())
        {
            db.Postings.Add(new PostingEntity { EntryId = zeroPostEntryId, CategoryId = 11, Amount = 99.00m });
            await db.SaveChangesAsync();

            var entry = await db.Entries.SingleAsync(e => e.Id == zeroPostEntryId);
            entry.Posted = true;
            await Should.ThrowAsync<DbUpdateException>(() => db.SaveChangesAsync());
        }

        // Balancing postings allows posted 0 -> 1, and unposting 1 -> 0 fails
        await using (var db = CreateDbContext())
        {
            db.Postings.Add(new PostingEntity { EntryId = zeroPostEntryId, CategoryId = 11, Amount = 1.00m });
            await db.SaveChangesAsync();

            var entry = await db.Entries.SingleAsync(e => e.Id == zeroPostEntryId);
            entry.Posted = true;
            entry.PostedAt = SampleNow;
            await db.SaveChangesAsync();
        }

        await using (var db = CreateDbContext())
        {
            var entry = await db.Entries.SingleAsync(e => e.Id == zeroPostEntryId);
            entry.Posted = false;
            await Should.ThrowAsync<DbUpdateException>(() => db.SaveChangesAsync());
        }
    }

    [Fact]
    public async Task Posted_postings_cannot_be_inserted_updated_or_deleted()
    {
        var (accountId, _, _) = await SeedAccountAndLineAsync("lock");

        // Unposted postings CAN be modified freely before posting
        long entryId;
        long postingId;
        await using (var db = CreateDbContext())
        {
            var entry = NewUnpostedManualEntry("Editable draft");
            db.Entries.Add(entry);
            await db.SaveChangesAsync();
            entryId = entry.Id;

            var p1 = new PostingEntity { EntryId = entryId, AccountId = accountId, Amount = -100.00m };
            var p2 = new PostingEntity { EntryId = entryId, CategoryId = 11, Amount = 50.00m };
            db.Postings.AddRange(p1, p2);
            await db.SaveChangesAsync();
            postingId = p2.Id;

            p2.Amount = 100.00m;
            await db.SaveChangesAsync();

            entry.Posted = true;
            entry.PostedAt = SampleNow;
            await db.SaveChangesAsync();
        }

        // Inserting into posted entry fails
        await using (var db = CreateDbContext())
        {
            db.Postings.Add(new PostingEntity { EntryId = entryId, CategoryId = 11, Amount = 10.00m });
            await Should.ThrowAsync<DbUpdateException>(() => db.SaveChangesAsync());
        }

        // Updating a posted posting fails
        await using (var db = CreateDbContext())
        {
            var posting = await db.Postings.SingleAsync(p => p.Id == postingId);
            posting.Amount = 200.00m;
            await Should.ThrowAsync<DbUpdateException>(() => db.SaveChangesAsync());
        }

        // Deleting a posted posting directly fails
        await using (var db = CreateDbContext())
        {
            var posting = await db.Postings.SingleAsync(p => p.Id == postingId);
            db.Postings.Remove(posting);
            await Should.ThrowAsync<DbUpdateException>(() => db.SaveChangesAsync());
        }

        // Even setting tt.replace_derived to a manual entry id does not allow deleting its postings directly
        await using (var db = CreateDbContext())
        await using (var tx = await db.Database.BeginTransactionAsync())
        {
            await SetReplaceDerivedContextAsync(db, entryId);
            var posting = await db.Postings.SingleAsync(p => p.Id == postingId);
            db.Postings.Remove(posting);
            await Should.ThrowAsync<DbUpdateException>(() => db.SaveChangesAsync());
            await tx.RollbackAsync();
        }
    }

    [Fact]
    public async Task Statement_lines_cannot_be_updated()
    {
        var (_, _, lineId) = await SeedAccountAndLineAsync("line");

        await using (var db = CreateDbContext())
        {
            var line = await db.StatementLines.SingleAsync(l => l.Id == lineId);
            line.Description = "Tampered narration";
            await Should.ThrowAsync<DbUpdateException>(() => db.SaveChangesAsync());
        }

        await using (var db = CreateDbContext())
        {
            await Should.ThrowAsync<SqlException>(() =>
                db.Database.ExecuteSqlRawAsync(
                    "UPDATE tt.statement_lines SET amount = 999.00 WHERE id = {0};",
                    lineId));

            var line = await db.StatementLines.AsNoTracking().SingleAsync(l => l.Id == lineId);
            line.Description.ShouldBe("Sample narration");
            line.Amount.ShouldBe(250.00m);
        }
    }

    [Fact]
    public async Task Derived_entry_replacement_works_only_with_matching_session_context_and_never_on_manual_entries()
    {
        var (accountId, _, lineId) = await SeedAccountAndLineAsync("repl");

        long derivedEntryId;
        long manualEntryId;
        await using (var db = CreateDbContext())
        {
            var derived = new EntryEntity
            {
                EntryDate = SampleDate,
                Kind = EntryKinds.Unclassified,
                Origin = EntryOrigins.Derived,
                Description = "Unclassified line",
                StatementLineId = lineId,
            };
            var manual = NewUnpostedManualEntry("Manual entry");
            db.Entries.AddRange(derived, manual);
            await db.SaveChangesAsync();

            derivedEntryId = derived.Id;
            manualEntryId = manual.Id;

            db.Postings.AddRange(
                new PostingEntity { EntryId = derivedEntryId, AccountId = accountId, Amount = -250.00m },
                new PostingEntity { EntryId = derivedEntryId, CategoryId = 1, Amount = 250.00m },
                new PostingEntity { EntryId = manualEntryId, AccountId = accountId, Amount = -50.00m },
                new PostingEntity { EntryId = manualEntryId, CategoryId = 11, Amount = 50.00m });
            await db.SaveChangesAsync();

            derived.Posted = true;
            derived.PostedAt = SampleNow;
            manual.Posted = true;
            manual.PostedAt = SampleNow;
            await db.SaveChangesAsync();
        }

        // Delete derived entry without session context fails
        await using (var db = CreateDbContext())
        {
            var entry = await db.Entries.SingleAsync(e => e.Id == derivedEntryId);
            db.Entries.Remove(entry);
            await Should.ThrowAsync<DbUpdateException>(() => db.SaveChangesAsync());
        }

        // Delete derived entry with wrong session context id fails
        await using (var db = CreateDbContext())
        await using (var tx = await db.Database.BeginTransactionAsync())
        {
            await SetReplaceDerivedContextAsync(db, derivedEntryId + 999);
            var entry = await db.Entries.SingleAsync(e => e.Id == derivedEntryId);
            db.Entries.Remove(entry);
            await Should.ThrowAsync<DbUpdateException>(() => db.SaveChangesAsync());
            await tx.RollbackAsync();
        }

        // Delete manual entry even with matching session context fails
        await using (var db = CreateDbContext())
        await using (var tx = await db.Database.BeginTransactionAsync())
        {
            await SetReplaceDerivedContextAsync(db, manualEntryId);
            var manual = await db.Entries.SingleAsync(e => e.Id == manualEntryId);
            db.Entries.Remove(manual);
            await Should.ThrowAsync<DbUpdateException>(() => db.SaveChangesAsync());
            await tx.RollbackAsync();
        }

        // Delete derived entry with matching session context and insert replacement succeeds
        long replacementEntryId;
        await using (var db = CreateDbContext())
        await using (var tx = await db.Database.BeginTransactionAsync())
        {
            await SetReplaceDerivedContextAsync(db, derivedEntryId);

            var oldEntry = await db.Entries.SingleAsync(e => e.Id == derivedEntryId);
            db.Entries.Remove(oldEntry);
            await db.SaveChangesAsync();

            await ClearReplaceDerivedContextAsync(db);

            var replacement = new EntryEntity
            {
                EntryDate = SampleDate,
                Kind = EntryKinds.Spend,
                Origin = EntryOrigins.Derived,
                Description = "Groceries line",
                StatementLineId = lineId,
            };
            db.Entries.Add(replacement);
            await db.SaveChangesAsync();
            replacementEntryId = replacement.Id;

            db.Postings.AddRange(
                new PostingEntity { EntryId = replacementEntryId, AccountId = accountId, Amount = -250.00m },
                new PostingEntity { EntryId = replacementEntryId, CategoryId = 11, Amount = 250.00m });
            await db.SaveChangesAsync();

            replacement.Posted = true;
            replacement.PostedAt = SampleNow;
            await db.SaveChangesAsync();

            await tx.CommitAsync();
        }

        await using (var db = CreateDbContext())
        {
            (await db.Entries.AnyAsync(e => e.Id == derivedEntryId)).ShouldBeFalse();
            (await db.Postings.AnyAsync(p => p.EntryId == derivedEntryId)).ShouldBeFalse();

            var active = await db.Entries.SingleAsync(e => e.Id == replacementEntryId);
            active.Posted.ShouldBeTrue();
            active.Kind.ShouldBe(EntryKinds.Spend);
        }
    }

    [Fact]
    public async Task Migrating_from_stage1_to_ledger_triggers_preserves_counts_and_posting_sums()
    {
        var isolatedFixture = new LocalDbDatabaseFixture();
        try
        {
            await using (var db = isolatedFixture.CreateDbContext())
            {
                var migrator = db.GetService<IMigrator>();
                var stage1 = db.Database.GetMigrations().Single(m => m.EndsWith("_Stage1Schema", StringComparison.Ordinal));
                await migrator.MigrateAsync(stage1);

                await db.Database.ExecuteSqlRawAsync("""
                    INSERT INTO [tt].[accounts]
                        ([kind], [name], [institution], [currency], [opening_date], [opening_balance], [is_spending_account])
                    VALUES
                        ({0}, {1}, {2}, {3}, {4}, {5}, {6});
                    """,
                    AccountKinds.Savings,
                    "Mig-Test-SBI",
                    Institutions.Sbi,
                    "INR",
                    SampleDate,
                    0m,
                    true);

                var accountId = await db.Database
                    .SqlQueryRaw<int>("SELECT TOP 1 [id] AS [Value] FROM [tt].[accounts] WHERE [name] = N'Mig-Test-SBI'")
                    .SingleAsync();

                await db.Database.ExecuteSqlRawAsync("""
                    INSERT INTO [tt].[source_documents]
                        ([sha256], [doc_type], [account_id], [original_filename], [stored_path], [size_bytes], [page_count], [status], [received_at], [committed_at])
                    VALUES
                        ({0}, {1}, {2}, {3}, {4}, {5}, {6}, {7}, {8}, {9});
                    """,
                    Enumerable.Repeat((byte)0xAB, 32).ToArray(),
                    DocTypes.SbiStatement,
                    accountId,
                    "sbi.pdf",
                    "documents/sbi.enc",
                    512,
                    (short)1,
                    DocumentStatuses.Committed,
                    SampleNow,
                    SampleNow);

                var docId = await db.SourceDocuments
                    .OrderByDescending(d => d.Id)
                    .Select(d => d.Id)
                    .FirstAsync();

                var line = new StatementLineEntity
                {
                    AccountId = accountId,
                    LineKey = new string('a', 64),
                    PostingDate = SampleDate,
                    Amount = 1234.50m,
                    Direction = LineDirections.Debit,
                    Currency = "INR",
                    Occurrence = 1,
                    Description = "Synthetic line",
                    Channel = Channels.Upi,
                    ParserName = "test",
                    ParserVersion = "1.0",
                    FirstDocumentId = docId,
                };
                db.StatementLines.Add(line);
                await db.SaveChangesAsync();

                await db.Database.ExecuteSqlRawAsync("""
                    INSERT INTO [tt].[entries]
                        ([entry_date], [kind], [origin], [description], [statement_line_id], [posted])
                    VALUES
                        ({0}, {1}, {2}, {3}, {4}, 0);
                    """,
                    SampleDate,
                    EntryKinds.Spend,
                    EntryOrigins.Derived,
                    "Synthetic entry",
                    line.Id);

                var entryId = await db.Entries
                    .OrderByDescending(e => e.Id)
                    .Select(e => e.Id)
                    .FirstAsync();

                db.Postings.AddRange(
                    new PostingEntity { EntryId = entryId, AccountId = accountId, Amount = -1234.50m },
                    new PostingEntity { EntryId = entryId, CategoryId = 11, Amount = 1234.50m });
                await db.SaveChangesAsync();

                await db.Database.ExecuteSqlRawAsync(
                    "UPDATE [tt].[entries] SET [posted] = 1, [posted_at] = {0} WHERE [id] = {1};",
                    SampleNow,
                    entryId);
            }

            // Capture counts and totals before trigger migration
            int preAccounts;
            int preLines;
            int preEntries;
            int prePostings;
            decimal preAccountBalance;
            decimal preNetPostings;
            await using (var db = isolatedFixture.CreateDbContext())
            {
                preAccounts = await db.Accounts.CountAsync();
                preLines = await db.StatementLines.CountAsync();
                preEntries = await db.Entries.CountAsync();
                prePostings = await db.Postings.CountAsync();
                preAccountBalance = await db.Postings.Where(p => p.AccountId != null).SumAsync(p => p.Amount);
                preNetPostings = await db.Postings.SumAsync(p => p.Amount);

                await db.Database.MigrateAsync();
            }

            await using (var db = isolatedFixture.CreateDbContext())
            {
                (await db.Accounts.CountAsync()).ShouldBe(preAccounts);
                (await db.StatementLines.CountAsync()).ShouldBe(preLines);
                (await db.Entries.CountAsync()).ShouldBe(preEntries);
                (await db.Postings.CountAsync()).ShouldBe(prePostings);
                (await db.Postings.Where(p => p.AccountId != null).SumAsync(p => p.Amount)).ShouldBe(preAccountBalance);
                (await db.Postings.SumAsync(p => p.Amount)).ShouldBe(preNetPostings);

                // Verify triggers are now active after migrating forward
                await Should.ThrowAsync<SqlException>(() =>
                    db.Database.ExecuteSqlRawAsync("UPDATE tt.statement_lines SET description = 'changed';"));
            }
        }
        finally
        {
            await isolatedFixture.DisposeAsync();
        }
    }

    private async Task<(int AccountId, int DocId, long LineId)> SeedAccountAndLineAsync(string tag)
    {
        await using var db = CreateDbContext();

        var account = new AccountEntity
        {
            Kind = AccountKinds.Savings,
            Name = $"Trig-{tag}",
            Institution = Institutions.Sbi,
            Currency = "INR",
            OpeningDate = SampleDate,
            OpeningBalance = 0m,
            IsSpendingAccount = true,
        };
        db.Accounts.Add(account);
        await db.SaveChangesAsync();

        var sha = new byte[32];
        sha[0] = (byte)tag[0];
        sha[31] = (byte)tag[^1];
        var doc = new SourceDocumentEntity
        {
            Sha256 = sha,
            DocType = DocTypes.SbiStatement,
            AccountId = account.Id,
            OriginalFilename = $"{tag}.pdf",
            SizeBytes = 100,
            PageCount = 1,
            Status = DocumentStatuses.Committed,
            ReceivedAt = SampleNow,
            CommittedAt = SampleNow,
        };
        db.SourceDocuments.Add(doc);
        await db.SaveChangesAsync();

        var line = new StatementLineEntity
        {
            AccountId = account.Id,
            LineKey = tag.PadRight(64, '0')[..64],
            PostingDate = SampleDate,
            Amount = 250.00m,
            Direction = LineDirections.Debit,
            Currency = "INR",
            Occurrence = 1,
            Description = "Sample narration",
            Channel = Channels.Upi,
            ParserName = "test",
            ParserVersion = "1.0",
            FirstDocumentId = doc.Id,
        };
        db.StatementLines.Add(line);
        await db.SaveChangesAsync();

        return (account.Id, doc.Id, line.Id);
    }

    [Fact]
    public async Task Unused_account_opening_cleanup_works_only_when_unused_and_inside_delete_trigger()
    {
        int unusedAccountId;
        long unusedEntryId;
        await using (var db = CreateDbContext())
        {
            var account = new AccountEntity
            {
                Kind = AccountKinds.Savings,
                Name = "Trig-Unused-Cleanup",
                Institution = Institutions.Sbi,
                Currency = "INR",
                OpeningDate = SampleDate,
                OpeningBalance = 1500m,
                IsSpendingAccount = true,
            };
            db.Accounts.Add(account);
            await db.SaveChangesAsync();
            unusedAccountId = account.Id;

            await AccountLedgerOperations.PostOpeningBalanceEntryAsync(
                db,
                account,
                Money.Parse("1500.00"),
                "Opening balance",
                SampleNow,
                CancellationToken.None);

            unusedEntryId = await db.Entries
                .Where(e => e.Kind == EntryKinds.OpeningBalance
                    && db.Postings.Any(p => p.EntryId == e.Id && p.AccountId == unusedAccountId))
                .Select(static e => e.Id)
                .SingleAsync();
        }

        // Direct deletion of posted opening postings fails even when cleanup session context is set.
        await using (var db = CreateDbContext())
        await using (var tx = await db.Database.BeginTransactionAsync())
        {
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"EXEC sys.sp_set_session_context @key = N'tt.cleanup_account_opening', @value = {unusedAccountId};");
            var posting = await db.Postings.FirstAsync(p => p.EntryId == unusedEntryId);
            db.Postings.Remove(posting);
            await Should.ThrowAsync<DbUpdateException>(() => db.SaveChangesAsync());
            await tx.RollbackAsync();
        }

        // Deleting an unused opening_balance entry without cleanup context fails.
        await using (var db = CreateDbContext())
        {
            var entry = await db.Entries.SingleAsync(e => e.Id == unusedEntryId);
            db.Entries.Remove(entry);
            await Should.ThrowAsync<DbUpdateException>(() => db.SaveChangesAsync());
        }

        // Deleting an opening_balance entry for an account WITH statement lines fails even with cleanup context.
        var (usedAccountId, _, _) = await SeedAccountAndLineAsync("usedopen");
        long usedOpeningEntryId;
        await using (var db = CreateDbContext())
        {
            var usedAccount = await db.Accounts.SingleAsync(a => a.Id == usedAccountId);
            await AccountLedgerOperations.PostOpeningBalanceEntryAsync(
                db,
                usedAccount,
                Money.Parse("500.00"),
                "Opening balance",
                SampleNow,
                CancellationToken.None);

            usedOpeningEntryId = await db.Entries
                .Where(e => e.Kind == EntryKinds.OpeningBalance
                    && db.Postings.Any(p => p.EntryId == e.Id && p.AccountId == usedAccountId))
                .Select(static e => e.Id)
                .SingleAsync();
        }

        await using (var db = CreateDbContext())
        await using (var tx = await db.Database.BeginTransactionAsync())
        {
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"EXEC sys.sp_set_session_context @key = N'tt.cleanup_account_opening', @value = {usedAccountId};");
            var entry = await db.Entries.SingleAsync(e => e.Id == usedOpeningEntryId);
            db.Entries.Remove(entry);
            await Should.ThrowAsync<DbUpdateException>(() => db.SaveChangesAsync());
            await tx.RollbackAsync();
        }

        // Deleting unused account opening entries via AccountLedgerOperations succeeds atomically.
        await using (var db = CreateDbContext())
        await using (var tx = await db.Database.BeginTransactionAsync())
        {
            await AccountLedgerOperations.DeleteUnusedOpeningBalanceEntriesAsync(
                db,
                unusedAccountId,
                CancellationToken.None);
            await tx.CommitAsync();
        }

        await using (var db = CreateDbContext())
        {
            (await db.Entries.AnyAsync(e => e.Id == unusedEntryId)).ShouldBeFalse();
            (await db.Postings.AnyAsync(p => p.EntryId == unusedEntryId)).ShouldBeFalse();
        }
    }

    [Fact]
    public async Task Manual_entries_reset_cleanup_works_only_when_statements_and_derived_entries_are_empty()
    {
        var isolatedFixture = new LocalDbDatabaseFixture();
        try
        {
            await isolatedFixture.InitializeAsync();
            int accountId;
            int docId;
            long statementLineId;
            long derivedEntryId;
            long manualEntryId;
            long manualReversalId;
            long openingEntryId;

            await using (var db = isolatedFixture.CreateDbContext())
            {
                var account = new AccountEntity
                {
                    Kind = AccountKinds.Savings,
                    Name = "Trig-Reset-Manual",
                    Institution = Institutions.Sbi,
                    Currency = "INR",
                    OpeningDate = SampleDate,
                    OpeningBalance = 2000m,
                    IsSpendingAccount = true,
                };
                db.Accounts.Add(account);
                await db.SaveChangesAsync();
                accountId = account.Id;

                await AccountLedgerOperations.PostOpeningBalanceEntryAsync(
                    db,
                    account,
                    Money.Parse("2000.00"),
                    "Opening balance",
                    SampleNow,
                    CancellationToken.None);

                openingEntryId = await db.Entries
                    .Where(e => e.Kind == EntryKinds.OpeningBalance && e.Origin == EntryOrigins.Manual)
                    .Select(static e => e.Id)
                    .SingleAsync();

                var manual = NewUnpostedManualEntry("Manual spend");
                db.Entries.Add(manual);
                await db.SaveChangesAsync();
                manualEntryId = manual.Id;

                db.Postings.AddRange(
                    new PostingEntity { EntryId = manualEntryId, AccountId = accountId, Amount = -100m },
                    new PostingEntity { EntryId = manualEntryId, CategoryId = 11, Amount = 100m });
                await db.SaveChangesAsync();

                manual.Posted = true;
                manual.PostedAt = SampleNow;
                await db.SaveChangesAsync();

                var reversal = NewUnpostedManualEntry("Manual reversal");
                reversal.ReversesEntryId = manualEntryId;
                db.Entries.Add(reversal);
                await db.SaveChangesAsync();
                manualReversalId = reversal.Id;

                db.Postings.AddRange(
                    new PostingEntity { EntryId = manualReversalId, AccountId = accountId, Amount = 100m },
                    new PostingEntity { EntryId = manualReversalId, CategoryId = 11, Amount = -100m });
                await db.SaveChangesAsync();

                reversal.Posted = true;
                reversal.PostedAt = SampleNow;
                await db.SaveChangesAsync();

                var doc = new SourceDocumentEntity
                {
                    Sha256 = new byte[32],
                    DocType = DocTypes.SbiStatement,
                    AccountId = accountId,
                    OriginalFilename = "reset-trigger.pdf",
                    SizeBytes = 100,
                    PageCount = 1,
                    Status = DocumentStatuses.Committed,
                    ReceivedAt = SampleNow,
                    CommittedAt = SampleNow,
                };
                db.SourceDocuments.Add(doc);
                await db.SaveChangesAsync();
                docId = doc.Id;

                var line = new StatementLineEntity
                {
                    AccountId = accountId,
                    LineKey = "r".PadRight(64, '0'),
                    PostingDate = SampleDate,
                    Amount = 50m,
                    Direction = LineDirections.Debit,
                    Currency = "INR",
                    Occurrence = 1,
                    Description = "Sample line",
                    Channel = Channels.Upi,
                    ParserName = "test",
                    ParserVersion = "1.0",
                    FirstDocumentId = docId,
                };
                db.StatementLines.Add(line);
                await db.SaveChangesAsync();
                statementLineId = line.Id;

                var derived = new EntryEntity
                {
                    EntryDate = SampleDate,
                    Kind = EntryKinds.Unclassified,
                    Origin = EntryOrigins.Derived,
                    Description = "Derived line",
                    StatementLineId = statementLineId,
                    Posted = false,
                };
                db.Entries.Add(derived);
                await db.SaveChangesAsync();
                derivedEntryId = derived.Id;

                db.Postings.AddRange(
                    new PostingEntity { EntryId = derivedEntryId, AccountId = accountId, Amount = -50m },
                    new PostingEntity { EntryId = derivedEntryId, CategoryId = 11, Amount = 50m });
                await db.SaveChangesAsync();

                derived.Posted = true;
                derived.PostedAt = SampleNow;
                await db.SaveChangesAsync();
            }

            // Direct deletion of posted manual postings fails even when reset session context is set.
            await using (var db = isolatedFixture.CreateDbContext())
            await using (var tx = await db.Database.BeginTransactionAsync())
            {
                await db.Database.ExecuteSqlRawAsync(
                    "EXEC sys.sp_set_session_context @key = N'tt.reset_manual_entries', @value = 1;");
                var posting = await db.Postings.FirstAsync(p => p.EntryId == manualEntryId);
                db.Postings.Remove(posting);
                await Should.ThrowAsync<DbUpdateException>(() => db.SaveChangesAsync());
                await tx.RollbackAsync();
            }

            // Deleting manual entries fails when statement lines / derived entries still exist, even with reset context.
            await using (var db = isolatedFixture.CreateDbContext())
            await using (var tx = await db.Database.BeginTransactionAsync())
            {
                await Should.ThrowAsync<SqlException>(() =>
                    AccountLedgerOperations.DeleteAllManualEntriesForResetAsync(db, CancellationToken.None));
                await tx.RollbackAsync();
            }

            // Delete derived entry and statement line, then delete manual entries without context (must fail).
            await using (var db = isolatedFixture.CreateDbContext())
            await using (var tx = await db.Database.BeginTransactionAsync())
            {
                var derived = await db.Entries.SingleAsync(e => e.Id == derivedEntryId);
                await db.Database.ExecuteSqlInterpolatedAsync(
                    $"EXEC sys.sp_set_session_context @key = N'tt.replace_derived', @value = {derivedEntryId};");
                try
                {
                    db.Entries.Remove(derived);
                    await db.SaveChangesAsync();
                }
                finally
                {
                    await db.Database.ExecuteSqlRawAsync(
                        "EXEC sys.sp_set_session_context @key = N'tt.replace_derived', @value = NULL;");
                }

                await db.StatementLines.ExecuteDeleteAsync();
                await tx.CommitAsync();
            }

            await using (var db = isolatedFixture.CreateDbContext())
            {
                var manual = await db.Entries.SingleAsync(e => e.Id == manualEntryId);
                db.Entries.Remove(manual);
                await Should.ThrowAsync<DbUpdateException>(() => db.SaveChangesAsync());
            }

            // With statement tables and derived entries empty, DeleteAllManualEntriesForResetAsync clears all manual entries.
            await using (var db = isolatedFixture.CreateDbContext())
            await using (var tx = await db.Database.BeginTransactionAsync())
            {
                var deletedCount = await AccountLedgerOperations.DeleteAllManualEntriesForResetAsync(
                    db,
                    CancellationToken.None);
                deletedCount.ShouldBe(3);
                await tx.CommitAsync();
            }

            await using (var db = isolatedFixture.CreateDbContext())
            {
                (await db.Entries.CountAsync()).ShouldBe(0);
                (await db.Postings.CountAsync()).ShouldBe(0);
                (await db.Entries.AnyAsync(e => e.Id == openingEntryId || e.Id == manualEntryId || e.Id == manualReversalId)).ShouldBeFalse();
            }
        }
        finally
        {
            await isolatedFixture.DisposeAsync();
        }
    }

    private static EntryEntity NewUnpostedManualEntry(string description) => new()
    {
        EntryDate = SampleDate,
        Kind = EntryKinds.Adjustment,
        Origin = EntryOrigins.Manual,
        Description = description,
        Posted = false,
    };

    private static Task SetReplaceDerivedContextAsync(TrueTallyDbContext db, long entryId) =>
        db.Database.ExecuteSqlRawAsync(
            "EXEC sys.sp_set_session_context @key = N'tt.replace_derived', @value = {0};",
            entryId);

    private static Task ClearReplaceDerivedContextAsync(TrueTallyDbContext db) =>
        db.Database.ExecuteSqlRawAsync(
            "EXEC sys.sp_set_session_context @key = N'tt.replace_derived', @value = NULL;");
}
