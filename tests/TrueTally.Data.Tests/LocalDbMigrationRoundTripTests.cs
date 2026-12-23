using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Shouldly;
using TrueTally.Core;
using TrueTally.Data.Entities;

namespace TrueTally.Data.Tests;

public sealed class LocalDbMigrationRoundTripTests(LocalDbDatabaseFixture fixture)
    : LocalDbTestBase(fixture)
{
    [Fact]
    public async Task Shared_fixture_creates_localdb_database_and_applies_all_migrations()
    {
        Fixture.DatabaseName.ShouldStartWith("tt_test_");
        var builder = LocalDbGuard.EnsureLocalDb(Fixture.ConnectionString);
        builder.DataSource.ShouldBe(@"(localdb)\MSSQLLocalDB", StringCompareShould.IgnoreCase);

        await using var db = CreateDbContext();
        (await db.Database.CanConnectAsync()).ShouldBeTrue();

        var applied = (await db.Database.GetAppliedMigrationsAsync()).ToList();
        var pending = (await db.Database.GetPendingMigrationsAsync()).ToList();

        applied.ShouldContain(m => m.EndsWith("_InitialEmpty", StringComparison.Ordinal));
        applied.ShouldContain(m => m.EndsWith("_Stage1Schema", StringComparison.Ordinal));
        applied.ShouldContain(m => m.EndsWith("_LedgerTriggers", StringComparison.Ordinal));
        applied.ShouldContain(m => m.EndsWith("_SimplifyDocumentStorage", StringComparison.Ordinal));
        applied.ShouldContain(m => m.EndsWith("_AddBackupMirrorAndExternalConfirmation", StringComparison.Ordinal));
        applied.ShouldContain(m => m.EndsWith("_AddDocumentStagingAndRejectDetail", StringComparison.Ordinal));
        applied.ShouldContain(m => m.EndsWith("_Stage3Schema", StringComparison.Ordinal));
        applied.ShouldContain(m => m.EndsWith("_AddCounterpartyRuleAmount", StringComparison.Ordinal));
        applied.ShouldContain(m => m.EndsWith("_AddStatementRoundingAdjustments", StringComparison.Ordinal));
        applied.ShouldContain(m => m.EndsWith("_Stage4Schema", StringComparison.Ordinal));
        applied.ShouldContain(m => m.EndsWith("_AccountMaturityDate", StringComparison.Ordinal));
        applied.ShouldContain(m => m.EndsWith("_CardImportAndDepositUx", StringComparison.Ordinal));
        applied.ShouldContain(m => m.EndsWith("_AllowUnusedAccountOpeningCleanup", StringComparison.Ordinal));
        applied.ShouldContain(m => m.EndsWith("_AddAccountLoanGroup", StringComparison.Ordinal));
        applied.ShouldContain(m => m.EndsWith("_AllowManualEntriesResetCleanup", StringComparison.Ordinal));
        applied.ShouldContain(m => m.EndsWith("_AddMutualFundSips", StringComparison.Ordinal));
        applied.ShouldContain(m => m.EndsWith("_AddCounterpartyRuleSplits", StringComparison.Ordinal));
        applied.ShouldContain(m => m.EndsWith("_AddPortfolioCostAndInstrumentTags", StringComparison.Ordinal));
        pending.ShouldBeEmpty();
    }

    [Fact]
    public async Task Migrations_round_trip_from_empty_through_stage1_and_back()
    {
        var isolatedFixture = new LocalDbDatabaseFixture();
        try
        {
            await using var db = isolatedFixture.CreateDbContext();
            var migrator = db.GetService<IMigrator>();

            var allMigrations = db.Database.GetMigrations().ToList();
            var initialEmpty = allMigrations.Single(m => m.EndsWith("_InitialEmpty", StringComparison.Ordinal));
            var stage1 = allMigrations.Single(m => m.EndsWith("_Stage1Schema", StringComparison.Ordinal));
            var triggers = allMigrations.Single(m => m.EndsWith("_LedgerTriggers", StringComparison.Ordinal));
            var simplify = allMigrations.Single(m => m.EndsWith("_SimplifyDocumentStorage", StringComparison.Ordinal));
            var backupMirror = allMigrations.Single(m => m.EndsWith("_AddBackupMirrorAndExternalConfirmation", StringComparison.Ordinal));
            var staging = allMigrations.Single(m => m.EndsWith("_AddDocumentStagingAndRejectDetail", StringComparison.Ordinal));
            var stage3 = allMigrations.Single(m => m.EndsWith("_Stage3Schema", StringComparison.Ordinal));
            var refineCred = allMigrations.Single(m => m.EndsWith("_RefineCredSeedRule", StringComparison.Ordinal));
            var ruleAmount = allMigrations.Single(m => m.EndsWith("_AddCounterpartyRuleAmount", StringComparison.Ordinal));
            var roundingAdjustments = allMigrations.Single(m => m.EndsWith("_AddStatementRoundingAdjustments", StringComparison.Ordinal));
            var stage4 = allMigrations.Single(m => m.EndsWith("_Stage4Schema", StringComparison.Ordinal));
            var accountMaturityDate = allMigrations.Single(m => m.EndsWith("_AccountMaturityDate", StringComparison.Ordinal));
            var cardImportAndDepositUx = allMigrations.Single(m => m.EndsWith("_CardImportAndDepositUx", StringComparison.Ordinal));
            var allowUnusedAccountCleanup = allMigrations.Single(m => m.EndsWith("_AllowUnusedAccountOpeningCleanup", StringComparison.Ordinal));
            var addAccountLoanGroup = allMigrations.Single(m => m.EndsWith("_AddAccountLoanGroup", StringComparison.Ordinal));
            var allowManualEntriesResetCleanup = allMigrations.Single(m => m.EndsWith("_AllowManualEntriesResetCleanup", StringComparison.Ordinal));
            var addMutualFundSips = allMigrations.Single(m => m.EndsWith("_AddMutualFundSips", StringComparison.Ordinal));
            var addCounterpartyRuleSplits = allMigrations.Single(m => m.EndsWith("_AddCounterpartyRuleSplits", StringComparison.Ordinal));
            var addChatKbLlmPurpose = allMigrations.Single(m => m.EndsWith("_AddChatKbLlmPurpose", StringComparison.Ordinal));
            var addPortfolioCostAndInstrumentTags = allMigrations.Single(m => m.EndsWith("_AddPortfolioCostAndInstrumentTags", StringComparison.Ordinal));

            await migrator.MigrateAsync(initialEmpty);
            (await db.Database.GetAppliedMigrationsAsync()).ShouldBe([initialEmpty]);

            await migrator.MigrateAsync(stage1);
            (await db.Database.GetAppliedMigrationsAsync()).ShouldBe([initialEmpty, stage1]);
            (await db.Accounts.CountAsync()).ShouldBe(3);
            (await db.Categories.CountAsync()).ShouldBe(30);

            await migrator.MigrateAsync(triggers);
            (await db.Database.GetAppliedMigrationsAsync()).ShouldBe([initialEmpty, stage1, triggers]);

            await migrator.MigrateAsync(simplify);
            (await db.Database.GetAppliedMigrationsAsync()).ShouldBe([initialEmpty, stage1, triggers, simplify]);

            await migrator.MigrateAsync(backupMirror);
            (await db.Database.GetAppliedMigrationsAsync()).ShouldBe([initialEmpty, stage1, triggers, simplify, backupMirror]);

            await migrator.MigrateAsync(staging);
            (await db.Database.GetAppliedMigrationsAsync()).ShouldBe([initialEmpty, stage1, triggers, simplify, backupMirror, staging]);

            await migrator.MigrateAsync(stage3);
            (await db.Database.GetAppliedMigrationsAsync()).ShouldBe([initialEmpty, stage1, triggers, simplify, backupMirror, staging, stage3]);

            await migrator.MigrateAsync(refineCred);
            (await db.Database.GetAppliedMigrationsAsync()).ShouldBe([initialEmpty, stage1, triggers, simplify, backupMirror, staging, stage3, refineCred]);

            await migrator.MigrateAsync(ruleAmount);
            (await db.Database.GetAppliedMigrationsAsync()).ShouldBe([initialEmpty, stage1, triggers, simplify, backupMirror, staging, stage3, refineCred, ruleAmount]);

            await migrator.MigrateAsync(roundingAdjustments);
            (await db.Database.GetAppliedMigrationsAsync()).ShouldBe([initialEmpty, stage1, triggers, simplify, backupMirror, staging, stage3, refineCred, ruleAmount, roundingAdjustments]);

            await migrator.MigrateAsync(stage4);
            (await db.Database.GetAppliedMigrationsAsync()).ShouldBe([initialEmpty, stage1, triggers, simplify, backupMirror, staging, stage3, refineCred, ruleAmount, roundingAdjustments, stage4]);

            await migrator.MigrateAsync(accountMaturityDate);
            (await db.Database.GetAppliedMigrationsAsync()).ShouldBe([initialEmpty, stage1, triggers, simplify, backupMirror, staging, stage3, refineCred, ruleAmount, roundingAdjustments, stage4, accountMaturityDate]);

            await migrator.MigrateAsync(cardImportAndDepositUx);
            (await db.Database.GetAppliedMigrationsAsync()).ShouldBe([initialEmpty, stage1, triggers, simplify, backupMirror, staging, stage3, refineCred, ruleAmount, roundingAdjustments, stage4, accountMaturityDate, cardImportAndDepositUx]);

            await migrator.MigrateAsync(allowUnusedAccountCleanup);
            (await db.Database.GetAppliedMigrationsAsync()).ShouldBe([initialEmpty, stage1, triggers, simplify, backupMirror, staging, stage3, refineCred, ruleAmount, roundingAdjustments, stage4, accountMaturityDate, cardImportAndDepositUx, allowUnusedAccountCleanup]);

            await migrator.MigrateAsync(addAccountLoanGroup);
            (await db.Database.GetAppliedMigrationsAsync()).ShouldBe([initialEmpty, stage1, triggers, simplify, backupMirror, staging, stage3, refineCred, ruleAmount, roundingAdjustments, stage4, accountMaturityDate, cardImportAndDepositUx, allowUnusedAccountCleanup, addAccountLoanGroup]);

            await migrator.MigrateAsync(allowManualEntriesResetCleanup);
            (await db.Database.GetAppliedMigrationsAsync()).ShouldBe([initialEmpty, stage1, triggers, simplify, backupMirror, staging, stage3, refineCred, ruleAmount, roundingAdjustments, stage4, accountMaturityDate, cardImportAndDepositUx, allowUnusedAccountCleanup, addAccountLoanGroup, allowManualEntriesResetCleanup]);

            await migrator.MigrateAsync(addMutualFundSips);
            (await db.Database.GetAppliedMigrationsAsync()).ShouldBe([initialEmpty, stage1, triggers, simplify, backupMirror, staging, stage3, refineCred, ruleAmount, roundingAdjustments, stage4, accountMaturityDate, cardImportAndDepositUx, allowUnusedAccountCleanup, addAccountLoanGroup, allowManualEntriesResetCleanup, addMutualFundSips]);

            await migrator.MigrateAsync(addCounterpartyRuleSplits);
            (await db.Database.GetAppliedMigrationsAsync()).ShouldBe([initialEmpty, stage1, triggers, simplify, backupMirror, staging, stage3, refineCred, ruleAmount, roundingAdjustments, stage4, accountMaturityDate, cardImportAndDepositUx, allowUnusedAccountCleanup, addAccountLoanGroup, allowManualEntriesResetCleanup, addMutualFundSips, addCounterpartyRuleSplits]);

            await migrator.MigrateAsync(addChatKbLlmPurpose);
            (await db.Database.GetAppliedMigrationsAsync()).ShouldBe([initialEmpty, stage1, triggers, simplify, backupMirror, staging, stage3, refineCred, ruleAmount, roundingAdjustments, stage4, accountMaturityDate, cardImportAndDepositUx, allowUnusedAccountCleanup, addAccountLoanGroup, allowManualEntriesResetCleanup, addMutualFundSips, addCounterpartyRuleSplits, addChatKbLlmPurpose]);

            await migrator.MigrateAsync(addPortfolioCostAndInstrumentTags);
            (await db.Database.GetAppliedMigrationsAsync()).ShouldBe([initialEmpty, stage1, triggers, simplify, backupMirror, staging, stage3, refineCred, ruleAmount, roundingAdjustments, stage4, accountMaturityDate, cardImportAndDepositUx, allowUnusedAccountCleanup, addAccountLoanGroup, allowManualEntriesResetCleanup, addMutualFundSips, addCounterpartyRuleSplits, addChatKbLlmPurpose, addPortfolioCostAndInstrumentTags]);

            await migrator.MigrateAsync("0");
            (await db.Database.GetAppliedMigrationsAsync()).ShouldBeEmpty();

            await migrator.MigrateAsync();
            (await db.Database.GetAppliedMigrationsAsync()).ShouldBe([initialEmpty, stage1, triggers, simplify, backupMirror, staging, stage3, refineCred, ruleAmount, roundingAdjustments, stage4, accountMaturityDate, cardImportAndDepositUx, allowUnusedAccountCleanup, addAccountLoanGroup, allowManualEntriesResetCleanup, addMutualFundSips, addCounterpartyRuleSplits, addChatKbLlmPurpose, addPortfolioCostAndInstrumentTags]);
        }
        finally
        {
            await isolatedFixture.DisposeAsync();
        }
    }

    [Fact]
    public async Task Fixture_lifecycle_creates_and_drops_database_on_localdb()
    {
        var isolatedFixture = new LocalDbDatabaseFixture();
        var masterConnectionString = LocalDbGuard.BuildLocalDbConnectionString("master");
        LocalDbGuard.EnsureLocalDb(masterConnectionString);

        try
        {
            await isolatedFixture.InitializeAsync();
            (await DatabaseExistsAsync(masterConnectionString, isolatedFixture.DatabaseName)).ShouldBeTrue();
        }
        finally
        {
            await isolatedFixture.DisposeAsync();
        }

        (await DatabaseExistsAsync(masterConnectionString, isolatedFixture.DatabaseName)).ShouldBeFalse();
    }

    [Fact]
    public async Task Simplify_document_storage_migration_preserves_source_documents_and_round_trips()
    {
        var isolatedFixture = new LocalDbDatabaseFixture();
        try
        {
            await using var db = isolatedFixture.CreateDbContext();
            var migrator = db.GetService<IMigrator>();

            var allMigrations = db.Database.GetMigrations().ToList();
            var triggers = allMigrations.Single(m => m.EndsWith("_LedgerTriggers", StringComparison.Ordinal));
            var simplify = allMigrations.Single(m => m.EndsWith("_SimplifyDocumentStorage", StringComparison.Ordinal));

            await migrator.MigrateAsync(triggers);

            // Seed synthetic source_documents and document_passwords on the previous migration.
            await db.Database.ExecuteSqlRawAsync("""
                INSERT INTO [tt].[source_documents]
                    ([sha256], [doc_type], [account_id], [original_filename], [stored_path], [size_bytes], [page_count], [status], [received_at])
                VALUES
                    (0x0101010101010101010101010101010101010101010101010101010101010101, 'sbi_statement', NULL, N'sbi-nov.pdf', N'documents/doc1.enc', 1024, 2, 'parsed', '2026-11-30T10:00:00Z'),
                    (0x0202020202020202020202020202020202020202020202020202020202020202, 'axis_statement', NULL, N'axis-nov.pdf', N'documents/doc2.enc', 2048, 3, 'received', '2026-12-01T10:00:00Z');
                """);

            await db.Database.ExecuteSqlRawAsync("""
                INSERT INTO [tt].[document_passwords] ([institution], [protected_value])
                VALUES ('sbi', 0x01020304);
                """);

            var preCount = await db.Database
                .SqlQueryRaw<int>("SELECT COUNT(*) AS [Value] FROM [tt].[source_documents]")
                .SingleAsync();
            preCount.ShouldBe(2);

            // Migrate UP -> SimplifyDocumentStorage
            await migrator.MigrateAsync(simplify);

            (await db.SourceDocuments.CountAsync()).ShouldBe(2);
            (await TableExistsAsync(db, "source_document_contents")).ShouldBeTrue();
            (await TableExistsAsync(db, "document_passwords")).ShouldBeFalse();
            (await ColumnExistsAsync(db, "source_documents", "stored_path")).ShouldBeFalse();

            // Migrate DOWN -> back to LedgerTriggers
            await migrator.MigrateAsync(triggers);

            var downCount = await db.Database
                .SqlQueryRaw<int>("SELECT COUNT(*) AS [Value] FROM [tt].[source_documents]")
                .SingleAsync();
            downCount.ShouldBe(2);
            (await TableExistsAsync(db, "source_document_contents")).ShouldBeFalse();
            (await TableExistsAsync(db, "document_passwords")).ShouldBeTrue();
            (await ColumnExistsAsync(db, "source_documents", "stored_path")).ShouldBeTrue();

            var restoredStoredPath = await db.Database
                .SqlQueryRaw<string>("SELECT TOP 1 [stored_path] AS [Value] FROM [tt].[source_documents] ORDER BY [id]")
                .SingleAsync();
            restoredStoredPath.ShouldBe(string.Empty);

            // Check constraint on restored document_passwords table is active.
            await Should.ThrowAsync<SqlException>(() =>
                db.Database.ExecuteSqlRawAsync(
                    "INSERT INTO [tt].[document_passwords] ([institution], [protected_value]) VALUES ('bad_inst', 0x01);"));

            // Migrate UP again -> SimplifyDocumentStorage
            await migrator.MigrateAsync(simplify);

            var docCount = await db.Database
                .SqlQueryRaw<int>("SELECT COUNT(*) AS [Value] FROM [tt].[source_documents]")
                .SingleAsync();
            docCount.ShouldBe(2);
            (await TableExistsAsync(db, "source_document_contents")).ShouldBeTrue();
            (await TableExistsAsync(db, "document_passwords")).ShouldBeFalse();
            (await ColumnExistsAsync(db, "source_documents", "stored_path")).ShouldBeFalse();

            var seededDocId = await db.Database
                .SqlQueryRaw<int>("SELECT TOP 1 [id] AS [Value] FROM [tt].[source_documents] ORDER BY [id]")
                .SingleAsync();
            db.SourceDocumentContents.Add(new SourceDocumentContentEntity
            {
                SourceDocumentId = seededDocId,
                Content = [10, 20, 30, 40],
            });
            await db.SaveChangesAsync();

            var savedContent = await db.SourceDocumentContents
                .AsNoTracking()
                .SingleAsync(c => c.SourceDocumentId == seededDocId);
            savedContent.Content.ShouldBe([10, 20, 30, 40]);
        }
        finally
        {
            await isolatedFixture.DisposeAsync();
        }
    }

    [Fact]
    public async Task Add_backup_mirror_and_external_confirmation_migration_preserves_backup_runs_and_round_trips()
    {
        var isolatedFixture = new LocalDbDatabaseFixture();
        try
        {
            await using var db = isolatedFixture.CreateDbContext();
            var migrator = db.GetService<IMigrator>();

            var allMigrations = db.Database.GetMigrations().ToList();
            var simplify = allMigrations.Single(m => m.EndsWith("_SimplifyDocumentStorage", StringComparison.Ordinal));
            var backupMirror = allMigrations.Single(m => m.EndsWith("_AddBackupMirrorAndExternalConfirmation", StringComparison.Ordinal));

            await migrator.MigrateAsync(simplify);

            await db.Database.ExecuteSqlRawAsync("""
                INSERT INTO [tt].[backup_runs]
                    ([reason], [started_at], [finished_at], [status], [file_name], [size_bytes], [copied_to_external])
                VALUES
                    ('manual', '2026-12-08T05:00:00Z', '2026-12-08T05:00:10Z', 'done', 'truetally-1.bak.enc', 4096, 1);
                """);

            await migrator.MigrateAsync(backupMirror);
            (await ColumnExistsAsync(db, "backup_runs", "copied_to_mirror")).ShouldBeTrue();
            (await ColumnExistsAsync(db, "backup_runs", "external_confirmed_at")).ShouldBeTrue();

            var runAfterUp = await db.BackupRuns.AsNoTracking().SingleAsync();
            runAfterUp.CopiedToMirror.ShouldBeFalse();
            runAfterUp.CopiedToExternal.ShouldBeTrue();
            runAfterUp.ExternalConfirmedAt.ShouldBeNull();

            await migrator.MigrateAsync(simplify);
            (await ColumnExistsAsync(db, "backup_runs", "copied_to_mirror")).ShouldBeFalse();
            (await ColumnExistsAsync(db, "backup_runs", "external_confirmed_at")).ShouldBeFalse();
            var countAfterDown = await db.Database
                .SqlQueryRaw<int>("SELECT COUNT(*) AS [Value] FROM [tt].[backup_runs]")
                .SingleAsync();
            countAfterDown.ShouldBe(1);

            await migrator.MigrateAsync(backupMirror);
            (await db.BackupRuns.AsNoTracking().CountAsync()).ShouldBe(1);
        }
        finally
        {
            await isolatedFixture.DisposeAsync();
        }
    }

    [Fact]
    public async Task Add_document_staging_and_reject_detail_migration_preserves_documents_and_round_trips()
    {
        var isolatedFixture = new LocalDbDatabaseFixture();
        try
        {
            await using var db = isolatedFixture.CreateDbContext();
            var migrator = db.GetService<IMigrator>();

            var allMigrations = db.Database.GetMigrations().ToList();
            var backupMirror = allMigrations.Single(m => m.EndsWith("_AddBackupMirrorAndExternalConfirmation", StringComparison.Ordinal));
            var staging = allMigrations.Single(m => m.EndsWith("_AddDocumentStagingAndRejectDetail", StringComparison.Ordinal));
            var stage3 = allMigrations.Single(m => m.EndsWith("_Stage3Schema", StringComparison.Ordinal));
            var refineCred = allMigrations.Single(m => m.EndsWith("_RefineCredSeedRule", StringComparison.Ordinal));
            var ruleAmount = allMigrations.Single(m => m.EndsWith("_AddCounterpartyRuleAmount", StringComparison.Ordinal));
            var roundingAdjustments = allMigrations.Single(m => m.EndsWith("_AddStatementRoundingAdjustments", StringComparison.Ordinal));
            var stage4 = allMigrations.Single(m => m.EndsWith("_Stage4Schema", StringComparison.Ordinal));
            var accountMaturityDate = allMigrations.Single(m => m.EndsWith("_AccountMaturityDate", StringComparison.Ordinal));
            var cardImportAndDepositUx = allMigrations.Single(m => m.EndsWith("_CardImportAndDepositUx", StringComparison.Ordinal));
            var allowUnusedAccountCleanup = allMigrations.Single(m => m.EndsWith("_AllowUnusedAccountOpeningCleanup", StringComparison.Ordinal));

            await migrator.MigrateAsync(backupMirror);
            await db.Database.ExecuteSqlRawAsync("""
                INSERT INTO [tt].[source_documents]
                    ([sha256], [doc_type], [original_filename], [size_bytes], [status], [received_at])
                VALUES
                    (0x11223344, 'sbi_statement', 'stmt.pdf', 1024, 'received', '2026-12-09T10:00:00Z');
                """);

            await migrator.MigrateAsync(staging);
            (await ColumnExistsAsync(db, "source_documents", "reject_detail")).ShouldBeTrue();
            (await TableExistsAsync(db, "staged_statement_sections")).ShouldBeTrue();
            (await TableExistsAsync(db, "staged_statement_lines")).ShouldBeTrue();

            var nullRejectCount = await db.Database
                .SqlQueryRaw<int>("SELECT COUNT(*) AS [Value] FROM [tt].[source_documents] WHERE [reject_detail] IS NULL")
                .SingleAsync();
            nullRejectCount.ShouldBe(1);

            await migrator.MigrateAsync(backupMirror);
            (await ColumnExistsAsync(db, "source_documents", "reject_detail")).ShouldBeFalse();
            (await TableExistsAsync(db, "staged_statement_sections")).ShouldBeFalse();
            (await TableExistsAsync(db, "staged_statement_lines")).ShouldBeFalse();

            var countAfterDown = await db.Database
                .SqlQueryRaw<int>("SELECT COUNT(*) AS [Value] FROM [tt].[source_documents]")
                .SingleAsync();
            countAfterDown.ShouldBe(1);

            await migrator.MigrateAsync(staging);
            (await ColumnExistsAsync(db, "source_documents", "reject_detail")).ShouldBeTrue();
            var countAfterUp = await db.Database
                .SqlQueryRaw<int>("SELECT COUNT(*) AS [Value] FROM [tt].[source_documents]")
                .SingleAsync();
            countAfterUp.ShouldBe(1);
        }
        finally
        {
            await isolatedFixture.DisposeAsync();
        }
    }

    [Fact]
    public async Task CardImportAndDepositUx_migration_preserves_data_and_round_trips()
    {
        var isolatedFixture = new LocalDbDatabaseFixture();
        try
        {
            await using var db = isolatedFixture.CreateDbContext();
            var migrator = db.GetService<IMigrator>();

            var allMigrations = db.Database.GetMigrations().ToList();
            var accountMaturityDate = allMigrations.Single(m => m.EndsWith("_AccountMaturityDate", StringComparison.Ordinal));
            var cardImportAndDepositUx = allMigrations.Single(m => m.EndsWith("_CardImportAndDepositUx", StringComparison.Ordinal));
            var allowUnusedAccountCleanup = allMigrations.Single(m => m.EndsWith("_AllowUnusedAccountOpeningCleanup", StringComparison.Ordinal));

            await migrator.MigrateAsync(accountMaturityDate);
            await db.Database.ExecuteSqlRawAsync("""
                INSERT INTO [tt].[accounts]
                    ([name], [kind], [institution], [currency], [opening_balance], [opening_date], [is_spending_account])
                VALUES
                    (N'HDFC FD', 'fd', 'self', 'INR', 100000.00, '2026-04-01', 0);

                INSERT INTO [tt].[source_documents]
                    ([sha256], [doc_type], [original_filename], [size_bytes], [status], [received_at])
                VALUES
                    (0x22334455, 'sbi_card', 'card.pdf', 2048, 'rejected', '2026-12-12T10:00:00Z');
                """);

            await migrator.MigrateAsync(cardImportAndDepositUx);
            (await ColumnExistsAsync(db, "accounts", "annual_rate_percent")).ShouldBeTrue();
            (await ColumnExistsAsync(db, "accounts", "principal_or_instalment")).ShouldBeTrue();
            (await ColumnExistsAsync(db, "accounts", "maturity_amount")).ShouldBeTrue();
            (await ColumnExistsAsync(db, "source_documents", "selected_doc_type")).ShouldBeTrue();
            (await ColumnExistsAsync(db, "source_documents", "detected_doc_type")).ShouldBeTrue();
            (await ColumnExistsAsync(db, "source_documents", "selected_account_id")).ShouldBeTrue();

            var account = await db.Accounts
                .AsNoTracking()
                .Where(a => a.Name == "HDFC FD")
                .Select(static a => new { a.AnnualRatePercent, a.PrincipalOrInstalment, a.MaturityAmount })
                .SingleAsync();
            account.AnnualRatePercent.ShouldBeNull();
            account.PrincipalOrInstalment.ShouldBeNull();
            account.MaturityAmount.ShouldBeNull();

            var doc = await db.SourceDocuments.AsNoTracking().SingleAsync();
            doc.SelectedDocType.ShouldBeNull();
            doc.DetectedDocType.ShouldBeNull();
            doc.SelectedAccountId.ShouldBeNull();

            await migrator.MigrateAsync(accountMaturityDate);
            (await ColumnExistsAsync(db, "accounts", "annual_rate_percent")).ShouldBeFalse();
            (await ColumnExistsAsync(db, "accounts", "principal_or_instalment")).ShouldBeFalse();
            (await ColumnExistsAsync(db, "accounts", "maturity_amount")).ShouldBeFalse();
            (await ColumnExistsAsync(db, "source_documents", "selected_doc_type")).ShouldBeFalse();
            (await ColumnExistsAsync(db, "source_documents", "detected_doc_type")).ShouldBeFalse();
            (await ColumnExistsAsync(db, "source_documents", "selected_account_id")).ShouldBeFalse();

            var fdCount = await db.Database
                .SqlQueryRaw<int>("SELECT COUNT(*) AS [Value] FROM [tt].[accounts] WHERE [name] = N'HDFC FD'")
                .SingleAsync();
            fdCount.ShouldBe(1);

            await migrator.MigrateAsync(cardImportAndDepositUx);
            (await db.Accounts.AsNoTracking().Where(a => a.Name == "HDFC FD").Select(static a => a.Id).CountAsync()).ShouldBe(1);
            (await db.SourceDocuments.AsNoTracking().CountAsync()).ShouldBe(1);
        }
        finally
        {
            await isolatedFixture.DisposeAsync();
        }
    }

    [Fact]
    public async Task AddAccountLoanGroup_migration_preserves_data_and_round_trips()
    {
        var isolatedFixture = new LocalDbDatabaseFixture();
        try
        {
            await using var db = isolatedFixture.CreateDbContext();
            var migrator = db.GetService<IMigrator>();

            var allMigrations = db.Database.GetMigrations().ToList();
            var allowUnusedAccountCleanup = allMigrations.Single(m => m.EndsWith("_AllowUnusedAccountOpeningCleanup", StringComparison.Ordinal));
            var addAccountLoanGroup = allMigrations.Single(m => m.EndsWith("_AddAccountLoanGroup", StringComparison.Ordinal));
            var allowManualEntriesResetCleanup = allMigrations.Single(m => m.EndsWith("_AllowManualEntriesResetCleanup", StringComparison.Ordinal));
            var addMutualFundSips = allMigrations.Single(m => m.EndsWith("_AddMutualFundSips", StringComparison.Ordinal));
            var addCounterpartyRuleSplits = allMigrations.Single(m => m.EndsWith("_AddCounterpartyRuleSplits", StringComparison.Ordinal));
            var addChatKbLlmPurpose = allMigrations.Single(m => m.EndsWith("_AddChatKbLlmPurpose", StringComparison.Ordinal));
            var addPortfolioCostAndInstrumentTags = allMigrations.Single(m => m.EndsWith("_AddPortfolioCostAndInstrumentTags", StringComparison.Ordinal));

            await migrator.MigrateAsync(allowUnusedAccountCleanup);
            await db.Database.ExecuteSqlRawAsync("""
                INSERT INTO [tt].[accounts]
                    ([name], [kind], [institution], [currency], [opening_balance], [opening_date], [is_spending_account])
                VALUES
                    (N'Rahul', 'money_lent', 'self', 'INR', 1500.00, '2026-04-01', 0);
                """);

            await migrator.MigrateAsync(addAccountLoanGroup);
            (await ColumnExistsAsync(db, "accounts", "loan_group")).ShouldBeTrue();

            var rahul = await db.Accounts.AsNoTracking().SingleAsync(a => a.Name == "Rahul");
            rahul.LoanGroup.ShouldBeNull();
            rahul.OpeningBalance.ShouldBe(1500.00m);

            await Should.ThrowAsync<SqlException>(() =>
                db.Database.ExecuteSqlRawAsync("""
                    INSERT INTO [tt].[accounts]
                        ([name], [kind], [loan_group], [institution], [currency], [opening_balance], [opening_date], [is_spending_account])
                    VALUES
                        (N'Bad Savings Group', 'savings', N'Friend loan', 'sbi', 'INR', 0.00, '2026-04-01', 1);
                    """));

            await migrator.MigrateAsync(allowUnusedAccountCleanup);
            (await ColumnExistsAsync(db, "accounts", "loan_group")).ShouldBeFalse();

            var countDown = await db.Database
                .SqlQueryRaw<int>("SELECT COUNT(*) AS [Value] FROM [tt].[accounts] WHERE [name] = N'Rahul'")
                .SingleAsync();
            countDown.ShouldBe(1);

            await migrator.MigrateAsync(addAccountLoanGroup);
            (await ColumnExistsAsync(db, "accounts", "loan_group")).ShouldBeTrue();
            (await db.Accounts.AsNoTracking().CountAsync(a => a.Name == "Rahul")).ShouldBe(1);
        }
        finally
        {
            await isolatedFixture.DisposeAsync();
        }
    }

    private static async Task<bool> TableExistsAsync(TrueTallyDbContext db, string tableName)
    {
        var count = await db.Database
            .SqlQueryRaw<int>(
                "SELECT COUNT(*) AS [Value] FROM INFORMATION_SCHEMA.TABLES WHERE TABLE_SCHEMA = 'tt' AND TABLE_NAME = {0}",
                tableName)
            .SingleAsync();
        return count == 1;
    }

    private static async Task<bool> ColumnExistsAsync(TrueTallyDbContext db, string tableName, string columnName)
    {
        var count = await db.Database
            .SqlQueryRaw<int>(
                "SELECT COUNT(*) AS [Value] FROM INFORMATION_SCHEMA.COLUMNS WHERE TABLE_SCHEMA = 'tt' AND TABLE_NAME = {0} AND COLUMN_NAME = {1}",
                tableName,
                columnName)
            .SingleAsync();
        return count == 1;
    }

    private static async Task<bool> DatabaseExistsAsync(string masterConnectionString, string databaseName)
    {
        LocalDbGuard.EnsureLocalDb(masterConnectionString);
        await using var conn = new SqlConnection(masterConnectionString);
        await conn.OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM sys.databases WHERE name = @name;";
        cmd.Parameters.AddWithValue("@name", databaseName);
        var count = Convert.ToInt32(await cmd.ExecuteScalarAsync(), System.Globalization.CultureInfo.InvariantCulture);
        return count > 0;
    }
}
