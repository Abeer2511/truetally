using Microsoft.EntityFrameworkCore;
using TrueTally.Core;
using TrueTally.Data.Entities;

namespace TrueTally.Data.Configurations;

internal static class Stage1ModelConfiguration
{
    public static void ApplyStage1Configuration(this ModelBuilder modelBuilder)
    {
        ConfigureAccounts(modelBuilder);
        ConfigureCategories(modelBuilder);
        ConfigureSourceDocuments(modelBuilder);
        ConfigureSourceDocumentContents(modelBuilder);
        ConfigureStagedStatementSections(modelBuilder);
        ConfigureStagedStatementLines(modelBuilder);
        ConfigureStatementPeriods(modelBuilder);
        ConfigureStatementLines(modelBuilder);
        ConfigureStatementLineSources(modelBuilder);
        ConfigureEntries(modelBuilder);
        ConfigurePostings(modelBuilder);
        ConfigureCounterparties(modelBuilder);
        ConfigureCounterpartyRules(modelBuilder);
        ConfigureCounterpartyRuleSplits(modelBuilder);
        ConfigureLabels(modelBuilder);
        ConfigureLabelSplits(modelBuilder);
        ConfigureTransferLinks(modelBuilder);
        ConfigureAuditLog(modelBuilder);
        ConfigureJobs(modelBuilder);
        ConfigureBackupRuns(modelBuilder);
        ConfigureSettings(modelBuilder);
    }

    private static void ConfigureAccounts(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<AccountEntity>(b =>
        {
            b.ToTable("accounts", t =>
            {
                t.HasCheckConstraint("CK_accounts_kind", CheckSql.InList("kind", AccountKinds.All));
                t.HasCheckConstraint("CK_accounts_institution", CheckSql.InList("institution", Institutions.All));
                t.HasCheckConstraint("CK_accounts_currency", "LEN([currency]) = 3");
                t.HasCheckConstraint(
                    "CK_accounts_statement_due_day",
                    "[statement_due_day] IS NULL OR ([statement_due_day] >= 1 AND [statement_due_day] <= 31)");
                t.HasCheckConstraint(
                    "CK_accounts_maturity_date_kind",
                    "[maturity_date] IS NULL OR [kind] IN ('fd', 'rd')");
                t.HasCheckConstraint(
                    "CK_accounts_maturity_date_after_opening",
                    "[maturity_date] IS NULL OR [maturity_date] > [opening_date]");
                t.HasCheckConstraint(
                    "CK_accounts_annual_rate_kind",
                    "[annual_rate_percent] IS NULL OR ([kind] IN ('fd', 'rd') AND [annual_rate_percent] >= 0 AND [annual_rate_percent] <= 100)");
                t.HasCheckConstraint(
                    "CK_accounts_principal_or_instalment_kind",
                    "[principal_or_instalment] IS NULL OR ([kind] IN ('fd', 'rd') AND [principal_or_instalment] > 0)");
                t.HasCheckConstraint(
                    "CK_accounts_maturity_amount_kind",
                    "[maturity_amount] IS NULL OR ([kind] IN ('fd', 'rd') AND [maturity_amount] > 0)");
                t.HasCheckConstraint(
                    "CK_accounts_loan_group_kind",
                    "[loan_group] IS NULL OR [kind] = 'money_lent'");
            });

            b.HasKey(x => x.Id);
            b.Property(x => x.Id).HasColumnName("id").UseIdentityColumn();
            b.Property(x => x.Kind).HasColumnName("kind").HasColumnType("varchar(20)").IsRequired();
            b.Property(x => x.Name).HasColumnName("name").HasColumnType("nvarchar(100)").IsRequired();
            b.Property(x => x.LoanGroup).HasColumnName("loan_group").HasColumnType("nvarchar(60)");
            b.Property(x => x.Institution).HasColumnName("institution").HasColumnType("varchar(30)").IsRequired();
            b.Property(x => x.MaskedIdentifier).HasColumnName("masked_identifier").HasColumnType("varchar(8)");
            b.Property(x => x.Currency).HasColumnName("currency").HasColumnType("char(3)").HasDefaultValue("INR").ValueGeneratedNever().IsRequired();
            b.Property(x => x.OpeningDate).HasColumnName("opening_date").HasColumnType("date").IsRequired();
            b.Property(x => x.MaturityDate).HasColumnName("maturity_date").HasColumnType("date");
            b.Property(x => x.AnnualRatePercent).HasColumnName("annual_rate_percent").HasColumnType("decimal(7,4)");
            b.Property(x => x.PrincipalOrInstalment).HasColumnName("principal_or_instalment").HasColumnType("decimal(18,2)");
            b.Property(x => x.MaturityAmount).HasColumnName("maturity_amount").HasColumnType("decimal(18,2)");
            b.Property(x => x.OpeningBalance).HasColumnName("opening_balance").HasColumnType("decimal(18,2)").IsRequired();
            b.Property(x => x.IsSpendingAccount).HasColumnName("is_spending_account").HasColumnType("bit").IsRequired();
            b.Property(x => x.StatementDueDay).HasColumnName("statement_due_day").HasColumnType("tinyint");
            b.Property(x => x.ArchivedAt).HasColumnName("archived_at").HasColumnType("datetimeoffset(3)");
            CheckSql.ConfigureTimestamps(b, x => x.CreatedAt, x => x.UpdatedAt);

            b.HasIndex(x => x.Name).IsUnique();
            b.HasData(Stage1Seeds.Accounts());
        });
    }

