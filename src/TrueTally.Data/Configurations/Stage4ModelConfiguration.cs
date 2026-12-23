using Microsoft.EntityFrameworkCore;
using TrueTally.Core;
using TrueTally.Data.Entities;

namespace TrueTally.Data.Configurations;

internal static class Stage4ModelConfiguration
{
    public static void ApplyStage4Configuration(this ModelBuilder modelBuilder)
    {
        ConfigureLlmCalls(modelBuilder);
        ConfigureExtractionReviews(modelBuilder);
        ConfigureInstruments(modelBuilder);
        ConfigureValuationSnapshots(modelBuilder);
        ConfigureFixedDeposits(modelBuilder);
        ConfigureInsurancePolicies(modelBuilder);
        ConfigureLoans(modelBuilder);
        ConfigureSips(modelBuilder);
        ConfigureInstrumentCostAllocations(modelBuilder);
    }

    private static void ConfigureLlmCalls(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<LlmCallEntity>(b =>
        {
            b.ToTable("llm_calls", t =>
            {
                t.HasCheckConstraint("CK_llm_calls_purpose", CheckSql.InList("purpose", LlmCallPurposes.All));
                t.HasCheckConstraint("CK_llm_calls_outcome", CheckSql.InList("outcome", LlmCallOutcomes.All));
                t.HasCheckConstraint("CK_llm_calls_attempt", "[attempt] >= 1 AND [attempt] <= 2");
                t.HasCheckConstraint("CK_llm_calls_cost", "[cost_usd] >= 0");
                t.HasCheckConstraint("CK_llm_calls_tokens", "([input_tokens] IS NULL OR [input_tokens] >= 0) AND ([output_tokens] IS NULL OR [output_tokens] >= 0)");
                t.HasCheckConstraint("CK_llm_calls_latency", "[latency_ms] IS NULL OR [latency_ms] >= 0");
            });

            b.HasKey(x => x.Id);
            b.Property(x => x.Id).HasColumnName("id").HasColumnType("bigint").UseIdentityColumn();
            b.Property(x => x.Purpose).HasColumnName("purpose").HasColumnType("varchar(30)").IsRequired();
            b.Property(x => x.DocumentId).HasColumnName("document_id");
            b.Property(x => x.ModelRequested).HasColumnName("model_requested").HasColumnType("varchar(40)");
            b.Property(x => x.ModelReturned).HasColumnName("model_returned").HasColumnType("varchar(40)");
            b.Property(x => x.PromptVersion).HasColumnName("prompt_version").HasColumnType("varchar(20)");
            b.Property(x => x.SchemaVersion).HasColumnName("schema_version").HasColumnType("varchar(20)");
            b.Property(x => x.InputTokens).HasColumnName("input_tokens");
            b.Property(x => x.OutputTokens).HasColumnName("output_tokens");
            b.Property(x => x.CostUsd).HasColumnName("cost_usd").HasColumnType("decimal(10,6)").IsRequired();
            b.Property(x => x.LatencyMs).HasColumnName("latency_ms");
            b.Property(x => x.Outcome).HasColumnName("outcome").HasColumnType("varchar(16)").IsRequired();
            b.Property(x => x.Attempt).HasColumnName("attempt").HasColumnType("tinyint").IsRequired();
            b.Property(x => x.At).HasColumnName("at").HasColumnType("datetimeoffset(3)").IsRequired();

            b.HasIndex(x => x.At);
            b.HasIndex(x => x.DocumentId);
            b.HasOne<SourceDocumentEntity>()
                .WithMany()
                .HasForeignKey(x => x.DocumentId)
                .OnDelete(DeleteBehavior.Restrict);
        });
    }

