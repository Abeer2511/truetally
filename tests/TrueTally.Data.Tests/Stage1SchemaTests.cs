using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Shouldly;
using TrueTally.Core;
using TrueTally.Data.Entities;

namespace TrueTally.Data.Tests;

public sealed class Stage1SchemaTests(LocalDbDatabaseFixture fixture)
    : LocalDbTestBase(fixture)
{
    private static readonly DateOnly SampleDate = new(2026, 11, 1);
    private static readonly DateTimeOffset SampleNow = new(2026, 11, 1, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Migration_creates_only_stage1_tables_in_tt_schema_and_all_seeds()
    {
        await using var db = CreateDbContext();

        var tables = await db.Database
            .SqlQueryRaw<string>(
                "SELECT TABLE_NAME FROM INFORMATION_SCHEMA.TABLES WHERE TABLE_SCHEMA = 'tt' AND TABLE_TYPE = 'BASE TABLE' ORDER BY TABLE_NAME")
            .ToListAsync();

        string[] expectedTables =
        [
            "accounts",
            "audit_log",
            "backup_runs",
            "categories",
            "counterparties",
            "counterparty_rule_splits",
            "counterparty_rules",
            "coverage_exemptions",
            "entries",
            "extraction_reviews",
            "fixed_deposits",
            "import_sessions",
            "instrument_cost_allocations",
            "instruments",
            "insurance_policies",
            "jobs",
            "label_splits",
            "labels",
            "llm_calls",
            "loans",
            "month_closes",
            "postings",
            "settings",
            "sips",
            "source_document_contents",
            "source_documents",
            "staged_statement_lines",
            "staged_statement_sections",
            "statement_line_sources",
            "statement_lines",
            "statement_periods",
            "transfer_links",
            "valuation_snapshots",
        ];

        tables.ShouldBe(expectedTables);

        var clearingNames = await db.Accounts
            .Where(a => a.Kind == AccountKinds.Clearing)
            .Select(a => a.Name)
            .OrderBy(n => n)
            .ToListAsync();
        clearingNames.ShouldBe(
        [
            SystemNames.CardPaymentsInTransitAccount,
            SystemNames.SalaryClearingAccount,
            SystemNames.TransfersInTransitAccount,
        ]);

        var categories = await db.Categories.ToListAsync();
        categories.Count.ShouldBe(30);
        categories.Where(c => c.IsSystem).Select(c => c.Name).OrderBy(n => n).ShouldBe(
        [
            SystemNames.CashNotItemisedCategory,
            SystemNames.IncomeTaxCategory,
            SystemNames.OpeningBalanceCategory,
            SystemNames.ProfessionalTaxCategory,
            SystemNames.SalaryCategory,
            SystemNames.UnclassifiedCategory,
        ]);

        var counterparties = await db.Counterparties.OrderBy(c => c.DisplayName).ToListAsync();
        counterparties.Select(c => c.DisplayName).ShouldBe(["ATM", "CRED"]);

        var rules = await db.CounterpartyRules.Where(r => r.IsSystem).OrderBy(r => r.Id).ToListAsync();
        rules.Count.ShouldBe(3);

        var settingKeys = await db.Settings.Select(s => s.Key).OrderBy(k => k).ToListAsync();
        settingKeys.ShouldBe(
        [
            "analytics.split_50_30_20",
            "llm.max_input_tokens_per_doc",
            "llm.monthly_cap_usd",
            "llm.warn_ratio",
            "session.idle_minutes",
        ]);
    }

    [Fact]
    public async Task Unique_keys_reject_duplicates_while_allowing_distinct_keys()
    {
        var graph = await CreateBaselineGraphAsync("uk");

        await AssertInsertFailsAsync(db =>
            db.Accounts.Add(NewAccount($"Acc-{graph.Tag}-1", AccountKinds.Savings)));

        await AssertInsertFailsAsync(db =>
            db.Categories.Add(new CategoryEntity
            {
                Kind = CategoryKinds.Expense,
                Name = "Groceries",
                DefaultBucket = Buckets.Need,
            }));

        await AssertInsertFailsAsync(db =>
            db.SourceDocuments.Add(NewDocument(graph.Sha1, DocTypes.SbiStatement, graph.Account1Id)));

        await AssertInsertFailsAsync(db =>
            db.StatementPeriods.Add(new StatementPeriodEntity
            {
                AccountId = graph.Account1Id,
                DocumentId = graph.Doc1Id,
                PeriodStart = SampleDate,
                PeriodEnd = SampleDate.AddDays(10),
                OpeningBalance = 0m,
                ClosingBalance = 100m,
            }));

        await AssertInsertFailsAsync(db =>
            db.StatementLines.Add(NewLine(graph.Account1Id, graph.Key1, graph.Doc1Id)));

        await AssertInsertFailsAsync(db =>
            db.StatementLineSources.Add(new StatementLineSourceEntity
            {
                StatementLineId = graph.Line1Id,
                DocumentId = graph.Doc1Id,
                Page = 1,
                RowOnPage = 1,
            }));

        // entries.statement_line_id: unique when not null, multiple NULLs allowed
        await AssertInsertFailsAsync(db =>
            db.Entries.Add(NewEntry("entry dup", statementLineId: graph.Line1Id)));

        await using (var db = CreateDbContext())
        {
            db.Entries.Add(NewEntry("manual 1", origin: EntryOrigins.Manual, kind: EntryKinds.Adjustment));
            db.Entries.Add(NewEntry("manual 2", origin: EntryOrigins.Manual, kind: EntryKinds.Adjustment));
            await db.SaveChangesAsync();
        }

        // labels: (account_id, line_key, source) unique, different source allowed
        await AssertInsertFailsAsync(db =>
            db.Labels.Add(NewLabel(graph.Account1Id, graph.Key1, LabelSources.Manual)));

        await using (var db = CreateDbContext())
        {
            db.Labels.Add(NewLabel(graph.Account1Id, graph.Key1, LabelSources.Llm));
            await db.SaveChangesAsync();
        }

        // transfer_links: duplicate unmatched (null, null) and duplicate paired both fail
        await AssertInsertFailsAsync(db =>
            db.TransferLinks.Add(new TransferLinkEntity
            {
                Kind = TransferKinds.OwnAccount,
                FromAccountId = graph.Account1Id,
                FromLineKey = graph.Key1,
                State = TransferStates.Unmatched,
            }));

        await AssertInsertFailsAsync(db =>
            db.TransferLinks.Add(new TransferLinkEntity
            {
                Kind = TransferKinds.OwnAccount,
                FromAccountId = graph.Account1Id,
                FromLineKey = graph.Key1,
                ToAccountId = graph.Account2Id,
                ToLineKey = graph.Key2,
                State = TransferStates.Suggested,
            }));

        await AssertInsertFailsAsync(db =>
            db.Settings.Add(new SettingEntity
            {
                Key = "session.idle_minutes",
                ValueJson = "15",
            }));
    }

    [Fact]
    public async Task Check_constraints_reject_all_invalid_values()
    {
        var graph = await CreateBaselineGraphAsync("ck");

        // accounts
        await AssertInsertFailsAsync(db => db.Accounts.Add(NewAccount($"bad-kind-{graph.Tag}", kind: "crypto")));
        await AssertInsertFailsAsync(db => db.Accounts.Add(NewAccount($"bad-inst-{graph.Tag}", institution: "hdfc")));
        await AssertInsertFailsAsync(db => db.Accounts.Add(NewAccount($"bad-curr-{graph.Tag}", currency: "IN")));
        await AssertInsertFailsAsync(db => db.Accounts.Add(NewAccount($"bad-due0-{graph.Tag}", dueDay: 0)));
        await AssertInsertFailsAsync(db => db.Accounts.Add(NewAccount($"bad-due32-{graph.Tag}", dueDay: 32)));
        await AssertInsertFailsAsync(db => db.Accounts.Add(NewAccount($"bad-mat-savings-{graph.Tag}", kind: AccountKinds.Savings, maturityDate: SampleDate.AddDays(30))));
        await AssertInsertFailsAsync(db => db.Accounts.Add(NewAccount($"bad-mat-eq-{graph.Tag}", kind: AccountKinds.Rd, maturityDate: SampleDate)));
        await AssertInsertFailsAsync(db => db.Accounts.Add(NewAccount($"bad-mat-lt-{graph.Tag}", kind: AccountKinds.Fd, maturityDate: SampleDate.AddDays(-1))));
        await AssertInsertFailsAsync(db => db.Accounts.Add(NewAccount($"bad-rate-sav-{graph.Tag}", kind: AccountKinds.Savings, annualRatePercent: 7.0m)));
        await AssertInsertFailsAsync(db => db.Accounts.Add(NewAccount($"bad-rate-hi-{graph.Tag}", kind: AccountKinds.Fd, maturityDate: SampleDate.AddDays(30), annualRatePercent: 100.01m)));
        await AssertInsertFailsAsync(db => db.Accounts.Add(NewAccount($"bad-rate-neg-{graph.Tag}", kind: AccountKinds.Fd, maturityDate: SampleDate.AddDays(30), annualRatePercent: -0.01m)));
        await AssertInsertFailsAsync(db => db.Accounts.Add(NewAccount($"bad-poi-sav-{graph.Tag}", kind: AccountKinds.Savings, principalOrInstalment: 1000m)));
        await AssertInsertFailsAsync(db => db.Accounts.Add(NewAccount($"bad-poi-zero-{graph.Tag}", kind: AccountKinds.Rd, maturityDate: SampleDate.AddDays(30), principalOrInstalment: 0m)));
        await AssertInsertFailsAsync(db => db.Accounts.Add(NewAccount($"bad-matamt-sav-{graph.Tag}", kind: AccountKinds.Savings, maturityAmount: 1000m)));
        await AssertInsertFailsAsync(db => db.Accounts.Add(NewAccount($"bad-matamt-zero-{graph.Tag}", kind: AccountKinds.Fd, maturityDate: SampleDate.AddDays(30), maturityAmount: 0m)));
        await AssertInsertFailsAsync(db => db.Accounts.Add(NewAccount($"bad-loangrp-{graph.Tag}", kind: AccountKinds.Savings, loanGroup: "Friend loan")));

        await using (var validLoanDb = CreateDbContext())
        {
            validLoanDb.Accounts.Add(NewAccount($"ok-loangrp-{graph.Tag}", kind: AccountKinds.MoneyLent, institution: Institutions.Self, loanGroup: "Friend loan"));
            await validLoanDb.SaveChangesAsync();
        }

        // categories
        await AssertInsertFailsAsync(db => db.Categories.Add(new CategoryEntity
        {
            Kind = "bad",
            Name = $"bad-cat-{graph.Tag}",
            DefaultBucket = Buckets.None,
        }));
        await AssertInsertFailsAsync(db => db.Categories.Add(new CategoryEntity
        {
            Kind = CategoryKinds.Expense,
            Name = $"bad-bkt-{graph.Tag}",
            DefaultBucket = "lux",
        }));
        await AssertInsertFailsAsync(db => db.Categories.Add(new CategoryEntity
        {
            Kind = CategoryKinds.Income,
            Name = $"bad-inc-bkt-{graph.Tag}",
            DefaultBucket = Buckets.Need,
        }));
        await AssertSqlFailsAsync(
            $"UPDATE tt.categories SET parent_id = id WHERE id = 10;");

        // source_documents
        await AssertInsertFailsAsync(db => db.SourceDocuments.Add(NewDocument(RandomSha(graph.Tag, 11), docType: "bad")));
        await AssertInsertFailsAsync(db => db.SourceDocuments.Add(NewDocument(RandomSha(graph.Tag, 12), status: "bad")));
        await AssertInsertFailsAsync(db => db.SourceDocuments.Add(NewDocument(RandomSha(graph.Tag, 13), sizeBytes: -1)));
        await AssertInsertFailsAsync(db => db.SourceDocuments.Add(NewDocument(RandomSha(graph.Tag, 14), pageCount: 0)));
        await AssertInsertFailsAsync(db => db.SourceDocuments.Add(NewDocument(RandomSha(graph.Tag, 15), selectedDocType: "bad")));
        await AssertInsertFailsAsync(db => db.SourceDocuments.Add(NewDocument(RandomSha(graph.Tag, 16), detectedDocType: "bad")));

        // statement_periods
        await AssertInsertFailsAsync(db => db.StatementPeriods.Add(new StatementPeriodEntity
        {
            AccountId = graph.Account2Id,
            DocumentId = graph.Doc1Id,
            PeriodStart = SampleDate.AddDays(5),
            PeriodEnd = SampleDate,
            OpeningBalance = 0m,
            ClosingBalance = 0m,
        }));

        // statement_lines
        await AssertInsertFailsAsync(db => db.StatementLines.Add(NewLine(graph.Account2Id, "short", graph.Doc1Id)));
        await AssertInsertFailsAsync(db => db.StatementLines.Add(NewLine(graph.Account2Id, MakeKey("a", graph.Tag), graph.Doc1Id, amount: 0m)));
        await AssertInsertFailsAsync(db => db.StatementLines.Add(NewLine(graph.Account2Id, MakeKey("b", graph.Tag), graph.Doc1Id, direction: "X")));
        await AssertInsertFailsAsync(db => db.StatementLines.Add(NewLine(graph.Account2Id, MakeKey("c", graph.Tag), graph.Doc1Id, currency: "IN")));
        await AssertInsertFailsAsync(db => db.StatementLines.Add(NewLine(graph.Account2Id, MakeKey("d", graph.Tag), graph.Doc1Id, occurrence: 0)));
        await AssertInsertFailsAsync(db => db.StatementLines.Add(NewLine(graph.Account2Id, MakeKey("e", graph.Tag), graph.Doc1Id, channel: "wire")));
        await AssertInsertFailsAsync(db => db.StatementLines.Add(NewLine(graph.Account2Id, MakeKey("f", graph.Tag), graph.Doc1Id, upiKind: "BAD")));

        // statement_line_sources
        await AssertInsertFailsAsync(db => db.StatementLineSources.Add(new StatementLineSourceEntity
        {
            StatementLineId = graph.Line1Id,
            DocumentId = graph.Doc2Id,
            Page = 0,
            RowOnPage = 1,
        }));
        await AssertInsertFailsAsync(db => db.StatementLineSources.Add(new StatementLineSourceEntity
        {
            StatementLineId = graph.Line1Id,
            DocumentId = graph.Doc2Id,
            Page = 1,
            RowOnPage = 0,
        }));

        // entries
        await AssertInsertFailsAsync(db => db.Entries.Add(NewEntry("bad kind", kind: "bad")));
        await AssertInsertFailsAsync(db => db.Entries.Add(NewEntry("bad origin", origin: "bad")));
        await AssertSqlFailsAsync(
            $"UPDATE tt.entries SET reverses_entry_id = id WHERE id = {graph.Entry1Id};");

        // postings
        await AssertInsertFailsAsync(db => db.Postings.Add(new PostingEntity
        {
            EntryId = graph.Entry1Id,
            Amount = 100m,
        }));
        await AssertInsertFailsAsync(db => db.Postings.Add(new PostingEntity
        {
            EntryId = graph.Entry1Id,
            AccountId = graph.Account1Id,
            CategoryId = 11,
            Amount = 100m,
        }));
        await AssertInsertFailsAsync(db => db.Postings.Add(new PostingEntity
        {
            EntryId = graph.Entry1Id,
            AccountId = graph.Account1Id,
            Amount = 0m,
        }));
        await AssertInsertFailsAsync(db => db.Postings.Add(new PostingEntity
        {
            EntryId = graph.Entry1Id,
            AccountId = graph.Account1Id,
            Amount = 100m,
            OriginalAmount = 1.25m,
            OriginalCurrency = "USD",
        }));
        await AssertInsertFailsAsync(db => db.Postings.Add(new PostingEntity
        {
            EntryId = graph.Entry1Id,
            AccountId = graph.Account1Id,
            Amount = 100m,
            OriginalAmount = 1.25m,
            OriginalCurrency = "US",
            FxRate = 84m,
        }));
        await AssertInsertFailsAsync(db => db.Postings.Add(new PostingEntity
        {
            EntryId = graph.Entry1Id,
            AccountId = graph.Account1Id,
            Amount = 100m,
            OriginalAmount = 1.25m,
            OriginalCurrency = "USD",
            FxRate = 0m,
        }));
        await AssertInsertFailsAsync(db => db.Postings.Add(new PostingEntity
        {
            EntryId = graph.Entry1Id,
            AccountId = graph.Account1Id,
            Amount = 100m,
            FxSource = "bad",
        }));
        await AssertInsertFailsAsync(db => db.Postings.Add(new PostingEntity
        {
            EntryId = graph.Entry1Id,
            CategoryId = 11,
            Amount = 100m,
            BucketOverride = "bad",
        }));

        // counterparties
        await AssertInsertFailsAsync(db => db.Counterparties.Add(new CounterpartyEntity
        {
            DisplayName = "Bad",
            Kind = "bad",
        }));
        await AssertInsertFailsAsync(db => db.Counterparties.Add(new CounterpartyEntity
        {
            DisplayName = "Bad",
            Kind = CounterpartyKinds.Merchant,
            DefaultBucket = "bad",
        }));
        await AssertInsertFailsAsync(db => db.Counterparties.Add(new CounterpartyEntity
        {
            DisplayName = "Bad",
            Kind = CounterpartyKinds.Merchant,
            DefaultEntryKind = EntryKinds.Adjustment,
        }));

        // counterparty_rules
        await AssertInsertFailsAsync(db => db.CounterpartyRules.Add(new CounterpartyRuleEntity
        {
            CounterpartyId = 1,
            MatchField = "bad",
            Pattern = "x",
            Priority = 10,
        }));
        await AssertInsertFailsAsync(db => db.CounterpartyRules.Add(new CounterpartyRuleEntity
        {
            CounterpartyId = 1,
            MatchField = RuleMatchFields.Channel,
            Pattern = "upi",
            Direction = "X",
            Priority = 10,
        }));

        // labels
        await AssertInsertFailsAsync(db => db.Labels.Add(NewLabel(graph.Account1Id, "short", LabelSources.Manual)));
        await AssertInsertFailsAsync(db => db.Labels.Add(NewLabel(graph.Account1Id, MakeKey("g", graph.Tag), LabelSources.Manual, entryKind: "bad")));
        await AssertInsertFailsAsync(db => db.Labels.Add(NewLabel(graph.Account1Id, MakeKey("h", graph.Tag), LabelSources.Manual, bucket: "bad")));
        await AssertInsertFailsAsync(db => db.Labels.Add(NewLabel(graph.Account1Id, MakeKey("i", graph.Tag), "bad")));

        // label_splits
        await AssertInsertFailsAsync(db => db.LabelSplits.Add(new LabelSplitEntity
        {
            LabelId = graph.Label1Id,
            Amount = 50m,
        }));
        await AssertInsertFailsAsync(db => db.LabelSplits.Add(new LabelSplitEntity
        {
            LabelId = graph.Label1Id,
            CategoryId = 11,
            AccountId = graph.Account1Id,
            Amount = 50m,
        }));
        await AssertInsertFailsAsync(db => db.LabelSplits.Add(new LabelSplitEntity
        {
            LabelId = graph.Label1Id,
            CategoryId = 11,
            Amount = 0m,
        }));
        await AssertInsertFailsAsync(db => db.LabelSplits.Add(new LabelSplitEntity
        {
            LabelId = graph.Label1Id,
            CategoryId = 11,
            Amount = 50m,
            Bucket = "bad",
        }));

        // transfer_links
        await AssertInsertFailsAsync(db => db.TransferLinks.Add(new TransferLinkEntity
        {
            Kind = "bad",
            FromAccountId = graph.Account2Id,
            FromLineKey = MakeKey("j", graph.Tag),
            State = TransferStates.Unmatched,
        }));
        await AssertInsertFailsAsync(db => db.TransferLinks.Add(new TransferLinkEntity
        {
            Kind = TransferKinds.OwnAccount,
            FromAccountId = graph.Account2Id,
            FromLineKey = "short",
            State = TransferStates.Unmatched,
        }));
        await AssertInsertFailsAsync(db => db.TransferLinks.Add(new TransferLinkEntity
        {
            Kind = TransferKinds.OwnAccount,
            FromAccountId = graph.Account2Id,
            FromLineKey = MakeKey("k", graph.Tag),
            ToAccountId = graph.Account1Id,
            ToLineKey = "short",
            State = TransferStates.Suggested,
        }));
        await AssertInsertFailsAsync(db => db.TransferLinks.Add(new TransferLinkEntity
        {
            Kind = TransferKinds.OwnAccount,
            FromAccountId = graph.Account2Id,
            FromLineKey = MakeKey("l", graph.Tag),
            ToAccountId = graph.Account1Id,
            ToLineKey = null,
            State = TransferStates.Suggested,
        }));
        await AssertInsertFailsAsync(db => db.TransferLinks.Add(new TransferLinkEntity
        {
            Kind = TransferKinds.OwnAccount,
            FromAccountId = graph.Account2Id,
            FromLineKey = MakeKey("m", graph.Tag),
            ToAccountId = null,
            ToLineKey = MakeKey("n", graph.Tag),
            State = TransferStates.Suggested,
        }));
        await AssertInsertFailsAsync(db => db.TransferLinks.Add(new TransferLinkEntity
        {
            Kind = TransferKinds.OwnAccount,
            FromAccountId = graph.Account2Id,
            FromLineKey = MakeKey("o", graph.Tag),
            State = "bad",
        }));
        await AssertInsertFailsAsync(db => db.TransferLinks.Add(new TransferLinkEntity
        {
            Kind = TransferKinds.OwnAccount,
            FromAccountId = graph.Account2Id,
            FromLineKey = MakeKey("p", graph.Tag),
            State = TransferStates.Unmatched,
            MatchedOn = "bad",
        }));

        // audit_log
        await AssertInsertFailsAsync(db => db.AuditLog.Add(new AuditLogEntity
        {
            At = SampleNow,
            Actor = "bad",
            Action = "test",
            SubjectTable = "entries",
            SubjectId = "1",
        }));

        // jobs
        await AssertInsertFailsAsync(db => db.Jobs.Add(new JobEntity
        {
            Kind = "bad",
            Status = JobStatuses.Pending,
        }));
        await AssertInsertFailsAsync(db => db.Jobs.Add(new JobEntity
        {
            Kind = JobKinds.Backup,
            Status = "bad",
        }));

        // backup_runs
        await AssertInsertFailsAsync(db => db.BackupRuns.Add(new BackupRunEntity
        {
            Reason = "bad",
            StartedAt = SampleNow,
            Status = BackupStatuses.Running,
        }));
        await AssertInsertFailsAsync(db => db.BackupRuns.Add(new BackupRunEntity
        {
            Reason = BackupReasons.Manual,
            StartedAt = SampleNow,
            Status = "bad",
        }));
        await AssertInsertFailsAsync(db => db.BackupRuns.Add(new BackupRunEntity
        {
            Reason = BackupReasons.Manual,
            StartedAt = SampleNow,
            Status = BackupStatuses.Done,
            SizeBytes = -1,
        }));
    }

    [Fact]
    public async Task Label_deletion_cascades_to_label_splits_while_other_fks_restrict()
    {
        var graph = await CreateBaselineGraphAsync("fk");

        await using (var db = CreateDbContext())
        {
            db.LabelSplits.Add(new LabelSplitEntity
            {
                LabelId = graph.Label1Id,
                CategoryId = 11,
                Amount = 50.00m,
            });
            await db.SaveChangesAsync();
        }

        // Restrict: deleting an account referenced by statement_lines fails
        await using (var db = CreateDbContext())
        {
            var account = await db.Accounts.SingleAsync(a => a.Id == graph.Account1Id);
            db.Accounts.Remove(account);
            await Should.ThrowAsync<DbUpdateException>(() => db.SaveChangesAsync());
        }

        // Cascade: deleting a label removes its label_splits
        await using (var db = CreateDbContext())
        {
            var label = await db.Labels.SingleAsync(l => l.Id == graph.Label1Id);
            db.Labels.Remove(label);
            await db.SaveChangesAsync();

            (await db.LabelSplits.AnyAsync(s => s.LabelId == graph.Label1Id)).ShouldBeFalse();
        }
    }

    [Fact]
    public async Task Source_document_contents_round_trips_bytes_with_matching_sha256_and_restricts_parent_delete()
    {
        var payload = new byte[70_000];
        RandomNumberGenerator.Fill(payload);
        var sha = SHA256.HashData(payload);

        int docId;
        await using (var db = CreateDbContext())
        {
            var doc = NewDocument(sha, DocTypes.SbiStatement, sizeBytes: payload.Length);
            db.SourceDocuments.Add(doc);
            await db.SaveChangesAsync();
            docId = doc.Id;

            db.SourceDocumentContents.Add(new SourceDocumentContentEntity
            {
                SourceDocumentId = docId,
                Content = payload,
            });
            await db.SaveChangesAsync();
        }

        await using (var db = CreateDbContext())
        {
            var stored = await db.SourceDocumentContents
                .AsNoTracking()
                .SingleAsync(c => c.SourceDocumentId == docId);
            stored.Content.ShouldBe(payload);
            SHA256.HashData(stored.Content).ShouldBe(sha);

            var doc = await db.SourceDocuments.SingleAsync(d => d.Id == docId);
            db.SourceDocuments.Remove(doc);
            await Should.ThrowAsync<DbUpdateException>(() => db.SaveChangesAsync());
        }
    }

    [Fact]
    public async Task Source_document_contents_rejects_missing_source_document_id_on_foreign_key()
    {
        await AssertInsertFailsAsync(db => db.SourceDocumentContents.Add(new SourceDocumentContentEntity
        {
            SourceDocumentId = 999_999,
            Content = [1, 2, 3, 4],
        }));
    }

    private async Task AssertInsertFailsAsync(Action<TrueTallyDbContext> stageInvalidEntity)
    {
        await using var db = CreateDbContext();
        stageInvalidEntity(db);
        await Should.ThrowAsync<DbUpdateException>(() => db.SaveChangesAsync());
    }

    private async Task AssertSqlFailsAsync(string sql)
    {
        await using var db = CreateDbContext();
        await Should.ThrowAsync<Exception>(() => db.Database.ExecuteSqlRawAsync(sql));
    }

    private async Task<BaselineGraph> CreateBaselineGraphAsync(string tag)
    {
        await using var db = CreateDbContext();

        var acc1 = NewAccount($"Acc-{tag}-1", AccountKinds.Savings);
        var acc2 = NewAccount($"Acc-{tag}-2", AccountKinds.CreditCard);
        db.Accounts.AddRange(acc1, acc2);
        await db.SaveChangesAsync();

        var sha1 = RandomSha(tag, 1);
        var sha2 = RandomSha(tag, 2);
        var doc1 = NewDocument(sha1, DocTypes.SbiStatement, acc1.Id);
        var doc2 = NewDocument(sha2, DocTypes.AxisStatement, acc2.Id);
        db.SourceDocuments.AddRange(doc1, doc2);
        await db.SaveChangesAsync();

        db.StatementPeriods.Add(new StatementPeriodEntity
        {
            AccountId = acc1.Id,
            DocumentId = doc1.Id,
            PeriodStart = SampleDate,
            PeriodEnd = SampleDate.AddDays(15),
            OpeningBalance = 1000m,
            ClosingBalance = 900m,
        });

        var key1 = MakeKey("1", tag);
        var key2 = MakeKey("2", tag);
        var line1 = NewLine(acc1.Id, key1, doc1.Id);
        db.StatementLines.Add(line1);
        await db.SaveChangesAsync();

        db.StatementLineSources.Add(new StatementLineSourceEntity
        {
            StatementLineId = line1.Id,
            DocumentId = doc1.Id,
            Page = 1,
            RowOnPage = 1,
        });

        var entry1 = NewEntry($"Entry {tag}", statementLineId: line1.Id);
        db.Entries.Add(entry1);

        var label1 = NewLabel(acc1.Id, key1, LabelSources.Manual);
        db.Labels.Add(label1);

        db.TransferLinks.AddRange(
            new TransferLinkEntity
            {
                Kind = TransferKinds.OwnAccount,
                FromAccountId = acc1.Id,
                FromLineKey = key1,
                State = TransferStates.Unmatched,
            },
            new TransferLinkEntity
            {
                Kind = TransferKinds.OwnAccount,
                FromAccountId = acc1.Id,
                FromLineKey = key1,
                ToAccountId = acc2.Id,
                ToLineKey = key2,
                State = TransferStates.Suggested,
            });

        await db.SaveChangesAsync();

        return new BaselineGraph(tag, acc1.Id, acc2.Id, doc1.Id, doc2.Id, sha1, key1, key2, line1.Id, entry1.Id, label1.Id);
    }

    private static AccountEntity NewAccount(
        string name,
        string kind = AccountKinds.Savings,
        string institution = Institutions.Sbi,
        string currency = "INR",
        byte? dueDay = null,
        DateOnly? maturityDate = null,
        decimal? annualRatePercent = null,
        decimal? principalOrInstalment = null,
        decimal? maturityAmount = null,
        string? loanGroup = null) => new()
        {
            Kind = kind,
            Name = name,
            LoanGroup = loanGroup,
            Institution = institution,
            Currency = currency,
            OpeningDate = SampleDate,
            MaturityDate = maturityDate,
            AnnualRatePercent = annualRatePercent,
            PrincipalOrInstalment = principalOrInstalment,
            MaturityAmount = maturityAmount,
            OpeningBalance = 0m,
            IsSpendingAccount = kind is AccountKinds.Savings or AccountKinds.CreditCard,
            StatementDueDay = dueDay,
        };

    private static SourceDocumentEntity NewDocument(
        byte[] sha,
        string docType = DocTypes.SbiStatement,
        int? accountId = null,
        string status = DocumentStatuses.Parsed,
        int sizeBytes = 1024,
        short? pageCount = 1,
        string? selectedDocType = null,
        string? detectedDocType = null) => new()
        {
            Sha256 = sha,
            DocType = docType,
            SelectedDocType = selectedDocType,
            DetectedDocType = detectedDocType,
            AccountId = accountId,
            OriginalFilename = "fixture.pdf",
            SizeBytes = sizeBytes,
            PageCount = pageCount,
            Status = status,
            ReceivedAt = SampleNow,
        };

    private static StatementLineEntity NewLine(
        int accountId,
        string lineKey,
        int firstDocumentId,
        decimal amount = 100.00m,
        string direction = LineDirections.Debit,
        string currency = "INR",
        byte occurrence = 1,
        string channel = Channels.Upi,
        string? upiKind = null) => new()
        {
            AccountId = accountId,
            LineKey = lineKey,
            PostingDate = SampleDate,
            Amount = amount,
            Direction = direction,
            Currency = currency,
            Occurrence = occurrence,
            Description = "Sample line",
            Channel = channel,
            UpiKind = upiKind,
            ParserName = "test",
            ParserVersion = "1.0",
            FirstDocumentId = firstDocumentId,
        };

    private static EntryEntity NewEntry(
        string description,
        string kind = EntryKinds.Unclassified,
        string origin = EntryOrigins.Derived,
        long? statementLineId = null) => new()
        {
            EntryDate = SampleDate,
            Kind = kind,
            Origin = origin,
            Description = description,
            StatementLineId = statementLineId,
        };

    private static LabelEntity NewLabel(
        int accountId,
        string lineKey,
        string source,
        string? entryKind = null,
        string? bucket = null) => new()
        {
            AccountId = accountId,
            LineKey = lineKey,
            Source = source,
            EntryKind = entryKind,
            Bucket = bucket,
        };

    private static byte[] RandomSha(string tag, byte seed)
    {
        var bytes = new byte[32];
        bytes[0] = (byte)tag[0];
        bytes[1] = (byte)tag[^1];
        bytes[31] = seed;
        return bytes;
    }

    private static string MakeKey(string prefix, string tag) =>
        $"{prefix}{tag}".PadRight(64, '0')[..64];

    private sealed record BaselineGraph(
        string Tag,
        int Account1Id,
        int Account2Id,
        int Doc1Id,
        int Doc2Id,
        byte[] Sha1,
        string Key1,
        string Key2,
        long Line1Id,
        long Entry1Id,
        int Label1Id);
}