    private static void ConfigureCategories(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<CategoryEntity>(b =>
        {
            b.ToTable("categories", t =>
            {
                t.HasCheckConstraint("CK_categories_kind", CheckSql.InList("kind", CategoryKinds.All));
                t.HasCheckConstraint("CK_categories_default_bucket", CheckSql.InList("default_bucket", Buckets.All));
                t.HasCheckConstraint(
                    "CK_categories_non_expense_bucket",
                    "[kind] = 'expense' OR [default_bucket] = 'none'");
                t.HasCheckConstraint(
                    "CK_categories_no_self_parent",
                    "[parent_id] IS NULL OR [parent_id] <> [id]");
            });

            b.HasKey(x => x.Id);
            b.Property(x => x.Id).HasColumnName("id").UseIdentityColumn();
            b.Property(x => x.Kind).HasColumnName("kind").HasColumnType("varchar(10)").IsRequired();
            b.Property(x => x.Name).HasColumnName("name").HasColumnType("nvarchar(60)").IsRequired();
            b.Property(x => x.ParentId).HasColumnName("parent_id");
            b.Property(x => x.DefaultBucket).HasColumnName("default_bucket").HasColumnType("varchar(8)").IsRequired();
            b.Property(x => x.IsSystem).HasColumnName("is_system").HasColumnType("bit").HasDefaultValue(false).ValueGeneratedNever().IsRequired();
            b.Property(x => x.ArchivedAt).HasColumnName("archived_at").HasColumnType("datetimeoffset(3)");
            CheckSql.ConfigureTimestamps(b, x => x.CreatedAt, x => x.UpdatedAt);

            b.HasIndex(x => x.Name).IsUnique();
            b.HasOne<CategoryEntity>()
                .WithMany()
                .HasForeignKey(x => x.ParentId)
                .OnDelete(DeleteBehavior.Restrict);

            b.HasData(Stage1Seeds.Categories());
        });
    }

    private static void ConfigureSourceDocuments(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<SourceDocumentEntity>(b =>
        {
            b.ToTable("source_documents", t =>
            {
                t.HasCheckConstraint("CK_source_documents_doc_type", CheckSql.InList("doc_type", DocTypes.All));
                t.HasCheckConstraint("CK_source_documents_selected_doc_type", CheckSql.NullableInList("selected_doc_type", DocTypes.All));
                t.HasCheckConstraint("CK_source_documents_detected_doc_type", CheckSql.NullableInList("detected_doc_type", DocTypes.All));
                t.HasCheckConstraint("CK_source_documents_status", CheckSql.InList("status", DocumentStatuses.All));
                t.HasCheckConstraint("CK_source_documents_size_bytes", "[size_bytes] >= 0");
                t.HasCheckConstraint("CK_source_documents_page_count", "[page_count] IS NULL OR [page_count] > 0");
            });

            b.HasKey(x => x.Id);
            b.Property(x => x.Id).HasColumnName("id").UseIdentityColumn();
            b.Property(x => x.Sha256).HasColumnName("sha256").HasColumnType("binary(32)").IsRequired();
            b.Property(x => x.DocType).HasColumnName("doc_type").HasColumnType("varchar(30)").IsRequired();
            b.Property(x => x.SelectedDocType).HasColumnName("selected_doc_type").HasColumnType("varchar(30)");
            b.Property(x => x.DetectedDocType).HasColumnName("detected_doc_type").HasColumnType("varchar(30)");
            b.Property(x => x.AccountId).HasColumnName("account_id");
            b.Property(x => x.SelectedAccountId).HasColumnName("selected_account_id");
            b.Property(x => x.OriginalFilename).HasColumnName("original_filename").HasColumnType("nvarchar(260)").IsRequired();
            b.Property(x => x.SizeBytes).HasColumnName("size_bytes").IsRequired();
            b.Property(x => x.PageCount).HasColumnName("page_count").HasColumnType("smallint");
            b.Property(x => x.Status).HasColumnName("status").HasColumnType("varchar(12)").IsRequired();
            b.Property(x => x.RejectCode).HasColumnName("reject_code").HasColumnType("varchar(60)");
            b.Property(x => x.RejectDetail).HasColumnName("reject_detail").HasColumnType("nvarchar(400)");
            b.Property(x => x.ParserName).HasColumnName("parser_name").HasColumnType("varchar(60)");
            b.Property(x => x.ParserVersion).HasColumnName("parser_version").HasColumnType("varchar(20)");
            b.Property(x => x.ReceivedAt).HasColumnName("received_at").HasColumnType("datetimeoffset(3)").IsRequired();
            b.Property(x => x.CommittedAt).HasColumnName("committed_at").HasColumnType("datetimeoffset(3)");
            CheckSql.ConfigureTimestamps(b, x => x.CreatedAt, x => x.UpdatedAt);

            b.HasIndex(x => x.Sha256).IsUnique();
            b.HasIndex(x => x.SelectedAccountId);
            b.HasOne<AccountEntity>()
                .WithMany()
                .HasForeignKey(x => x.AccountId)
                .OnDelete(DeleteBehavior.Restrict);
            b.HasOne<AccountEntity>()
                .WithMany()
                .HasForeignKey(x => x.SelectedAccountId)
                .OnDelete(DeleteBehavior.Restrict);
        });
    }

    private static void ConfigureSourceDocumentContents(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<SourceDocumentContentEntity>(b =>
        {
            b.ToTable("source_document_contents");

            b.HasKey(x => x.SourceDocumentId);
            b.Property(x => x.SourceDocumentId).HasColumnName("source_document_id").ValueGeneratedNever();
            b.Property(x => x.Content).HasColumnName("content").HasColumnType("varbinary(max)").IsRequired();
            CheckSql.ConfigureCreatedAt(b, x => x.CreatedAt);

            b.HasOne<SourceDocumentEntity>()
                .WithOne()
                .HasForeignKey<SourceDocumentContentEntity>(x => x.SourceDocumentId)
                .OnDelete(DeleteBehavior.Restrict);
        });
    }

