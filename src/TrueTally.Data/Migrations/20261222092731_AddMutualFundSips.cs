using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TrueTally.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddMutualFundSips : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "sips",
                schema: "tt",
                columns: table => new
                {
                    id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    instrument_id = table.Column<int>(type: "int", nullable: false),
                    account_id = table.Column<int>(type: "int", nullable: true),
                    source_account_id = table.Column<int>(type: "int", nullable: true),
                    label_pattern = table.Column<string>(type: "nvarchar(120)", nullable: false),
                    amount = table.Column<decimal>(type: "decimal(18,2)", nullable: false),
                    match_exact_amount = table.Column<bool>(type: "bit", nullable: false, defaultValue: true),
                    debit_day = table.Column<byte>(type: "tinyint", nullable: true),
                    frequency = table.Column<string>(type: "varchar(12)", nullable: false),
                    active = table.Column<bool>(type: "bit", nullable: false, defaultValue: true),
                    start_date = table.Column<DateOnly>(type: "date", nullable: true),
                    end_date = table.Column<DateOnly>(type: "date", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", nullable: false, defaultValueSql: "sysutcdatetime()"),
                    updated_at = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", nullable: false, defaultValueSql: "sysutcdatetime()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_sips", x => x.id);
                    table.CheckConstraint("CK_sips_amount_positive", "[amount] > 0");
                    table.CheckConstraint("CK_sips_date_range", "[end_date] IS NULL OR [start_date] IS NULL OR [end_date] >= [start_date]");
                    table.CheckConstraint("CK_sips_debit_day", "[debit_day] IS NULL OR ([debit_day] >= 1 AND [debit_day] <= 31)");
                    table.CheckConstraint("CK_sips_frequency", "[frequency] IN ('weekly', 'monthly', 'quarterly')");
                    table.ForeignKey(
                        name: "FK_sips_accounts_account_id",
                        column: x => x.account_id,
                        principalSchema: "tt",
                        principalTable: "accounts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_sips_accounts_source_account_id",
                        column: x => x.source_account_id,
                        principalSchema: "tt",
                        principalTable: "accounts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_sips_instruments_instrument_id",
                        column: x => x.instrument_id,
                        principalSchema: "tt",
                        principalTable: "instruments",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_sips_account_id",
                schema: "tt",
                table: "sips",
                column: "account_id");

            migrationBuilder.CreateIndex(
                name: "IX_sips_active",
                schema: "tt",
                table: "sips",
                column: "active");

            migrationBuilder.CreateIndex(
                name: "IX_sips_instrument_id",
                schema: "tt",
                table: "sips",
                column: "instrument_id");

            migrationBuilder.CreateIndex(
                name: "IX_sips_source_account_id",
                schema: "tt",
                table: "sips",
                column: "source_account_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "sips",
                schema: "tt");
        }
    }
}
