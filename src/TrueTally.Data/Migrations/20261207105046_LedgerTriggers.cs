using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TrueTally.Data.Migrations
{
    /// <inheritdoc />
    public partial class LedgerTriggers : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                CREATE OR ALTER TRIGGER [tt].[trg_statement_lines_immutable]
                ON [tt].[statement_lines]
                INSTEAD OF UPDATE
                AS
                BEGIN
                    SET NOCOUNT ON;
                    THROW 50005, 'Statement lines are immutable and cannot be updated.', 1;
                END;
                """);

            migrationBuilder.Sql("""
                CREATE OR ALTER TRIGGER [tt].[trg_entries_post]
                ON [tt].[entries]
                AFTER INSERT, UPDATE
                AS
                BEGIN
                    SET NOCOUNT ON;
                    IF NOT EXISTS (SELECT 1 FROM inserted) AND NOT EXISTS (SELECT 1 FROM deleted)
                        RETURN;

                    IF EXISTS (
                        SELECT 1
                        FROM inserted i
                        LEFT JOIN deleted d ON d.id = i.id
                        WHERE d.id IS NULL AND i.posted = 1
                    )
                    BEGIN
                        THROW 50001, 'Cannot insert an entry with posted = 1; insert postings first then set posted = 1.', 1;
                    END;

                    IF EXISTS (
                        SELECT 1
                        FROM inserted i
                        INNER JOIN deleted d ON d.id = i.id
                        WHERE d.posted = 1 AND i.posted = 0
                    )
                    BEGIN
                        THROW 50002, 'Cannot unpost a posted entry.', 1;
                    END;

                    IF EXISTS (
                        SELECT 1
                        FROM inserted i
                        INNER JOIN deleted d ON d.id = i.id
                        OUTER APPLY (
                            SELECT COUNT_BIG(*) AS posting_count, COALESCE(SUM(p.amount), CAST(0.00 AS decimal(18,2))) AS posting_sum
                            FROM [tt].[postings] p
                            WHERE p.entry_id = i.id
                        ) agg
                        WHERE d.posted = 0 AND i.posted = 1
                          AND (agg.posting_count < 2 OR agg.posting_sum <> 0.00)
                    )
                    BEGIN
                        THROW 50001, 'Cannot post entry: postings must number at least 2 and sum to zero.', 1;
                    END;
                END;
                """);

            migrationBuilder.Sql("""
                CREATE OR ALTER TRIGGER [tt].[trg_postings_lock]
                ON [tt].[postings]
                AFTER INSERT, UPDATE, DELETE
                AS
                BEGIN
                    SET NOCOUNT ON;
                    IF NOT EXISTS (SELECT 1 FROM inserted) AND NOT EXISTS (SELECT 1 FROM deleted)
                        RETURN;

                    IF EXISTS (
                        SELECT 1
                        FROM inserted i
                        INNER JOIN [tt].[entries] e ON e.id = i.entry_id
                        WHERE e.posted = 1
                    )
                    BEGIN
                        THROW 50003, 'Posted postings cannot be inserted or updated.', 1;
                    END;

                    IF EXISTS (SELECT 1 FROM inserted) AND EXISTS (
                        SELECT 1
                        FROM deleted d
                        INNER JOIN [tt].[entries] e ON e.id = d.entry_id
                        WHERE e.posted = 1
                    )
                    BEGIN
                        THROW 50003, 'Posted postings cannot be updated.', 1;
                    END;

                    IF NOT EXISTS (SELECT 1 FROM inserted)
                    BEGIN
                        DECLARE @replaceId bigint = TRY_CAST(SESSION_CONTEXT(N'tt.replace_derived') AS bigint);
                        IF EXISTS (
                            SELECT 1
                            FROM deleted d
                            INNER JOIN [tt].[entries] e ON e.id = d.entry_id
                            WHERE e.posted = 1
                              AND NOT (e.origin = 'derived' AND @replaceId IS NOT NULL AND e.id = @replaceId)
                        )
                        BEGIN
                            THROW 50003, 'Posted postings cannot be deleted unless replacing a derived entry.', 1;
                        END;
                    END;
                END;
                """);

            migrationBuilder.Sql("""
                CREATE OR ALTER TRIGGER [tt].[trg_entries_delete]
                ON [tt].[entries]
                INSTEAD OF DELETE
                AS
                BEGIN
                    SET NOCOUNT ON;
                    IF NOT EXISTS (SELECT 1 FROM deleted)
                        RETURN;

                    DECLARE @replaceId bigint = TRY_CAST(SESSION_CONTEXT(N'tt.replace_derived') AS bigint);

                    IF EXISTS (
                        SELECT 1
                        FROM deleted d
                        WHERE d.origin <> 'derived'
                           OR @replaceId IS NULL
                           OR d.id <> @replaceId
                    )
                    BEGIN
                        THROW 50004, 'Only derived entries matching SESSION_CONTEXT(''tt.replace_derived'') can be deleted.', 1;
                    END;

                    DELETE p
                    FROM [tt].[postings] p
                    INNER JOIN deleted d ON d.id = p.entry_id;

                    DELETE e
                    FROM [tt].[entries] e
                    INNER JOIN deleted d ON d.id = e.id;
                END;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS [tt].[trg_entries_delete];");
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS [tt].[trg_postings_lock];");
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS [tt].[trg_entries_post];");
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS [tt].[trg_statement_lines_immutable];");
        }
    }
}
