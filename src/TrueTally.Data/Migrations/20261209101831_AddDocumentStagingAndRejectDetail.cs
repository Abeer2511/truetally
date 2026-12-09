using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TrueTally.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddDocumentStagingAndRejectDetail : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "reject_detail",
                schema: "tt",
                table: "source_documents",
                type: "nvarchar(400)",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "staged_statement_sections",
                schema: "tt",
                columns: table => new
                {
                    id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    document_id = table.Column<int>(type: "int", nullable: false),
                    section_index = table.Column<int>(type: "int", nullable: false),
                    account_type = table.Column<string>(type: "varchar(40)", nullable: false),
                    is_liability = table.Column<bool>(type: "bit", nullable: false, defaultValue: false),
                    masked_account_number = table.Column<string>(type: "varchar(32)", nullable: true),
                    masked_last4 = table.Column<string>(type: "char(4)", nullable: true),
                    matched_account_id = table.Column<int>(type: "int", nullable: true),
                    period_start = table.Column<DateOnly>(type: "date", nullable: false),
                    period_end = table.Column<DateOnly>(type: "date", nullable: false),
                    opening_balance = table.Column<decimal>(type: "decimal(18,2)", nullable: false),
                    closing_balance = table.Column<decimal>(type: "decimal(18,2)", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", nullable: false, defaultValueSql: "sysutcdatetime()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_staged_statement_sections", x => x.id);
                    table.CheckConstraint("CK_staged_sections_index", "[section_index] >= 0");
                    table.CheckConstraint("CK_staged_sections_range", "[period_end] >= [period_start]");
                    table.ForeignKey(
                        name: "FK_staged_statement_sections_accounts_matched_account_id",
                        column: x => x.matched_account_id,
                        principalSchema: "tt",
                        principalTable: "accounts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_staged_statement_sections_source_documents_document_id",
                        column: x => x.document_id,
                        principalSchema: "tt",
                        principalTable: "source_documents",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "staged_statement_lines",
                schema: "tt",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    section_id = table.Column<int>(type: "int", nullable: false),
                    document_id = table.Column<int>(type: "int", nullable: false),
                    line_index = table.Column<int>(type: "int", nullable: false),
                    posting_date = table.Column<DateOnly>(type: "date", nullable: false),
                    value_date = table.Column<DateOnly>(type: "date", nullable: true),
                    amount = table.Column<decimal>(type: "decimal(18,2)", nullable: false),
                    direction = table.Column<string>(type: "char(1)", nullable: false),
                    reference = table.Column<string>(type: "varchar(40)", nullable: true),
                    occurrence = table.Column<byte>(type: "tinyint", nullable: false),
                    description = table.Column<string>(type: "nvarchar(400)", nullable: false),
                    running_balance = table.Column<decimal>(type: "decimal(18,2)", nullable: true),
                    channel = table.Column<string>(type: "varchar(10)", nullable: false),
                    upi_kind = table.Column<string>(type: "varchar(3)", nullable: true),
                    counterparty_name = table.Column<string>(type: "nvarchar(100)", nullable: true),
                    counterparty_vpa = table.Column<string>(type: "varchar(100)", nullable: true),
                    counterparty_bank = table.Column<string>(type: "varchar(20)", nullable: true),
                    page = table.Column<short>(type: "smallint", nullable: false),
                    row_on_page = table.Column<short>(type: "smallint", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", nullable: false, defaultValueSql: "sysutcdatetime()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_staged_statement_lines", x => x.id);
                    table.CheckConstraint("CK_staged_lines_amount_positive", "[amount] > 0");
                    table.CheckConstraint("CK_staged_lines_channel", "[channel] IN ('upi', 'imps', 'neft', 'rtgs', 'ach', 'atm', 'card', 'rd', 'cheque', 'interest', 'charge', 'other')");
                    table.CheckConstraint("CK_staged_lines_direction", "[direction] IN ('D', 'C')");
                    table.CheckConstraint("CK_staged_lines_index", "[line_index] >= 0");
                    table.CheckConstraint("CK_staged_lines_occurrence", "[occurrence] >= 1");
                    table.CheckConstraint("CK_staged_lines_page", "[page] >= 1");
                    table.CheckConstraint("CK_staged_lines_row", "[row_on_page] >= 1");
                    table.CheckConstraint("CK_staged_lines_upi_kind", "[upi_kind] IS NULL OR [upi_kind] IN ('P2A', 'P2M', 'CR', 'DR')");
                    table.ForeignKey(
                        name: "FK_staged_statement_lines_source_documents_document_id",
                        column: x => x.document_id,
                        principalSchema: "tt",
                        principalTable: "source_documents",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_staged_statement_lines_staged_statement_sections_section_id",
                        column: x => x.section_id,
                        principalSchema: "tt",
                        principalTable: "staged_statement_sections",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_staged_statement_lines_document_id",
                schema: "tt",
                table: "staged_statement_lines",
                column: "document_id");

            migrationBuilder.CreateIndex(
                name: "IX_staged_statement_lines_section_id_line_index",
                schema: "tt",
                table: "staged_statement_lines",
                columns: new[] { "section_id", "line_index" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_staged_statement_sections_document_id_section_index",
                schema: "tt",
                table: "staged_statement_sections",
                columns: new[] { "document_id", "section_index" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_staged_statement_sections_matched_account_id",
                schema: "tt",
                table: "staged_statement_sections",
                column: "matched_account_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "staged_statement_lines",
                schema: "tt");

            migrationBuilder.DropTable(
                name: "staged_statement_sections",
                schema: "tt");

            migrationBuilder.DropColumn(
                name: "reject_detail",
                schema: "tt",
                table: "source_documents");
        }
    }
}