    private static void ConfigureStagedStatementSections(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<StagedStatementSectionEntity>(b =>
        {
            b.ToTable("staged_statement_sections", t =>
            {
                t.HasCheckConstraint("CK_staged_sections_index", "[section_index] >= 0");
                t.HasCheckConstraint("CK_staged_sections_range", "[period_end] >= [period_start]");
            });

            b.HasKey(x => x.Id);
            b.Property(x => x.Id).HasColumnName("id").UseIdentityColumn();
            b.Property(x => x.DocumentId).HasColumnName("document_id").IsRequired();
            b.Property(x => x.SectionIndex).HasColumnName("section_index").IsRequired();
            b.Property(x => x.AccountType).HasColumnName("account_type").HasColumnType("varchar(40)").IsRequired();
            b.Property(x => x.IsLiability).HasColumnName("is_liability").HasColumnType("bit").HasDefaultValue(false).ValueGeneratedNever().IsRequired();
            b.Property(x => x.MaskedAccountNumber).HasColumnName("masked_account_number").HasColumnType("varchar(32)");
            b.Property(x => x.MaskedLast4).HasColumnName("masked_last4").HasColumnType("char(4)");
            b.Property(x => x.MatchedAccountId).HasColumnName("matched_account_id");
            b.Property(x => x.PeriodStart).HasColumnName("period_start").HasColumnType("date").IsRequired();
            b.Property(x => x.PeriodEnd).HasColumnName("period_end").HasColumnType("date").IsRequired();
            b.Property(x => x.OpeningBalance).HasColumnName("opening_balance").HasColumnType("decimal(18,2)").IsRequired();
            b.Property(x => x.ClosingBalance).HasColumnName("closing_balance").HasColumnType("decimal(18,2)").IsRequired();
            b.Property(x => x.RoundingAdjustmentsJson).HasColumnName("rounding_adjustments_json").HasColumnType("nvarchar(4000)");
            CheckSql.ConfigureCreatedAt(b, x => x.CreatedAt);

            b.HasIndex(x => new { x.DocumentId, x.SectionIndex }).IsUnique();
            b.HasOne<SourceDocumentEntity>()
                .WithMany()
                .HasForeignKey(x => x.DocumentId)
                .OnDelete(DeleteBehavior.Restrict);
            b.HasOne<AccountEntity>()
                .WithMany()
                .HasForeignKey(x => x.MatchedAccountId)
                .OnDelete(DeleteBehavior.Restrict);
        });
    }

    private static void ConfigureStagedStatementLines(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<StagedStatementLineEntity>(b =>
        {
            b.ToTable("staged_statement_lines", t =>
            {
                t.HasCheckConstraint("CK_staged_lines_index", "[line_index] >= 0");
                t.HasCheckConstraint("CK_staged_lines_amount_positive", "[amount] > 0");
                t.HasCheckConstraint("CK_staged_lines_direction", CheckSql.InList("direction", LineDirections.All));
                t.HasCheckConstraint("CK_staged_lines_occurrence", "[occurrence] >= 1");
                t.HasCheckConstraint("CK_staged_lines_channel", CheckSql.InList("channel", Channels.All));
                t.HasCheckConstraint("CK_staged_lines_upi_kind", CheckSql.NullableInList("upi_kind", UpiKinds.All));
                t.HasCheckConstraint("CK_staged_lines_page", "[page] >= 1");
                t.HasCheckConstraint("CK_staged_lines_row", "[row_on_page] >= 1");
            });

            b.HasKey(x => x.Id);
            b.Property(x => x.Id).HasColumnName("id").HasColumnType("bigint").UseIdentityColumn();
            b.Property(x => x.SectionId).HasColumnName("section_id").IsRequired();
            b.Property(x => x.DocumentId).HasColumnName("document_id").IsRequired();
            b.Property(x => x.LineIndex).HasColumnName("line_index").IsRequired();
            b.Property(x => x.PostingDate).HasColumnName("posting_date").HasColumnType("date").IsRequired();
            b.Property(x => x.ValueDate).HasColumnName("value_date").HasColumnType("date");
            b.Property(x => x.Amount).HasColumnName("amount").HasColumnType("decimal(18,2)").IsRequired();
            b.Property(x => x.Direction).HasColumnName("direction").HasColumnType("char(1)").IsRequired();
            b.Property(x => x.Reference).HasColumnName("reference").HasColumnType("varchar(40)");
            b.Property(x => x.Occurrence).HasColumnName("occurrence").HasColumnType("tinyint").IsRequired();
            b.Property(x => x.Description).HasColumnName("description").HasColumnType("nvarchar(400)").IsRequired();
            b.Property(x => x.RunningBalance).HasColumnName("running_balance").HasColumnType("decimal(18,2)");
            b.Property(x => x.Channel).HasColumnName("channel").HasColumnType("varchar(10)").IsRequired();
            b.Property(x => x.UpiKind).HasColumnName("upi_kind").HasColumnType("varchar(3)");
            b.Property(x => x.CounterpartyName).HasColumnName("counterparty_name").HasColumnType("nvarchar(100)");
            b.Property(x => x.CounterpartyVpa).HasColumnName("counterparty_vpa").HasColumnType("varchar(100)");
            b.Property(x => x.CounterpartyBank).HasColumnName("counterparty_bank").HasColumnType("varchar(20)");
            b.Property(x => x.Page).HasColumnName("page").HasColumnType("smallint").IsRequired();
            b.Property(x => x.RowOnPage).HasColumnName("row_on_page").HasColumnType("smallint").IsRequired();
            CheckSql.ConfigureCreatedAt(b, x => x.CreatedAt);

            b.HasIndex(x => new { x.SectionId, x.LineIndex }).IsUnique();
            b.HasIndex(x => x.DocumentId);
            b.HasOne<StagedStatementSectionEntity>()
                .WithMany()
                .HasForeignKey(x => x.SectionId)
                .OnDelete(DeleteBehavior.Cascade);
            b.HasOne<SourceDocumentEntity>()
                .WithMany()
                .HasForeignKey(x => x.DocumentId)
                .OnDelete(DeleteBehavior.Restrict);
        });
    }

    private static void ConfigureStatementPeriods(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<StatementPeriodEntity>(b =>
        {
            b.ToTable("statement_periods", t =>
                t.HasCheckConstraint("CK_statement_periods_range", "[period_end] >= [period_start]"));

            b.HasKey(x => x.Id);
            b.Property(x => x.Id).HasColumnName("id").UseIdentityColumn();
            b.Property(x => x.AccountId).HasColumnName("account_id").IsRequired();
            b.Property(x => x.DocumentId).HasColumnName("document_id").IsRequired();
            b.Property(x => x.PeriodStart).HasColumnName("period_start").HasColumnType("date").IsRequired();
            b.Property(x => x.PeriodEnd).HasColumnName("period_end").HasColumnType("date").IsRequired();
            b.Property(x => x.OpeningBalance).HasColumnName("opening_balance").HasColumnType("decimal(18,2)").IsRequired();
            b.Property(x => x.ClosingBalance).HasColumnName("closing_balance").HasColumnType("decimal(18,2)").IsRequired();
            CheckSql.ConfigureCreatedAt(b, x => x.CreatedAt);

            b.HasIndex(x => new { x.AccountId, x.DocumentId }).IsUnique();
            b.HasOne<AccountEntity>()
                .WithMany()
                .HasForeignKey(x => x.AccountId)
                .OnDelete(DeleteBehavior.Restrict);
            b.HasOne<SourceDocumentEntity>()
                .WithMany()
                .HasForeignKey(x => x.DocumentId)
                .OnDelete(DeleteBehavior.Restrict);
        });
    }