    private static void ConfigureExtractionReviews(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<ExtractionReviewEntity>(b =>
        {
            b.ToTable("extraction_reviews", t =>
            {
                t.HasCheckConstraint("CK_extraction_reviews_state", CheckSql.InList("state", ExtractionReviewStates.All));
            });

            b.HasKey(x => x.Id);
            b.Property(x => x.Id).HasColumnName("id").UseIdentityColumn();
            b.Property(x => x.DocumentId).HasColumnName("document_id").IsRequired();
            b.Property(x => x.LlmCallId).HasColumnName("llm_call_id").HasColumnType("bigint");
            b.Property(x => x.ExtractedJson).HasColumnName("extracted_json").HasColumnType("nvarchar(max)").IsRequired();
            b.Property(x => x.FailedCheck).HasColumnName("failed_check").HasColumnType("varchar(60)");
            b.Property(x => x.FailedDetail).HasColumnName("failed_detail").HasColumnType("nvarchar(400)");
            b.Property(x => x.State).HasColumnName("state").HasColumnType("varchar(10)").IsRequired();
            CheckSql.ConfigureTimestamps(b, x => x.CreatedAt, x => x.UpdatedAt);

            b.HasIndex(x => new { x.State, x.CreatedAt });
            b.HasIndex(x => x.DocumentId);
            b.HasOne<SourceDocumentEntity>()
                .WithMany()
                .HasForeignKey(x => x.DocumentId)
                .OnDelete(DeleteBehavior.Restrict);
            b.HasOne<LlmCallEntity>()
                .WithMany()
                .HasForeignKey(x => x.LlmCallId)
                .OnDelete(DeleteBehavior.Restrict);
        });
    }

    private static void ConfigureInstruments(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<InstrumentEntity>(b =>
        {
            b.ToTable("instruments", t =>
            {
                t.HasCheckConstraint("CK_instruments_kind", CheckSql.InList("kind", InstrumentKinds.All));
                t.HasCheckConstraint("CK_instruments_currency", "LEN([currency]) = 3");
                t.HasCheckConstraint("CK_instruments_isin", "[isin] IS NULL OR LEN([isin]) = 12");
                t.HasCheckConstraint("CK_instruments_market_cap", CheckSql.NullableInList("market_cap", MarketCapTiers.All));
            });

            b.HasKey(x => x.Id);
            b.Property(x => x.Id).HasColumnName("id").UseIdentityColumn();
            b.Property(x => x.Kind).HasColumnName("kind").HasColumnType("varchar(10)").IsRequired();
            b.Property(x => x.Symbol).HasColumnName("symbol").HasColumnType("varchar(20)");
            b.Property(x => x.Isin).HasColumnName("isin").HasColumnType("char(12)");
            b.Property(x => x.Name).HasColumnName("name").HasColumnType("nvarchar(150)").IsRequired();
            b.Property(x => x.Sector).HasColumnName("sector").HasColumnType("nvarchar(60)");
            b.Property(x => x.MarketCap).HasColumnName("market_cap").HasColumnType("varchar(20)");
            b.Property(x => x.Currency).HasColumnName("currency").HasColumnType("char(3)").HasDefaultValue("INR").ValueGeneratedNever().IsRequired();
            CheckSql.ConfigureTimestamps(b, x => x.CreatedAt, x => x.UpdatedAt);

            b.HasIndex(x => x.Isin).IsUnique().HasFilter("[isin] IS NOT NULL");
            b.HasIndex(x => x.Symbol);
        });
    }

