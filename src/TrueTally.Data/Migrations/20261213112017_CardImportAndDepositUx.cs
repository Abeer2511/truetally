using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TrueTally.Data.Migrations
{
    /// <inheritdoc />
    public partial class CardImportAndDepositUx : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "detected_doc_type",
                schema: "tt",
                table: "source_documents",
                type: "varchar(30)",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "selected_account_id",
                schema: "tt",
                table: "source_documents",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "selected_doc_type",
                schema: "tt",
                table: "source_documents",
                type: "varchar(30)",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "annual_rate_percent",
                schema: "tt",
                table: "accounts",
                type: "decimal(7,4)",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "maturity_amount",
                schema: "tt",
                table: "accounts",
                type: "decimal(18,2)",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "principal_or_instalment",
                schema: "tt",
                table: "accounts",
                type: "decimal(18,2)",
                nullable: true);

            migrationBuilder.UpdateData(
                schema: "tt",
                table: "accounts",
                keyColumn: "id",
                keyValue: 1,
                columns: new[] { "annual_rate_percent", "maturity_amount", "principal_or_instalment" },
                values: new object[] { null, null, null });

            migrationBuilder.UpdateData(
                schema: "tt",
                table: "accounts",
                keyColumn: "id",
                keyValue: 2,
                columns: new[] { "annual_rate_percent", "maturity_amount", "principal_or_instalment" },
                values: new object[] { null, null, null });

            migrationBuilder.UpdateData(
                schema: "tt",
                table: "accounts",
                keyColumn: "id",
                keyValue: 3,
                columns: new[] { "annual_rate_percent", "maturity_amount", "principal_or_instalment" },
                values: new object[] { null, null, null });

            migrationBuilder.CreateIndex(
                name: "IX_source_documents_selected_account_id",
                schema: "tt",
                table: "source_documents",
                column: "selected_account_id");

            migrationBuilder.AddCheckConstraint(
                name: "CK_source_documents_detected_doc_type",
                schema: "tt",
                table: "source_documents",
                sql: "[detected_doc_type] IS NULL OR [detected_doc_type] IN ('sbi_statement', 'axis_statement', 'axis_card', 'sbi_card', 'icici_card', 'cdsl_cas', 'payslip', 'form16', 'epf_passbook', 'ppf_statement', 'indmoney_lrs', 'indmoney_wallet', 'indmoney_holdings', 'unknown')");

            migrationBuilder.AddCheckConstraint(
                name: "CK_source_documents_selected_doc_type",
                schema: "tt",
                table: "source_documents",
                sql: "[selected_doc_type] IS NULL OR [selected_doc_type] IN ('sbi_statement', 'axis_statement', 'axis_card', 'sbi_card', 'icici_card', 'cdsl_cas', 'payslip', 'form16', 'epf_passbook', 'ppf_statement', 'indmoney_lrs', 'indmoney_wallet', 'indmoney_holdings', 'unknown')");

            migrationBuilder.AddCheckConstraint(
                name: "CK_accounts_annual_rate_kind",
                schema: "tt",
                table: "accounts",
                sql: "[annual_rate_percent] IS NULL OR ([kind] IN ('fd', 'rd') AND [annual_rate_percent] >= 0 AND [annual_rate_percent] <= 100)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_accounts_maturity_amount_kind",
                schema: "tt",
                table: "accounts",
                sql: "[maturity_amount] IS NULL OR ([kind] IN ('fd', 'rd') AND [maturity_amount] > 0)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_accounts_principal_or_instalment_kind",
                schema: "tt",
                table: "accounts",
                sql: "[principal_or_instalment] IS NULL OR ([kind] IN ('fd', 'rd') AND [principal_or_instalment] > 0)");

            migrationBuilder.AddForeignKey(
                name: "FK_source_documents_accounts_selected_account_id",
                schema: "tt",
                table: "source_documents",
                column: "selected_account_id",
                principalSchema: "tt",
                principalTable: "accounts",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_source_documents_accounts_selected_account_id",
                schema: "tt",
                table: "source_documents");

            migrationBuilder.DropIndex(
                name: "IX_source_documents_selected_account_id",
                schema: "tt",
                table: "source_documents");

            migrationBuilder.DropCheckConstraint(
                name: "CK_source_documents_detected_doc_type",
                schema: "tt",
                table: "source_documents");

            migrationBuilder.DropCheckConstraint(
                name: "CK_source_documents_selected_doc_type",
                schema: "tt",
                table: "source_documents");

            migrationBuilder.DropCheckConstraint(
                name: "CK_accounts_annual_rate_kind",
                schema: "tt",
                table: "accounts");

            migrationBuilder.DropCheckConstraint(
                name: "CK_accounts_maturity_amount_kind",
                schema: "tt",
                table: "accounts");

            migrationBuilder.DropCheckConstraint(
                name: "CK_accounts_principal_or_instalment_kind",
                schema: "tt",
                table: "accounts");

            migrationBuilder.DropColumn(
                name: "detected_doc_type",
                schema: "tt",
                table: "source_documents");

            migrationBuilder.DropColumn(
                name: "selected_account_id",
                schema: "tt",
                table: "source_documents");

            migrationBuilder.DropColumn(
                name: "selected_doc_type",
                schema: "tt",
                table: "source_documents");

            migrationBuilder.DropColumn(
                name: "annual_rate_percent",
                schema: "tt",
                table: "accounts");

            migrationBuilder.DropColumn(
                name: "maturity_amount",
                schema: "tt",
                table: "accounts");

            migrationBuilder.DropColumn(
                name: "principal_or_instalment",
                schema: "tt",
                table: "accounts");
        }
    }
}