    private static void ConfigureStatementLines(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<StatementLineEntity>(b =>
        {
            b.ToTable("statement_lines", t =>
            {
                t.HasTrigger("trg_statement_lines_immutable");
                t.HasCheckConstraint("CK_statement_lines_line_key_len", "LEN([line_key]) = 64");
                t.HasCheckConstraint("CK_statement_lines_amount_positive", "[amount] > 0");
                t.HasCheckConstraint("CK_statement_lines_direction", CheckSql.InList("direction", LineDirections.All));
                t.HasCheckConstraint("CK_statement_lines_currency", "LEN([currency]) = 3");
                t.HasCheckConstraint("CK_statement_lines_occurrence", "[occurrence] >= 1");
                t.HasCheckConstraint("CK_statement_lines_channel", CheckSql.InList("channel", Channels.All));
                t.HasCheckConstraint("CK_statement_lines_upi_kind", CheckSql.NullableInList("upi_kind", UpiKinds.All));
            });

            b.HasKey(x => x.Id);
            b.Property(x => x.Id).HasColumnName("id").HasColumnType("bigint").UseIdentityColumn();
            b.Property(x => x.AccountId).HasColumnName("account_id").IsRequired();
            b.Property(x => x.LineKey).HasColumnName("line_key").HasColumnType("char(64)").IsRequired();
            b.Property(x => x.PostingDate).HasColumnName("posting_date").HasColumnType("date").IsRequired();
            b.Property(x => x.ValueDate).HasColumnName("value_date").HasColumnType("date");
            b.Property(x => x.Amount).HasColumnName("amount").HasColumnType("decimal(18,2)").IsRequired();
            b.Property(x => x.Direction).HasColumnName("direction").HasColumnType("char(1)").IsRequired();
            b.Property(x => x.Currency).HasColumnName("currency").HasColumnType("char(3)").IsRequired();
            b.Property(x => x.Reference).HasColumnName("reference").HasColumnType("varchar(40)");
            b.Property(x => x.Occurrence).HasColumnName("occurrence").HasColumnType("tinyint").IsRequired();
            b.Property(x => x.Description).HasColumnName("description").HasColumnType("nvarchar(400)").IsRequired();
            b.Property(x => x.RunningBalance).HasColumnName("running_balance").HasColumnType("decimal(18,2)");
            b.Property(x => x.Channel).HasColumnName("channel").HasColumnType("varchar(10)").IsRequired();
            b.Property(x => x.UpiKind).HasColumnName("upi_kind").HasColumnType("varchar(3)");
            b.Property(x => x.CounterpartyName).HasColumnName("counterparty_name").HasColumnType("nvarchar(100)");
            b.Property(x => x.CounterpartyVpa).HasColumnName("counterparty_vpa").HasColumnType("varchar(100)");
            b.Property(x => x.CounterpartyBank).HasColumnName("counterparty_bank").HasColumnType("varchar(20)");
            b.Property(x => x.ParserName).HasColumnName("parser_name").HasColumnType("varchar(60)").IsRequired();
            b.Property(x => x.ParserVersion).HasColumnName("parser_version").HasColumnType("varchar(20)").IsRequired();
            b.Property(x => x.FirstDocumentId).HasColumnName("first_document_id").IsRequired();
            CheckSql.ConfigureCreatedAt(b, x => x.CreatedAt);

            b.HasIndex(x => new { x.AccountId, x.LineKey }).IsUnique();
            b.HasIndex(x => new { x.AccountId, x.PostingDate });
            b.HasOne<AccountEntity>()
                .WithMany()
                .HasForeignKey(x => x.AccountId)
                .OnDelete(DeleteBehavior.Restrict);
            b.HasOne<SourceDocumentEntity>()
                .WithMany()
                .HasForeignKey(x => x.FirstDocumentId)
                .OnDelete(DeleteBehavior.Restrict);
        });
    }

    private static void ConfigureStatementLineSources(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<StatementLineSourceEntity>(b =>
        {
            b.ToTable("statement_line_sources", t =>
            {
                t.HasCheckConstraint("CK_statement_line_sources_page", "[page] >= 1");
                t.HasCheckConstraint("CK_statement_line_sources_row", "[row_on_page] >= 1");
            });

            b.HasKey(x => new { x.StatementLineId, x.DocumentId });
            b.Property(x => x.StatementLineId).HasColumnName("statement_line_id").HasColumnType("bigint");
            b.Property(x => x.DocumentId).HasColumnName("document_id");
            b.Property(x => x.Page).HasColumnName("page").HasColumnType("smallint").IsRequired();
            b.Property(x => x.RowOnPage).HasColumnName("row_on_page").HasColumnType("smallint").IsRequired();
            CheckSql.ConfigureCreatedAt(b, x => x.CreatedAt);

            b.HasOne<StatementLineEntity>()
                .WithMany()
                .HasForeignKey(x => x.StatementLineId)
                .OnDelete(DeleteBehavior.Restrict);
            b.HasOne<SourceDocumentEntity>()
                .WithMany()
                .HasForeignKey(x => x.DocumentId)
                .OnDelete(DeleteBehavior.Restrict);
        });
    }

