using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TrueTally.Data.Migrations
{
    /// <inheritdoc />
    public partial class AllowManualEntriesResetCleanup : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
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
                        DECLARE @cleanupAccountId int = TRY_CAST(SESSION_CONTEXT(N'tt.cleanup_account_opening') AS int);
                        DECLARE @resetManual int = TRY_CAST(SESSION_CONTEXT(N'tt.reset_manual_entries') AS int);
                        IF EXISTS (
                            SELECT 1
                            FROM deleted d
                            INNER JOIN [tt].[entries] e ON e.id = d.entry_id
                            WHERE e.posted = 1
                              AND NOT (
                                  (e.origin = 'derived' AND @replaceId IS NOT NULL AND e.id = @replaceId)
                                  OR (
                                      @cleanupAccountId IS NOT NULL
                                      AND TRIGGER_NESTLEVEL() >= 2
                                      AND e.origin = 'manual'
                                      AND e.kind = 'opening_balance'
                                      AND EXISTS (
                                          SELECT 1
                                          FROM deleted da
                                          WHERE da.entry_id = e.id AND da.account_id = @cleanupAccountId
                                      )
                                      AND NOT EXISTS (
                                          SELECT 1
                                          FROM deleted do
                                          WHERE do.entry_id = e.id AND do.account_id IS NOT NULL AND do.account_id <> @cleanupAccountId
                                      )
                                      AND NOT EXISTS (
                                          SELECT 1
                                          FROM [tt].[postings] rem
                                          WHERE rem.entry_id = e.id
                                      )
                                      AND NOT EXISTS (
                                          SELECT 1
                                          FROM [tt].[statement_lines] sl
                                          WHERE sl.account_id = @cleanupAccountId
                                      )
                                      AND NOT EXISTS (
                                          SELECT 1
                                          FROM [tt].[statement_periods] sp
                                          WHERE sp.account_id = @cleanupAccountId
                                      )
                                      AND NOT EXISTS (
                                          SELECT 1
                                          FROM [tt].[postings] px
                                          INNER JOIN [tt].[entries] ex ON ex.id = px.entry_id
                                          WHERE px.account_id = @cleanupAccountId AND ex.kind <> 'opening_balance'
                                      )
                                  )
                                  OR (
                                      @resetManual = 1
                                      AND TRIGGER_NESTLEVEL() >= 2
                                      AND e.origin = 'manual'
                                      AND NOT EXISTS (
                                          SELECT 1
                                          FROM [tt].[postings] rem
                                          WHERE rem.entry_id = e.id
                                      )
                                      AND NOT EXISTS (
                                          SELECT 1
                                          FROM [tt].[statement_lines]
                                      )
                                      AND NOT EXISTS (
                                          SELECT 1
                                          FROM [tt].[statement_periods]
                                      )
                                      AND NOT EXISTS (
                                          SELECT 1
                                          FROM [tt].[entries] ed
                                          WHERE ed.origin = 'derived'
                                      )
                                  )
                              )
                        )
                        BEGIN
                            THROW 50003, 'Posted postings cannot be deleted unless replacing a derived entry, cleaning up an unused account opening entry, or resetting manual entries.', 1;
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
                    DECLARE @cleanupAccountId int = TRY_CAST(SESSION_CONTEXT(N'tt.cleanup_account_opening') AS int);
                    DECLARE @resetManual int = TRY_CAST(SESSION_CONTEXT(N'tt.reset_manual_entries') AS int);

                    IF EXISTS (
                        SELECT 1
                        FROM deleted d
                        WHERE NOT (
                            (d.origin = 'derived' AND @replaceId IS NOT NULL AND d.id = @replaceId)
                            OR (
                                @cleanupAccountId IS NOT NULL
                                AND d.origin = 'manual'
                                AND d.kind = 'opening_balance'
                                AND EXISTS (
                                    SELECT 1
                                    FROM [tt].[postings] pa
                                    WHERE pa.entry_id = d.id AND pa.account_id = @cleanupAccountId
                                )
                                AND NOT EXISTS (
                                    SELECT 1
                                    FROM [tt].[postings] po
                                    WHERE po.entry_id = d.id AND po.account_id IS NOT NULL AND po.account_id <> @cleanupAccountId
                                )
                                AND NOT EXISTS (
                                    SELECT 1
                                    FROM [tt].[statement_lines] sl
                                    WHERE sl.account_id = @cleanupAccountId
                                )
                                AND NOT EXISTS (
                                    SELECT 1
                                    FROM [tt].[statement_periods] sp
                                    WHERE sp.account_id = @cleanupAccountId
                                )
                                AND NOT EXISTS (
                                    SELECT 1
                                    FROM [tt].[postings] px
                                    INNER JOIN [tt].[entries] ex ON ex.id = px.entry_id
                                    WHERE px.account_id = @cleanupAccountId AND ex.kind <> 'opening_balance'
                                )
                            )
                            OR (
                                @resetManual = 1
                                AND d.origin = 'manual'
                                AND NOT EXISTS (
                                    SELECT 1
                                    FROM [tt].[statement_lines]
                                )
                                AND NOT EXISTS (
                                    SELECT 1
                                    FROM [tt].[statement_periods]
                                )
                                AND NOT EXISTS (
                                    SELECT 1
                                    FROM [tt].[entries] ed
                                    WHERE ed.origin = 'derived'
                                )
                            )
                        )
                    )
                    BEGIN
                        THROW 50004, 'Only derived entries matching SESSION_CONTEXT(''tt.replace_derived''), unused account opening entries matching SESSION_CONTEXT(''tt.cleanup_account_opening''), or manual entries during reset (SESSION_CONTEXT(''tt.reset_manual_entries'') = 1) can be deleted.', 1;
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
                        DECLARE @cleanupAccountId int = TRY_CAST(SESSION_CONTEXT(N'tt.cleanup_account_opening') AS int);
                        IF EXISTS (
                            SELECT 1
                            FROM deleted d
                            INNER JOIN [tt].[entries] e ON e.id = d.entry_id
                            WHERE e.posted = 1
                              AND NOT (
                                  (e.origin = 'derived' AND @replaceId IS NOT NULL AND e.id = @replaceId)
                                  OR (
                                      @cleanupAccountId IS NOT NULL
                                      AND TRIGGER_NESTLEVEL() >= 2
                                      AND e.origin = 'manual'
                                      AND e.kind = 'opening_balance'
                                      AND EXISTS (
                                          SELECT 1
                                          FROM deleted da
                                          WHERE da.entry_id = e.id AND da.account_id = @cleanupAccountId
                                      )
                                      AND NOT EXISTS (
                                          SELECT 1
                                          FROM deleted do
                                          WHERE do.entry_id = e.id AND do.account_id IS NOT NULL AND do.account_id <> @cleanupAccountId
                                      )
                                      AND NOT EXISTS (
                                          SELECT 1
                                          FROM [tt].[postings] rem
                                          WHERE rem.entry_id = e.id
                                      )
                                      AND NOT EXISTS (
                                          SELECT 1
                                          FROM [tt].[statement_lines] sl
                                          WHERE sl.account_id = @cleanupAccountId
                                      )
                                      AND NOT EXISTS (
                                          SELECT 1
                                          FROM [tt].[statement_periods] sp
                                          WHERE sp.account_id = @cleanupAccountId
                                      )
                                      AND NOT EXISTS (
                                          SELECT 1
                                          FROM [tt].[postings] px
                                          INNER JOIN [tt].[entries] ex ON ex.id = px.entry_id
                                          WHERE px.account_id = @cleanupAccountId AND ex.kind <> 'opening_balance'
                                      )
                                  )
                              )
                        )
                        BEGIN
                            THROW 50003, 'Posted postings cannot be deleted unless replacing a derived entry or cleaning up an unused account opening entry.', 1;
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
                    DECLARE @cleanupAccountId int = TRY_CAST(SESSION_CONTEXT(N'tt.cleanup_account_opening') AS int);

                    IF EXISTS (
                        SELECT 1
                        FROM deleted d
                        WHERE NOT (
                            (d.origin = 'derived' AND @replaceId IS NOT NULL AND d.id = @replaceId)
                            OR (
                                @cleanupAccountId IS NOT NULL
                                AND d.origin = 'manual'
                                AND d.kind = 'opening_balance'
                                AND EXISTS (
                                    SELECT 1
                                    FROM [tt].[postings] pa
                                    WHERE pa.entry_id = d.id AND pa.account_id = @cleanupAccountId
                                )
                                AND NOT EXISTS (
                                    SELECT 1
                                    FROM [tt].[postings] po
                                    WHERE po.entry_id = d.id AND po.account_id IS NOT NULL AND po.account_id <> @cleanupAccountId
                                )
                                AND NOT EXISTS (
                                    SELECT 1
                                    FROM [tt].[statement_lines] sl
                                    WHERE sl.account_id = @cleanupAccountId
                                )
                                AND NOT EXISTS (
                                    SELECT 1
                                    FROM [tt].[statement_periods] sp
                                    WHERE sp.account_id = @cleanupAccountId
                                )
                                AND NOT EXISTS (
                                    SELECT 1
                                    FROM [tt].[postings] px
                                    INNER JOIN [tt].[entries] ex ON ex.id = px.entry_id
                                    WHERE px.account_id = @cleanupAccountId AND ex.kind <> 'opening_balance'
                                )
                            )
                        )
                    )
                    BEGIN
                        THROW 50004, 'Only derived entries matching SESSION_CONTEXT(''tt.replace_derived'') or unused account opening entries matching SESSION_CONTEXT(''tt.cleanup_account_opening'') can be deleted.', 1;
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
    }
}
