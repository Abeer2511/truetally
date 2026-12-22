using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TrueTally.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddChatKbLlmPurpose : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_llm_calls_purpose",
                schema: "tt",
                table: "llm_calls");

            migrationBuilder.AddCheckConstraint(
                name: "CK_llm_calls_purpose",
                schema: "tt",
                table: "llm_calls",
                sql: "[purpose] IN ('extract_card', 'extract_payslip', 'extract_form16', 'extract_epf', 'extract_ppf', 'onboard_bank', 'diff_bank', 'advise', 'chat_kb')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_llm_calls_purpose",
                schema: "tt",
                table: "llm_calls");

            migrationBuilder.AddCheckConstraint(
                name: "CK_llm_calls_purpose",
                schema: "tt",
                table: "llm_calls",
                sql: "[purpose] IN ('extract_card', 'extract_payslip', 'extract_form16', 'extract_epf', 'extract_ppf', 'onboard_bank', 'diff_bank', 'advise')");
        }
    }
}