    private static void ConfigureEntries(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<EntryEntity>(b =>
        {
            b.ToTable("entries", t =>
            {
                t.HasTrigger("trg_entries_post");
                t.HasTrigger("trg_entries_delete");
                t.HasCheckConstraint("CK_entries_kind", CheckSql.InList("kind", EntryKinds.All));
                t.HasCheckConstraint("CK_entries_origin", CheckSql.InList("origin", EntryOrigins.All));
                t.HasCheckConstraint(
                    "CK_entries_no_self_reverse",
                    "[reverses_entry_id] IS NULL OR [reverses_entry_id] <> [id]");
            });

            b.HasKey(x => x.Id);
            b.Property(x => x.Id).HasColumnName("id").HasColumnType("bigint").UseIdentityColumn();
            b.Property(x => x.EntryDate).HasColumnName("entry_date").HasColumnType("date").IsRequired();
            b.Property(x => x.Kind).HasColumnName("kind").HasColumnType("varchar(20)").IsRequired();
            b.Property(x => x.Origin).HasColumnName("origin").HasColumnType("varchar(8)").IsRequired();
            b.Property(x => x.Description).HasColumnName("description").HasColumnType("nvarchar(200)").IsRequired();
            b.Property(x => x.StatementLineId).HasColumnName("statement_line_id").HasColumnType("bigint");
            b.Property(x => x.DocumentId).HasColumnName("document_id");
            b.Property(x => x.ReversesEntryId).HasColumnName("reverses_entry_id").HasColumnType("bigint");
            b.Property(x => x.RoundingKey).HasColumnName("rounding_key").HasColumnType("varchar(128)");
            b.Property(x => x.Posted).HasColumnName("posted").HasColumnType("bit").HasDefaultValue(false).ValueGeneratedNever().IsRequired();
            b.Property(x => x.PostedAt).HasColumnName("posted_at").HasColumnType("datetimeoffset(3)");
            CheckSql.ConfigureTimestamps(b, x => x.CreatedAt, x => x.UpdatedAt);

            b.HasIndex(x => x.StatementLineId).IsUnique().HasFilter("[statement_line_id] IS NOT NULL");
            b.HasIndex(x => x.RoundingKey).IsUnique().HasFilter("[rounding_key] IS NOT NULL");
            b.HasIndex(x => x.EntryDate);
            b.HasOne<StatementLineEntity>()
                .WithMany()
                .HasForeignKey(x => x.StatementLineId)
                .OnDelete(DeleteBehavior.Restrict);
            b.HasOne<SourceDocumentEntity>()
                .WithMany()
                .HasForeignKey(x => x.DocumentId)
                .OnDelete(DeleteBehavior.Restrict);
            b.HasOne<EntryEntity>()
                .WithMany()
                .HasForeignKey(x => x.ReversesEntryId)
                .OnDelete(DeleteBehavior.Restrict);
        });
    }

    private static void ConfigurePostings(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<PostingEntity>(b =>
        {
            b.ToTable("postings", t =>
            {
                t.HasTrigger("trg_postings_lock");
                t.HasCheckConstraint(
                    "CK_postings_target",
                    "([account_id] IS NOT NULL AND [category_id] IS NULL) OR ([account_id] IS NULL AND [category_id] IS NOT NULL)");
                t.HasCheckConstraint("CK_postings_amount_nonzero", "[amount] <> 0");
                t.HasCheckConstraint(
                    "CK_postings_fx_all_or_none",
                    "([original_amount] IS NULL AND [original_currency] IS NULL AND [fx_rate] IS NULL) OR ([original_amount] IS NOT NULL AND [original_currency] IS NOT NULL AND [fx_rate] IS NOT NULL)");
                t.HasCheckConstraint("CK_postings_original_currency", "[original_currency] IS NULL OR LEN([original_currency]) = 3");
                t.HasCheckConstraint("CK_postings_fx_rate", "[fx_rate] IS NULL OR [fx_rate] > 0");
                t.HasCheckConstraint("CK_postings_fx_source", CheckSql.NullableInList("fx_source", FxSources.All));
                t.HasCheckConstraint("CK_postings_bucket_override", CheckSql.NullableInList("bucket_override", Buckets.All));
            });

            b.HasKey(x => x.Id);
            b.Property(x => x.Id).HasColumnName("id").HasColumnType("bigint").UseIdentityColumn();
            b.Property(x => x.EntryId).HasColumnName("entry_id").HasColumnType("bigint").IsRequired();
            b.Property(x => x.AccountId).HasColumnName("account_id");
            b.Property(x => x.CategoryId).HasColumnName("category_id");
            b.Property(x => x.Amount).HasColumnName("amount").HasColumnType("decimal(18,2)").IsRequired();
            b.Property(x => x.OriginalAmount).HasColumnName("original_amount").HasColumnType("decimal(18,6)");
            b.Property(x => x.OriginalCurrency).HasColumnName("original_currency").HasColumnType("char(3)");
            b.Property(x => x.FxRate).HasColumnName("fx_rate").HasColumnType("decimal(18,6)");
            b.Property(x => x.FxSource).HasColumnName("fx_source").HasColumnType("varchar(12)");
            b.Property(x => x.BucketOverride).HasColumnName("bucket_override").HasColumnType("varchar(8)");
            b.Property(x => x.Memo).HasColumnName("memo").HasColumnType("nvarchar(200)");
            CheckSql.ConfigureCreatedAt(b, x => x.CreatedAt);

            b.HasIndex(x => x.EntryId);
            b.HasIndex(x => x.AccountId);
            b.HasIndex(x => x.CategoryId);
            b.HasOne<EntryEntity>()
                .WithMany()
                .HasForeignKey(x => x.EntryId)
                .OnDelete(DeleteBehavior.Restrict);
            b.HasOne<AccountEntity>()
                .WithMany()
                .HasForeignKey(x => x.AccountId)
                .OnDelete(DeleteBehavior.Restrict);
            b.HasOne<CategoryEntity>()
                .WithMany()
                .HasForeignKey(x => x.CategoryId)
                .OnDelete(DeleteBehavior.Restrict);
        });
    }