    private static void ConfigureValuationSnapshots(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<ValuationSnapshotEntity>(b =>
        {
            b.ToTable("valuation_snapshots", t =>
            {
                t.HasCheckConstraint("CK_valuation_snapshots_currency", "LEN([currency]) = 3");
                t.HasCheckConstraint("CK_valuation_snapshots_origin", CheckSql.InList("origin", ValuationOrigins.All));
                t.HasCheckConstraint("CK_valuation_snapshots_fx_source", CheckSql.NullableInList("fx_source", FxSources.All));
                t.HasCheckConstraint("CK_valuation_snapshots_fx_rate", "[fx_rate] IS NULL OR [fx_rate] > 0");
            });

            b.HasKey(x => x.Id);
            b.Property(x => x.Id).HasColumnName("id").UseIdentityColumn();
            b.Property(x => x.AccountId).HasColumnName("account_id").IsRequired();
            b.Property(x => x.InstrumentId).HasColumnName("instrument_id");
            b.Property(x => x.AsOf).HasColumnName("as_of").HasColumnType("date").IsRequired();
            b.Property(x => x.Units).HasColumnName("units").HasColumnType("decimal(18,8)");
            b.Property(x => x.Price).HasColumnName("price").HasColumnType("decimal(20,6)");
            b.Property(x => x.Value).HasColumnName("value").HasColumnType("decimal(18,6)").IsRequired();
            b.Property(x => x.Currency).HasColumnName("currency").HasColumnType("char(3)").HasDefaultValue("INR").ValueGeneratedNever().IsRequired();
            b.Property(x => x.ValueInr).HasColumnName("value_inr").HasColumnType("decimal(18,2)").IsRequired();
            b.Property(x => x.FxRate).HasColumnName("fx_rate").HasColumnType("decimal(18,6)");
            b.Property(x => x.FxSource).HasColumnName("fx_source").HasColumnType("varchar(12)");
            b.Property(x => x.CostInr).HasColumnName("cost_inr").HasColumnType("decimal(18,2)");
            b.Property(x => x.Origin).HasColumnName("origin").HasColumnType("varchar(10)").IsRequired();
            b.Property(x => x.DocumentId).HasColumnName("document_id");
            CheckSql.ConfigureTimestamps(b, x => x.CreatedAt, x => x.UpdatedAt);

            b.HasIndex(x => new { x.AccountId, x.InstrumentId, x.AsOf, x.Origin })
                .HasDatabaseName("IX_valuation_snapshots_account_instrument_asof_origin")
                .IsUnique()
                .HasFilter("[instrument_id] IS NOT NULL");

            b.HasIndex(x => new { x.AccountId, x.AsOf, x.Origin })
                .HasDatabaseName("IX_valuation_snapshots_account_whole_asof_origin")
                .IsUnique()
                .HasFilter("[instrument_id] IS NULL");

            b.HasOne<AccountEntity>()
                .WithMany()
                .HasForeignKey(x => x.AccountId)
                .OnDelete(DeleteBehavior.Restrict);
            b.HasOne<InstrumentEntity>()
                .WithMany()
                .HasForeignKey(x => x.InstrumentId)
                .OnDelete(DeleteBehavior.Restrict);
            b.HasOne<SourceDocumentEntity>()
                .WithMany()
                .HasForeignKey(x => x.DocumentId)
                .OnDelete(DeleteBehavior.Restrict);
        });
    }

    private static void ConfigureFixedDeposits(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<FixedDepositEntity>(b =>
        {
            b.ToTable("fixed_deposits", t =>
            {
                t.HasCheckConstraint("CK_fixed_deposits_kind", CheckSql.InList("kind", FixedDepositKinds.All));
                t.HasCheckConstraint("CK_fixed_deposits_compounding", CheckSql.InList("compounding", CompoundingFrequencies.All));
                t.HasCheckConstraint("CK_fixed_deposits_principal", "[principal_or_instalment] > 0");
                t.HasCheckConstraint("CK_fixed_deposits_rate", "[annual_rate_percent] >= 0");
                t.HasCheckConstraint("CK_fixed_deposits_dates", "[maturity_date] >= [start_date]");
                t.HasCheckConstraint("CK_fixed_deposits_maturity_amount", "[maturity_amount] IS NULL OR [maturity_amount] > 0");
            });

            b.HasKey(x => x.Id);
            b.Property(x => x.Id).HasColumnName("id").UseIdentityColumn();
            b.Property(x => x.AccountId).HasColumnName("account_id").IsRequired();
            b.Property(x => x.Kind).HasColumnName("kind").HasColumnType("varchar(4)").IsRequired();
            b.Property(x => x.PrincipalOrInstalment).HasColumnName("principal_or_instalment").HasColumnType("decimal(18,2)").IsRequired();
            b.Property(x => x.AnnualRatePercent).HasColumnName("annual_rate_percent").HasColumnType("decimal(7,4)").IsRequired();
            b.Property(x => x.Compounding).HasColumnName("compounding").HasColumnType("varchar(16)").IsRequired();
            b.Property(x => x.StartDate).HasColumnName("start_date").HasColumnType("date").IsRequired();
            b.Property(x => x.MaturityDate).HasColumnName("maturity_date").HasColumnType("date").IsRequired();
            b.Property(x => x.MaturityAmount).HasColumnName("maturity_amount").HasColumnType("decimal(18,2)");
            CheckSql.ConfigureTimestamps(b, x => x.CreatedAt, x => x.UpdatedAt);

            b.HasIndex(x => x.AccountId);
            b.HasOne<AccountEntity>()
                .WithMany()
                .HasForeignKey(x => x.AccountId)
                .OnDelete(DeleteBehavior.Restrict);
        });
    }

