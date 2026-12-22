using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TrueTally.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddCounterpartyRuleSplits : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "split_mode",
                schema: "tt",
                table: "counterparty_rules",
                type: "varchar(10)",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "counterparty_rule_splits",
                schema: "tt",
                columns: table => new
                {
                    id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    rule_id = table.Column<int>(type: "int", nullable: false),
                    category_id = table.Column<int>(type: "int", nullable: true),
                    account_id = table.Column<int>(type: "int", nullable: true),
                    amount = table.Column<decimal>(type: "decimal(18,2)", nullable: true),
                    percent = table.Column<decimal>(type: "decimal(7,2)", nullable: true),
                    bucket = table.Column<string>(type: "varchar(8)", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", nullable: false, defaultValueSql: "sysutcdatetime()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_counterparty_rule_splits", x => x.id);
                    table.CheckConstraint("CK_counterparty_rule_splits_bucket", "[bucket] IS NULL OR [bucket] IN ('need', 'want', 'none')");
                    table.CheckConstraint("CK_counterparty_rule_splits_target", "([account_id] IS NOT NULL AND [category_id] IS NULL) OR ([account_id] IS NULL AND [category_id] IS NOT NULL)");
                    table.CheckConstraint("CK_counterparty_rule_splits_value", "([amount] IS NOT NULL AND [amount] > 0 AND [percent] IS NULL) OR ([percent] IS NOT NULL AND [percent] > 0 AND [percent] <= 100 AND [amount] IS NULL)");
                    table.ForeignKey(
                        name: "FK_counterparty_rule_splits_accounts_account_id",
                        column: x => x.account_id,
                        principalSchema: "tt",
                        principalTable: "accounts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_counterparty_rule_splits_categories_category_id",
                        column: x => x.category_id,
                        principalSchema: "tt",
                        principalTable: "categories",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_counterparty_rule_splits_counterparty_rules_rule_id",
                        column: x => x.rule_id,
                        principalSchema: "tt",
                        principalTable: "counterparty_rules",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.UpdateData(
                schema: "tt",
                table: "counterparty_rules",
                keyColumn: "id",
                keyValue: 1,
                column: "split_mode",
                value: null);

            migrationBuilder.UpdateData(
                schema: "tt",
                table: "counterparty_rules",
                keyColumn: "id",
                keyValue: 2,
                column: "split_mode",
                value: null);

            migrationBuilder.UpdateData(
                schema: "tt",
                table: "counterparty_rules",
                keyColumn: "id",
                keyValue: 3,
                column: "split_mode",
                value: null);

            migrationBuilder.AddCheckConstraint(
                name: "CK_counterparty_rules_fixed_split_requires_amount",
                schema: "tt",
                table: "counterparty_rules",
                sql: "[split_mode] IS NULL OR [split_mode] <> 'fixed' OR [amount] IS NOT NULL");

            migrationBuilder.AddCheckConstraint(
                name: "CK_counterparty_rules_split_mode",
                schema: "tt",
                table: "counterparty_rules",
                sql: "[split_mode] IS NULL OR [split_mode] IN ('fixed', 'percent')");

            migrationBuilder.CreateIndex(
                name: "IX_counterparty_rule_splits_account_id",
                schema: "tt",
                table: "counterparty_rule_splits",
                column: "account_id");

            migrationBuilder.CreateIndex(
                name: "IX_counterparty_rule_splits_category_id",
                schema: "tt",
                table: "counterparty_rule_splits",
                column: "category_id");

            migrationBuilder.CreateIndex(
                name: "IX_counterparty_rule_splits_rule_id",
                schema: "tt",
                table: "counterparty_rule_splits",
                column: "rule_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "counterparty_rule_splits",
                schema: "tt");

            migrationBuilder.DropCheckConstraint(
                name: "CK_counterparty_rules_fixed_split_requires_amount",
                schema: "tt",
                table: "counterparty_rules");

            migrationBuilder.DropCheckConstraint(
                name: "CK_counterparty_rules_split_mode",
                schema: "tt",
                table: "counterparty_rules");

            migrationBuilder.DropColumn(
                name: "split_mode",
                schema: "tt",
                table: "counterparty_rules");
        }
    }
}