    private static void ConfigureCounterparties(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<CounterpartyEntity>(b =>
        {
            string[] defaultEntryKinds =
            [
                EntryKinds.Spend, EntryKinds.Income, EntryKinds.Transfer,
                EntryKinds.CardPayment, EntryKinds.Investment, EntryKinds.Refund,
            ];

            b.ToTable("counterparties", t =>
            {
                t.HasCheckConstraint("CK_counterparties_kind", CheckSql.InList("kind", CounterpartyKinds.All));
                t.HasCheckConstraint("CK_counterparties_default_bucket", CheckSql.NullableInList("default_bucket", Buckets.All));
                t.HasCheckConstraint("CK_counterparties_default_entry_kind", CheckSql.NullableInList("default_entry_kind", defaultEntryKinds));
            });

            b.HasKey(x => x.Id);
            b.Property(x => x.Id).HasColumnName("id").UseIdentityColumn();
            b.Property(x => x.DisplayName).HasColumnName("display_name").HasColumnType("nvarchar(100)").IsRequired();
            b.Property(x => x.Kind).HasColumnName("kind").HasColumnType("varchar(12)").IsRequired();
            b.Property(x => x.OwnAccountId).HasColumnName("own_account_id");
            b.Property(x => x.DefaultCategoryId).HasColumnName("default_category_id");
            b.Property(x => x.DefaultBucket).HasColumnName("default_bucket").HasColumnType("varchar(8)");
            b.Property(x => x.DefaultEntryKind).HasColumnName("default_entry_kind").HasColumnType("varchar(14)");
            b.Property(x => x.ArchivedAt).HasColumnName("archived_at").HasColumnType("datetimeoffset(3)");
            CheckSql.ConfigureTimestamps(b, x => x.CreatedAt, x => x.UpdatedAt);

            b.HasOne<AccountEntity>()
                .WithMany()
                .HasForeignKey(x => x.OwnAccountId)
                .OnDelete(DeleteBehavior.Restrict);
            b.HasOne<CategoryEntity>()
                .WithMany()
                .HasForeignKey(x => x.DefaultCategoryId)
                .OnDelete(DeleteBehavior.Restrict);

            b.HasData(Stage1Seeds.Counterparties());
        });
    }

    private static void ConfigureCounterpartyRules(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<CounterpartyRuleEntity>(b =>
        {
            b.ToTable("counterparty_rules", t =>
            {
                t.HasCheckConstraint("CK_counterparty_rules_match_field", CheckSql.InList("match_field", RuleMatchFields.All));
                t.HasCheckConstraint("CK_counterparty_rules_direction", CheckSql.NullableInList("direction", LineDirections.All));
                t.HasCheckConstraint("CK_counterparty_rules_amount", "[amount] IS NULL OR [amount] > 0");
                t.HasCheckConstraint("CK_counterparty_rules_split_mode", CheckSql.NullableInList("split_mode", RuleSplitModes.All));
                t.HasCheckConstraint(
                    "CK_counterparty_rules_fixed_split_requires_amount",
                    "[split_mode] IS NULL OR [split_mode] <> 'fixed' OR [amount] IS NOT NULL");
            });

            b.HasKey(x => x.Id);
            b.Property(x => x.Id).HasColumnName("id").UseIdentityColumn();
            b.Property(x => x.CounterpartyId).HasColumnName("counterparty_id").IsRequired();
            b.Property(x => x.MatchField).HasColumnName("match_field").HasColumnType("varchar(24)").IsRequired();
            b.Property(x => x.Pattern).HasColumnName("pattern").HasColumnType("nvarchar(100)").IsRequired();
            b.Property(x => x.AccountId).HasColumnName("account_id");
            b.Property(x => x.Direction).HasColumnName("direction").HasColumnType("char(1)");
            b.Property(x => x.Amount).HasColumnName("amount").HasColumnType("decimal(18,2)");
            b.Property(x => x.SplitMode).HasColumnName("split_mode").HasColumnType("varchar(10)");
            b.Property(x => x.Priority).HasColumnName("priority").IsRequired();
            b.Property(x => x.EffectiveFrom).HasColumnName("effective_from").HasColumnType("date");
            b.Property(x => x.RetiredAt).HasColumnName("retired_at").HasColumnType("datetimeoffset(3)");
            b.Property(x => x.IsSystem).HasColumnName("is_system").HasColumnType("bit").HasDefaultValue(false).ValueGeneratedNever().IsRequired();
            CheckSql.ConfigureTimestamps(b, x => x.CreatedAt, x => x.UpdatedAt);

            b.HasIndex(x => new { x.Priority, x.Id });
            b.HasOne<CounterpartyEntity>()
                .WithMany()
                .HasForeignKey(x => x.CounterpartyId)
                .OnDelete(DeleteBehavior.Restrict);
            b.HasOne<AccountEntity>()
                .WithMany()
                .HasForeignKey(x => x.AccountId)
                .OnDelete(DeleteBehavior.Restrict);

            b.HasData(Stage1Seeds.CounterpartyRules());
        });
    }

    private static void ConfigureCounterpartyRuleSplits(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<CounterpartyRuleSplitEntity>(b =>
        {
            b.ToTable("counterparty_rule_splits", t =>
            {
                t.HasCheckConstraint(
                    "CK_counterparty_rule_splits_target",
                    "([account_id] IS NOT NULL AND [category_id] IS NULL) OR ([account_id] IS NULL AND [category_id] IS NOT NULL)");
                t.HasCheckConstraint(
                    "CK_counterparty_rule_splits_value",
                    "([amount] IS NOT NULL AND [amount] > 0 AND [percent] IS NULL) OR ([percent] IS NOT NULL AND [percent] > 0 AND [percent] <= 100 AND [amount] IS NULL)");
                t.HasCheckConstraint("CK_counterparty_rule_splits_bucket", CheckSql.NullableInList("bucket", Buckets.All));
            });

            b.HasKey(x => x.Id);
            b.Property(x => x.Id).HasColumnName("id").UseIdentityColumn();
            b.Property(x => x.RuleId).HasColumnName("rule_id").IsRequired();
            b.Property(x => x.CategoryId).HasColumnName("category_id");
            b.Property(x => x.AccountId).HasColumnName("account_id");
            b.Property(x => x.Amount).HasColumnName("amount").HasColumnType("decimal(18,2)");
            b.Property(x => x.Percent).HasColumnName("percent").HasColumnType("decimal(7,2)");
            b.Property(x => x.Bucket).HasColumnName("bucket").HasColumnType("varchar(8)");
            CheckSql.ConfigureCreatedAt(b, x => x.CreatedAt);

            b.HasIndex(x => x.RuleId);
            b.HasOne<CounterpartyRuleEntity>()
                .WithMany()
                .HasForeignKey(x => x.RuleId)
                .OnDelete(DeleteBehavior.Cascade);
            b.HasOne<CategoryEntity>()
                .WithMany()
                .HasForeignKey(x => x.CategoryId)
                .OnDelete(DeleteBehavior.Restrict);
            b.HasOne<AccountEntity>()
                .WithMany()
                .HasForeignKey(x => x.AccountId)
                .OnDelete(DeleteBehavior.Restrict);
        });
    }

