using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TrueTally.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddAccountLoanGroup : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "loan_group",
                schema: "tt",
                table: "accounts",
                type: "nvarchar(60)",
                nullable: true);

            migrationBuilder.UpdateData(
                schema: "tt",
                table: "accounts",
                keyColumn: "id",
                keyValue: 1,
                column: "loan_group",
                value: null);

            migrationBuilder.UpdateData(
                schema: "tt",
                table: "accounts",
                keyColumn: "id",
                keyValue: 2,
                column: "loan_group",
                value: null);

            migrationBuilder.UpdateData(
                schema: "tt",
                table: "accounts",
                keyColumn: "id",
                keyValue: 3,
                column: "loan_group",
                value: null);

            migrationBuilder.AddCheckConstraint(
                name: "CK_accounts_loan_group_kind",
                schema: "tt",
                table: "accounts",
                sql: "[loan_group] IS NULL OR [kind] = 'money_lent'");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_accounts_loan_group_kind",
                schema: "tt",
                table: "accounts");

            migrationBuilder.DropColumn(
                name: "loan_group",
                schema: "tt",
                table: "accounts");
        }
    }
}
