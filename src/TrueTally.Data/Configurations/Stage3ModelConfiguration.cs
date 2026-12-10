using Microsoft.EntityFrameworkCore;
using TrueTally.Core;
using TrueTally.Data.Entities;

namespace TrueTally.Data.Configurations;

internal static class Stage3ModelConfiguration
{
    public static void ApplyStage3Configuration(this ModelBuilder modelBuilder)
    {
        ConfigureImportSessions(modelBuilder);
        ConfigureMonthCloses(modelBuilder);
        ConfigureCoverageExemptions(modelBuilder);
    }

    private static void ConfigureImportSessions(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<ImportSessionEntity>(b =>
        {
            b.ToTable("import_sessions", t =>
            {
                t.HasCheckConstraint(
                    "CK_import_sessions_target_month",
                    "[target_month] IS NULL OR (LEN([target_month]) = 7 AND [target_month] LIKE '[0-9][0-9][0-9][0-9]-[0-9][0-9]')");
                t.HasCheckConstraint(
                    "CK_import_sessions_documents_count",
                    "[documents_count] >= 0");
            });

            b.HasKey(x => x.Id);
            b.Property(x => x.Id).HasColumnName("id").UseIdentityColumn();
            b.Property(x => x.StartedAt).HasColumnName("started_at").HasColumnType("datetimeoffset(3)").IsRequired();
            b.Property(x => x.EndedAt).HasColumnName("ended_at").HasColumnType("datetimeoffset(3)");
            b.Property(x => x.TargetMonth).HasColumnName("target_month").HasColumnType("char(7)");
            b.Property(x => x.DocumentsCount).HasColumnName("documents_count").HasDefaultValue(0).IsRequired();
        });
    }

    private static void ConfigureMonthCloses(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<MonthCloseEntity>(b =>
        {
            b.ToTable("month_closes", t =>
            {
                t.HasCheckConstraint(
                    "CK_month_closes_year_month",
                    "LEN([year_month]) = 7 AND [year_month] LIKE '[0-9][0-9][0-9][0-9]-[0-9][0-9]'");
                t.HasCheckConstraint("CK_month_closes_state", CheckSql.InList("state", MonthCloseStates.All));
            });

            b.HasKey(x => x.YearMonth);
            b.Property(x => x.YearMonth).HasColumnName("year_month").HasColumnType("char(7)").IsRequired();
            b.Property(x => x.State).HasColumnName("state").HasColumnType("varchar(20)").IsRequired();
            b.Property(x => x.ClosedAt).HasColumnName("closed_at").HasColumnType("datetimeoffset(3)");
            b.Property(x => x.ReopenedAt).HasColumnName("reopened_at").HasColumnType("datetimeoffset(3)");
            b.Property(x => x.ImportSessionId).HasColumnName("import_session_id");

            b.HasOne<ImportSessionEntity>()
                .WithMany()
                .HasForeignKey(x => x.ImportSessionId)
                .OnDelete(DeleteBehavior.Restrict);
        });
    }

    private static void ConfigureCoverageExemptions(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<CoverageExemptionEntity>(b =>
        {
            b.ToTable("coverage_exemptions", t =>
            {
                t.HasCheckConstraint(
                    "CK_coverage_exemptions_year_month",
                    "LEN([year_month]) = 7 AND [year_month] LIKE '[0-9][0-9][0-9][0-9]-[0-9][0-9]'");
            });

            b.HasKey(x => new { x.AccountId, x.YearMonth });
            b.Property(x => x.AccountId).HasColumnName("account_id").IsRequired();
            b.Property(x => x.YearMonth).HasColumnName("year_month").HasColumnType("char(7)").IsRequired();
            b.Property(x => x.Reason).HasColumnName("reason").HasColumnType("nvarchar(100)");

            b.HasOne<AccountEntity>()
                .WithMany()
                .HasForeignKey(x => x.AccountId)
                .OnDelete(DeleteBehavior.Restrict);
        });
    }
}