    private static void ConfigureInsurancePolicies(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<InsurancePolicyEntity>(b =>
        {
            b.ToTable("insurance_policies", t =>
            {
                t.HasCheckConstraint("CK_insurance_policies_kind", CheckSql.InList("kind", InsurancePolicyKinds.All));
                t.HasCheckConstraint("CK_insurance_policies_frequency", CheckSql.InList("frequency", PremiumFrequencies.All));
                t.HasCheckConstraint("CK_insurance_policies_sum_assured", "[sum_assured] >= 0");
                t.HasCheckConstraint("CK_insurance_policies_premium", "[premium] >= 0");
            });

            b.HasKey(x => x.Id);
            b.Property(x => x.Id).HasColumnName("id").UseIdentityColumn();
            b.Property(x => x.Name).HasColumnName("name").HasColumnType("nvarchar(120)").IsRequired();
            b.Property(x => x.Insurer).HasColumnName("insurer").HasColumnType("nvarchar(100)").IsRequired();
            b.Property(x => x.Kind).HasColumnName("kind").HasColumnType("varchar(12)").IsRequired();
            b.Property(x => x.SumAssured).HasColumnName("sum_assured").HasColumnType("decimal(18,2)").IsRequired();
            b.Property(x => x.Premium).HasColumnName("premium").HasColumnType("decimal(18,2)").IsRequired();
            b.Property(x => x.Frequency).HasColumnName("frequency").HasColumnType("varchar(16)").IsRequired();
            b.Property(x => x.RenewalDate).HasColumnName("renewal_date").HasColumnType("date");
            CheckSql.ConfigureTimestamps(b, x => x.CreatedAt, x => x.UpdatedAt);
        });
    }

    private static void ConfigureLoans(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<LoanEntity>(b =>
        {
            b.ToTable("loans", t =>
            {
                t.HasCheckConstraint("CK_loans_principal", "[principal] > 0");
                t.HasCheckConstraint("CK_loans_rate", "[annual_rate_percent] >= 0");
                t.HasCheckConstraint("CK_loans_emi", "[emi] IS NULL OR [emi] > 0");
                t.HasCheckConstraint("CK_loans_tenure", "[tenure_months] IS NULL OR [tenure_months] >= 1");
            });

            b.HasKey(x => x.Id);
            b.Property(x => x.Id).HasColumnName("id").UseIdentityColumn();
            b.Property(x => x.AccountId).HasColumnName("account_id").IsRequired();
            b.Property(x => x.CounterpartyId).HasColumnName("counterparty_id");
            b.Property(x => x.Principal).HasColumnName("principal").HasColumnType("decimal(18,2)").IsRequired();
            b.Property(x => x.AnnualRatePercent).HasColumnName("annual_rate_percent").HasColumnType("decimal(7,4)").IsRequired();
            b.Property(x => x.StartDate).HasColumnName("start_date").HasColumnType("date").IsRequired();
            b.Property(x => x.Emi).HasColumnName("emi").HasColumnType("decimal(18,2)");
            b.Property(x => x.TenureMonths).HasColumnName("tenure_months");
            b.Property(x => x.Purpose).HasColumnName("purpose").HasColumnType("nvarchar(200)");
            CheckSql.ConfigureTimestamps(b, x => x.CreatedAt, x => x.UpdatedAt);

            b.HasIndex(x => x.AccountId);
            b.HasOne<AccountEntity>()
                .WithMany()
                .HasForeignKey(x => x.AccountId)
                .OnDelete(DeleteBehavior.Restrict);
            b.HasOne<CounterpartyEntity>()
                .WithMany()
                .HasForeignKey(x => x.CounterpartyId)
                .OnDelete(DeleteBehavior.Restrict);
        });
    }

