using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TrueTally.Data.Migrations
{
    /// <inheritdoc />
    public partial class AccountMaturityDate : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateOnly>(
                name: "maturity_date",
                schema: "tt",
                table: "accounts",
                type: "date",
                nullable: true);

            migrationBuilder.UpdateData(
                schema: "tt",
                table: "accounts",
                keyColumn: "id",
                keyValue: 1,
                column: "maturity_date",
                value: null);

            migrationBuilder.UpdateData(
                schema: "tt",
                table: "accounts",
                keyColumn: "id",
                keyValue: 2,
                column: "maturity_date",
                value: null);

            migrationBuilder.UpdateData(
                schema: "tt",
                table: "accounts",
                keyColumn: "id",
                keyValue: 3,
                column: "maturity_date",
                value: null);

            migrationBuilder.AddCheckConstraint(
                name: "CK_accounts_maturity_date_after_opening",
                schema: "tt",
                table: "accounts",
                sql: "[maturity_date] IS NULL OR [maturity_date] > [opening_date]");

            migrationBuilder.AddCheckConstraint(
                name: "CK_accounts_maturity_date_kind",
                schema: "tt",
                table: "accounts",
                sql: "[maturity_date] IS NULL OR [kind] IN ('fd', 'rd')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_accounts_maturity_date_after_opening",
                schema: "tt",
                table: "accounts");

            migrationBuilder.DropCheckConstraint(
                name: "CK_accounts_maturity_date_kind",
                schema: "tt",
                table: "accounts");

            migrationBuilder.DropColumn(
                name: "maturity_date",
                schema: "tt",
                table: "accounts");
        }
    }
}
