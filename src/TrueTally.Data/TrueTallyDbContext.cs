using Microsoft.EntityFrameworkCore;
using TrueTally.Data.Configurations;
using TrueTally.Data.Entities;

namespace TrueTally.Data;

public sealed class TrueTallyDbContext(DbContextOptions<TrueTallyDbContext> options) : DbContext(options)
{
    public DbSet<AccountEntity> Accounts => Set<AccountEntity>();
    public DbSet<CategoryEntity> Categories => Set<CategoryEntity>();
    public DbSet<SourceDocumentEntity> SourceDocuments => Set<SourceDocumentEntity>();
    public DbSet<SourceDocumentContentEntity> SourceDocumentContents => Set<SourceDocumentContentEntity>();
    public DbSet<StagedStatementSectionEntity> StagedStatementSections => Set<StagedStatementSectionEntity>();
    public DbSet<StagedStatementLineEntity> StagedStatementLines => Set<StagedStatementLineEntity>();
    public DbSet<StatementPeriodEntity> StatementPeriods => Set<StatementPeriodEntity>();
    public DbSet<StatementLineEntity> StatementLines => Set<StatementLineEntity>();
    public DbSet<StatementLineSourceEntity> StatementLineSources => Set<StatementLineSourceEntity>();
    public DbSet<EntryEntity> Entries => Set<EntryEntity>();
    public DbSet<PostingEntity> Postings => Set<PostingEntity>();
    public DbSet<CounterpartyEntity> Counterparties => Set<CounterpartyEntity>();
    public DbSet<CounterpartyRuleEntity> CounterpartyRules => Set<CounterpartyRuleEntity>();
    public DbSet<CounterpartyRuleSplitEntity> CounterpartyRuleSplits => Set<CounterpartyRuleSplitEntity>();
    public DbSet<LabelEntity> Labels => Set<LabelEntity>();
    public DbSet<LabelSplitEntity> LabelSplits => Set<LabelSplitEntity>();
    public DbSet<TransferLinkEntity> TransferLinks => Set<TransferLinkEntity>();
    public DbSet<AuditLogEntity> AuditLog => Set<AuditLogEntity>();
    public DbSet<JobEntity> Jobs => Set<JobEntity>();
    public DbSet<BackupRunEntity> BackupRuns => Set<BackupRunEntity>();
    public DbSet<SettingEntity> Settings => Set<SettingEntity>();
    public DbSet<MonthCloseEntity> MonthCloses => Set<MonthCloseEntity>();
    public DbSet<CoverageExemptionEntity> CoverageExemptions => Set<CoverageExemptionEntity>();
    public DbSet<ImportSessionEntity> ImportSessions => Set<ImportSessionEntity>();
    public DbSet<LlmCallEntity> LlmCalls => Set<LlmCallEntity>();
    public DbSet<ExtractionReviewEntity> ExtractionReviews => Set<ExtractionReviewEntity>();
    public DbSet<InstrumentEntity> Instruments => Set<InstrumentEntity>();
    public DbSet<ValuationSnapshotEntity> ValuationSnapshots => Set<ValuationSnapshotEntity>();
    public DbSet<FixedDepositEntity> FixedDeposits => Set<FixedDepositEntity>();
    public DbSet<InsurancePolicyEntity> InsurancePolicies => Set<InsurancePolicyEntity>();
    public DbSet<LoanEntity> Loans => Set<LoanEntity>();
    public DbSet<SipEntity> Sips => Set<SipEntity>();
    public DbSet<InstrumentCostAllocationEntity> InstrumentCostAllocations => Set<InstrumentCostAllocationEntity>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        modelBuilder.HasDefaultSchema("tt");
        modelBuilder.ApplyStage1Configuration();
        modelBuilder.ApplyStage3Configuration();
        modelBuilder.ApplyStage4Configuration();
    }
}