    private static void ConfigureSips(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<SipEntity>(b =>
        {
            b.ToTable("sips", t =>
            {
                t.HasCheckConstraint("CK_sips_amount_positive", "[amount] > 0");
                t.HasCheckConstraint("CK_sips_debit_day", "[debit_day] IS NULL OR ([debit_day] >= 1 AND [debit_day] <= 31)");
                t.HasCheckConstraint("CK_sips_frequency", CheckSql.InList("frequency", SipFrequencies.All));
                t.HasCheckConstraint("CK_sips_date_range", "[end_date] IS NULL OR [start_date] IS NULL OR [end_date] >= [start_date]");
            });

            b.HasKey(x => x.Id);
            b.Property(x => x.Id).HasColumnName("id").UseIdentityColumn();
            b.Property(x => x.InstrumentId).HasColumnName("instrument_id").IsRequired();
            b.Property(x => x.AccountId).HasColumnName("account_id");
            b.Property(x => x.SourceAccountId).HasColumnName("source_account_id");
            b.Property(x => x.LabelPattern).HasColumnName("label_pattern").HasColumnType("nvarchar(120)").IsRequired();
            b.Property(x => x.Amount).HasColumnName("amount").HasColumnType("decimal(18,2)").IsRequired();
            b.Property(x => x.MatchExactAmount).HasColumnName("match_exact_amount").HasColumnType("bit").HasDefaultValue(true).IsRequired();
            b.Property(x => x.DebitDay).HasColumnName("debit_day").HasColumnType("tinyint");
            b.Property(x => x.Frequency).HasColumnName("frequency").HasColumnType("varchar(12)").IsRequired();
            b.Property(x => x.Active).HasColumnName("active").HasColumnType("bit").HasDefaultValue(true).IsRequired();
            b.Property(x => x.StartDate).HasColumnName("start_date").HasColumnType("date");
            b.Property(x => x.EndDate).HasColumnName("end_date").HasColumnType("date");
            CheckSql.ConfigureTimestamps(b, x => x.CreatedAt, x => x.UpdatedAt);

            b.HasIndex(x => x.InstrumentId);
            b.HasIndex(x => x.Active);
            b.HasOne<InstrumentEntity>()
                .WithMany()
                .HasForeignKey(x => x.InstrumentId)
                .OnDelete(DeleteBehavior.Restrict);
            b.HasOne<AccountEntity>()
                .WithMany()
                .HasForeignKey(x => x.AccountId)
                .OnDelete(DeleteBehavior.Restrict);
            b.HasOne<AccountEntity>()
                .WithMany()
                .HasForeignKey(x => x.SourceAccountId)
                .OnDelete(DeleteBehavior.Restrict);
        });
    }

    private static void ConfigureInstrumentCostAllocations(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<InstrumentCostAllocationEntity>(b =>
        {
            b.ToTable("instrument_cost_allocations", t =>
            {
                t.HasCheckConstraint("CK_instrument_cost_allocations_kind", CheckSql.InList("kind", CostAllocationKinds.All));
                t.HasCheckConstraint("CK_instrument_cost_allocations_amount", "[amount_inr] <> 0");
            });

            b.HasKey(x => x.Id);
            b.Property(x => x.Id).HasColumnName("id").UseIdentityColumn();
            b.Property(x => x.InstrumentId).HasColumnName("instrument_id").IsRequired();
            b.Property(x => x.SourceAccountId).HasColumnName("source_account_id");
            b.Property(x => x.AllocationDate).HasColumnName("allocation_date").HasColumnType("date").IsRequired();
            b.Property(x => x.AmountInr).HasColumnName("amount_inr").HasColumnType("decimal(18,2)").IsRequired();
            b.Property(x => x.Kind).HasColumnName("kind").HasColumnType("varchar(16)").IsRequired();
            b.Property(x => x.Note).HasColumnName("note").HasColumnType("nvarchar(200)");
            CheckSql.ConfigureTimestamps(b, x => x.CreatedAt, x => x.UpdatedAt);

            b.HasIndex(x => x.InstrumentId);
            b.HasIndex(x => x.SourceAccountId);
            b.HasIndex(x => x.AllocationDate);
            b.HasOne<InstrumentEntity>()
                .WithMany()
                .HasForeignKey(x => x.InstrumentId)
                .OnDelete(DeleteBehavior.Restrict);
            b.HasOne<AccountEntity>()
                .WithMany()
                .HasForeignKey(x => x.SourceAccountId)
                .OnDelete(DeleteBehavior.Restrict);
        });
    }
}
