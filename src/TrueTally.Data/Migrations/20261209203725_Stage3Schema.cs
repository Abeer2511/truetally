using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TrueTally.Data.Migrations
{
    /// <inheritdoc />
    public partial class Stage3Schema : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "matched_amount",
                schema: "tt",
                table: "transfer_links",
                type: "decimal(18,2)",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "coverage_exemptions",
                schema: "tt",
                columns: table => new
                {
                    account_id = table.Column<int>(type: "int", nullable: false),
                    year_month = table.Column<string>(type: "char(7)", nullable: false),
                    reason = table.Column<string>(type: "nvarchar(100)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_coverage_exemptions", x => new { x.account_id, x.year_month });
                    table.CheckConstraint("CK_coverage_exemptions_year_month", "LEN([year_month]) = 7 AND [year_month] LIKE '[0-9][0-9][0-9][0-9]-[0-9][0-9]'");
                    table.ForeignKey(
                        name: "FK_coverage_exemptions_accounts_account_id",
                        column: x => x.account_id,
                        principalSchema: "tt",
                        principalTable: "accounts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "import_sessions",
                schema: "tt",
                columns: table => new
                {
                    id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    started_at = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", nullable: false),
                    ended_at = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", nullable: true),
                    target_month = table.Column<string>(type: "char(7)", nullable: true),
                    documents_count = table.Column<int>(type: "int", nullable: false, defaultValue: 0)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_import_sessions", x => x.id);
                    table.CheckConstraint("CK_import_sessions_documents_count", "[documents_count] >= 0");
                    table.CheckConstraint("CK_import_sessions_target_month", "[target_month] IS NULL OR (LEN([target_month]) = 7 AND [target_month] LIKE '[0-9][0-9][0-9][0-9]-[0-9][0-9]')");
                });

            migrationBuilder.CreateTable(
                name: "month_closes",
                schema: "tt",
                columns: table => new
                {
                    year_month = table.Column<string>(type: "char(7)", nullable: false),
                    state = table.Column<string>(type: "varchar(20)", nullable: false),
                    closed_at = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", nullable: true),
                    reopened_at = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", nullable: true),
                    import_session_id = table.Column<int>(type: "int", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_month_closes", x => x.year_month);
                    table.CheckConstraint("CK_month_closes_state", "[state] IN ('open', 'closed', 'changed_after_close')");
                    table.CheckConstraint("CK_month_closes_year_month", "LEN([year_month]) = 7 AND [year_month] LIKE '[0-9][0-9][0-9][0-9]-[0-9][0-9]'");
                    table.ForeignKey(
                        name: "FK_month_closes_import_sessions_import_session_id",
                        column: x => x.import_session_id,
                        principalSchema: "tt",
                        principalTable: "import_sessions",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.AddCheckConstraint(
                name: "CK_transfer_links_matched_amount_positive",
                schema: "tt",
                table: "transfer_links",
                sql: "[matched_amount] IS NULL OR [matched_amount] > 0");

            migrationBuilder.CreateIndex(
                name: "IX_month_closes_import_session_id",
                schema: "tt",
                table: "month_closes",
                column: "import_session_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "coverage_exemptions",
                schema: "tt");

            migrationBuilder.DropTable(
                name: "month_closes",
                schema: "tt");

            migrationBuilder.DropTable(
                name: "import_sessions",
                schema: "tt");

            migrationBuilder.DropCheckConstraint(
                name: "CK_transfer_links_matched_amount_positive",
                schema: "tt",
                table: "transfer_links");

            migrationBuilder.DropColumn(
                name: "matched_amount",
                schema: "tt",
                table: "transfer_links");
        }
    }
}
