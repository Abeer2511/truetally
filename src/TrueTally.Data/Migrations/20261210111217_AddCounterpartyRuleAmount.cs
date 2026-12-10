using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TrueTally.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddCounterpartyRuleAmount : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "amount",
                schema: "tt",
                table: "counterparty_rules",
                type: "decimal(18,2)",
                nullable: true);

            migrationBuilder.UpdateData(
                schema: "tt",
                table: "counterparty_rules",
                keyColumn: "id",
                keyValue: 1,
                column: "amount",
                value: null);

            migrationBuilder.UpdateData(
                schema: "tt",
                table: "counterparty_rules",
                keyColumn: "id",
                keyValue: 2,
                column: "amount",
                value: null);

            migrationBuilder.UpdateData(
                schema: "tt",
                table: "counterparty_rules",
                keyColumn: "id",
                keyValue: 3,
                column: "amount",
                value: null);

            migrationBuilder.AddCheckConstraint(
                name: "CK_counterparty_rules_amount",
                schema: "tt",
                table: "counterparty_rules",
                sql: "[amount] IS NULL OR [amount] > 0");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_counterparty_rules_amount",
                schema: "tt",
                table: "counterparty_rules");

            migrationBuilder.DropColumn(
                name: "amount",
                schema: "tt",
                table: "counterparty_rules");
        }
    }
}