    private static void ConfigureLabels(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<LabelEntity>(b =>
        {
            b.ToTable("labels", t =>
            {
                t.HasCheckConstraint("CK_labels_line_key_len", "LEN([line_key]) = 64");
                t.HasCheckConstraint("CK_labels_entry_kind", CheckSql.NullableInList("entry_kind", EntryKinds.All));
                t.HasCheckConstraint("CK_labels_bucket", CheckSql.NullableInList("bucket", Buckets.All));
                t.HasCheckConstraint("CK_labels_source", CheckSql.InList("source", LabelSources.All));
            });

            b.HasKey(x => x.Id);
            b.Property(x => x.Id).HasColumnName("id").UseIdentityColumn();
            b.Property(x => x.AccountId).HasColumnName("account_id").IsRequired();
            b.Property(x => x.LineKey).HasColumnName("line_key").HasColumnType("char(64)").IsRequired();
            b.Property(x => x.EntryKind).HasColumnName("entry_kind").HasColumnType("varchar(20)");
            b.Property(x => x.CounterpartyId).HasColumnName("counterparty_id");
            b.Property(x => x.CategoryId).HasColumnName("category_id");
            b.Property(x => x.Bucket).HasColumnName("bucket").HasColumnType("varchar(8)");
            b.Property(x => x.Note).HasColumnName("note").HasColumnType("nvarchar(400)");
            b.Property(x => x.DecideLater).HasColumnName("decide_later").HasColumnType("bit").HasDefaultValue(false).ValueGeneratedNever().IsRequired();
            b.Property(x => x.Source).HasColumnName("source").HasColumnType("varchar(6)").IsRequired();
            CheckSql.ConfigureTimestamps(b, x => x.CreatedAt, x => x.UpdatedAt);

            b.HasIndex(x => new { x.AccountId, x.LineKey, x.Source }).IsUnique();
            b.HasOne<CounterpartyEntity>()
                .WithMany()
                .HasForeignKey(x => x.CounterpartyId)
                .OnDelete(DeleteBehavior.Restrict);
            b.HasOne<CategoryEntity>()
                .WithMany()
                .HasForeignKey(x => x.CategoryId)
                .OnDelete(DeleteBehavior.Restrict);
        });
    }

    private static void ConfigureLabelSplits(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<LabelSplitEntity>(b =>
        {
            b.ToTable("label_splits", t =>
            {
                t.HasCheckConstraint(
                    "CK_label_splits_target",
                    "([account_id] IS NOT NULL AND [category_id] IS NULL) OR ([account_id] IS NULL AND [category_id] IS NOT NULL)");
                t.HasCheckConstraint("CK_label_splits_amount_positive", "[amount] > 0");
                t.HasCheckConstraint("CK_label_splits_bucket", CheckSql.NullableInList("bucket", Buckets.All));
            });

            b.HasKey(x => x.Id);
            b.Property(x => x.Id).HasColumnName("id").UseIdentityColumn();
            b.Property(x => x.LabelId).HasColumnName("label_id").IsRequired();
            b.Property(x => x.CategoryId).HasColumnName("category_id");
            b.Property(x => x.AccountId).HasColumnName("account_id");
            b.Property(x => x.Amount).HasColumnName("amount").HasColumnType("decimal(18,2)").IsRequired();
            b.Property(x => x.Bucket).HasColumnName("bucket").HasColumnType("varchar(8)");
            CheckSql.ConfigureCreatedAt(b, x => x.CreatedAt);

            b.HasOne<LabelEntity>()
                .WithMany()
                .HasForeignKey(x => x.LabelId)
                .OnDelete(DeleteBehavior.Cascade);
            b.HasOne<CategoryEntity>()
                .WithMany()
                .HasForeignKey(x => x.CategoryId)
                .OnDelete(DeleteBehavior.Restrict);
            b.HasOne<AccountEntity>()
                .WithMany()
                .HasForeignKey(x => x.AccountId)
                .OnDelete(DeleteBehavior.Restrict);
        });
    }

    private static void ConfigureTransferLinks(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<TransferLinkEntity>(b =>
        {
            b.ToTable("transfer_links", t =>
            {
                t.HasCheckConstraint("CK_transfer_links_kind", CheckSql.InList("kind", TransferKinds.All));
                t.HasCheckConstraint("CK_transfer_links_from_key_len", "LEN([from_line_key]) = 64");
                t.HasCheckConstraint("CK_transfer_links_to_key_len", "[to_line_key] IS NULL OR LEN([to_line_key]) = 64");
                t.HasCheckConstraint(
                    "CK_transfer_links_to_pair",
                    "([to_account_id] IS NULL AND [to_line_key] IS NULL) OR ([to_account_id] IS NOT NULL AND [to_line_key] IS NOT NULL)");
                t.HasCheckConstraint("CK_transfer_links_state", CheckSql.InList("state", TransferStates.All));
                t.HasCheckConstraint("CK_transfer_links_matched_on", CheckSql.NullableInList("matched_on", TransferMatchedOn.All));
                t.HasCheckConstraint(
                    "CK_transfer_links_matched_amount_positive",
                    "[matched_amount] IS NULL OR [matched_amount] > 0");
            });

            b.HasKey(x => x.Id);
            b.Property(x => x.Id).HasColumnName("id").UseIdentityColumn();
            b.Property(x => x.Kind).HasColumnName("kind").HasColumnType("varchar(14)").IsRequired();
            b.Property(x => x.FromAccountId).HasColumnName("from_account_id").IsRequired();
            b.Property(x => x.FromLineKey).HasColumnName("from_line_key").HasColumnType("char(64)").IsRequired();
            b.Property(x => x.ToAccountId).HasColumnName("to_account_id");
            b.Property(x => x.ToLineKey).HasColumnName("to_line_key").HasColumnType("char(64)");
            b.Property(x => x.State).HasColumnName("state").HasColumnType("varchar(10)").IsRequired();
            b.Property(x => x.MatchedOn).HasColumnName("matched_on").HasColumnType("varchar(10)");
            b.Property(x => x.MatchedAmount).HasColumnName("matched_amount").HasColumnType("decimal(18,2)");
            b.Property(x => x.DecidedAt).HasColumnName("decided_at").HasColumnType("datetimeoffset(3)");
            CheckSql.ConfigureTimestamps(b, x => x.CreatedAt, x => x.UpdatedAt);

            b.HasIndex(x => new { x.FromAccountId, x.FromLineKey, x.ToAccountId, x.ToLineKey })
                .IsUnique()
                .HasFilter(null);
        });
    }

    private static void ConfigureAuditLog(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<AuditLogEntity>(b =>
        {
            b.ToTable("audit_log", t =>
                t.HasCheckConstraint("CK_audit_log_actor", CheckSql.InList("actor", AuditActors.All)));

            b.HasKey(x => x.Id);
            b.Property(x => x.Id).HasColumnName("id").HasColumnType("bigint").UseIdentityColumn();
            b.Property(x => x.At).HasColumnName("at").HasColumnType("datetimeoffset(3)").IsRequired();
            b.Property(x => x.Actor).HasColumnName("actor").HasColumnType("varchar(8)").IsRequired();
            b.Property(x => x.Action).HasColumnName("action").HasColumnType("varchar(40)").IsRequired();
            b.Property(x => x.SubjectTable).HasColumnName("subject_table").HasColumnType("varchar(40)").IsRequired();
            b.Property(x => x.SubjectId).HasColumnName("subject_id").HasColumnType("varchar(80)").IsRequired();
            b.Property(x => x.BeforeJson).HasColumnName("before_json").HasColumnType("nvarchar(max)");
            b.Property(x => x.AfterJson).HasColumnName("after_json").HasColumnType("nvarchar(max)");
            CheckSql.ConfigureCreatedAt(b, x => x.CreatedAt);

            b.HasIndex(x => x.At);
        });
    }

    private static void ConfigureJobs(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<JobEntity>(b =>
        {
            b.ToTable("jobs", t =>
            {
                t.HasCheckConstraint("CK_jobs_kind", CheckSql.InList("kind", JobKinds.All));
                t.HasCheckConstraint("CK_jobs_status", CheckSql.InList("status", JobStatuses.All));
            });

            b.HasKey(x => x.Id);
            b.Property(x => x.Id).HasColumnName("id").UseIdentityColumn();
            b.Property(x => x.Kind).HasColumnName("kind").HasColumnType("varchar(20)").IsRequired();
            b.Property(x => x.SubjectId).HasColumnName("subject_id");
            b.Property(x => x.Status).HasColumnName("status").HasColumnType("varchar(8)").IsRequired();
            b.Property(x => x.Attempts).HasColumnName("attempts").HasColumnType("tinyint").HasDefaultValue((byte)0).ValueGeneratedNever().IsRequired();
            b.Property(x => x.ErrorCode).HasColumnName("error_code").HasColumnType("varchar(60)");
            b.Property(x => x.ErrorDetail).HasColumnName("error_detail").HasColumnType("nvarchar(400)");
            b.Property(x => x.HeartbeatAt).HasColumnName("heartbeat_at").HasColumnType("datetimeoffset(3)");
            b.Property(x => x.StartedAt).HasColumnName("started_at").HasColumnType("datetimeoffset(3)");
            b.Property(x => x.FinishedAt).HasColumnName("finished_at").HasColumnType("datetimeoffset(3)");
            CheckSql.ConfigureTimestamps(b, x => x.CreatedAt, x => x.UpdatedAt);

            b.HasIndex(x => new { x.Status, x.Id });
        });
    }

    private static void ConfigureBackupRuns(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<BackupRunEntity>(b =>
        {
            b.ToTable("backup_runs", t =>
            {
                t.HasCheckConstraint("CK_backup_runs_reason", CheckSql.InList("reason", BackupReasons.All));
                t.HasCheckConstraint("CK_backup_runs_status", CheckSql.InList("status", BackupStatuses.All));
                t.HasCheckConstraint("CK_backup_runs_size_bytes", "[size_bytes] IS NULL OR [size_bytes] >= 0");
            });

            b.HasKey(x => x.Id);
            b.Property(x => x.Id).HasColumnName("id").UseIdentityColumn();
            b.Property(x => x.Reason).HasColumnName("reason").HasColumnType("varchar(12)").IsRequired();
            b.Property(x => x.StartedAt).HasColumnName("started_at").HasColumnType("datetimeoffset(3)").IsRequired();
            b.Property(x => x.FinishedAt).HasColumnName("finished_at").HasColumnType("datetimeoffset(3)");
            b.Property(x => x.Status).HasColumnName("status").HasColumnType("varchar(8)").IsRequired();
            b.Property(x => x.FileName).HasColumnName("file_name").HasColumnType("varchar(120)");
            b.Property(x => x.SizeBytes).HasColumnName("size_bytes").HasColumnType("bigint");
            b.Property(x => x.Sha256).HasColumnName("sha256").HasColumnType("binary(32)");
            b.Property(x => x.CopiedToMirror).HasColumnName("copied_to_mirror").HasColumnType("bit").HasDefaultValue(false).ValueGeneratedNever().IsRequired();
            b.Property(x => x.CopiedToExternal).HasColumnName("copied_to_external").HasColumnType("bit").HasDefaultValue(false).ValueGeneratedNever().IsRequired();
            b.Property(x => x.ExternalConfirmedAt).HasColumnName("external_confirmed_at").HasColumnType("datetimeoffset(3)");
            b.Property(x => x.RestoreVerifiedAt).HasColumnName("restore_verified_at").HasColumnType("datetimeoffset(3)");
            CheckSql.ConfigureTimestamps(b, x => x.CreatedAt, x => x.UpdatedAt);
        });
    }

    private static void ConfigureSettings(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<SettingEntity>(b =>
        {
            b.ToTable("settings");

            b.HasKey(x => x.Key);
            b.Property(x => x.Key).HasColumnName("key").HasColumnType("varchar(60)").IsRequired();
            b.Property(x => x.ValueJson).HasColumnName("value_json").HasColumnType("nvarchar(2000)").IsRequired();
            CheckSql.ConfigureTimestamps(b, x => x.CreatedAt, x => x.UpdatedAt);

            b.HasData(Stage1Seeds.Settings());
        });
    }
}
