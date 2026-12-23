using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TrueTally.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddPortfolioCostAndInstrumentTags : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "market_cap",
                schema: "tt",
                table: "instruments",
                type: "varchar(20)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "sector",
                schema: "tt",
                table: "instruments",
                type: "nvarchar(60)",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "instrument_cost_allocations",
                schema: "tt",
                columns: table => new
                {
                    id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    instrument_id = table.Column<int>(type: "int", nullable: false),
                    source_account_id = table.Column<int>(type: "int", nullable: true),
                    allocation_date = table.Column<DateOnly>(type: "date", nullable: false),
                    amount_inr = table.Column<decimal>(type: "decimal(18,2)", nullable: false),
                    kind = table.Column<string>(type: "varchar(16)", nullable: false),
                    note = table.Column<string>(type: "nvarchar(200)", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", nullable: false, defaultValueSql: "sysutcdatetime()"),
                    updated_at = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", nullable: false, defaultValueSql: "sysutcdatetime()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_instrument_cost_allocations", x => x.id);
                    table.CheckConstraint("CK_instrument_cost_allocations_amount", "[amount_inr] <> 0");
                    table.CheckConstraint("CK_instrument_cost_allocations_kind", "[kind] IN ('initial', 'buy', 'sell', 'adjustment')");
                    table.ForeignKey(
                        name: "FK_instrument_cost_allocations_accounts_source_account_id",
                        column: x => x.source_account_id,
                        principalSchema: "tt",
                        principalTable: "accounts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_instrument_cost_allocations_instruments_instrument_id",
                        column: x => x.instrument_id,
                        principalSchema: "tt",
                        principalTable: "instruments",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.AddCheckConstraint(
                name: "CK_instruments_market_cap",
                schema: "tt",
                table: "instruments",
                sql: "[market_cap] IS NULL OR [market_cap] IN ('large_cap', 'mid_cap', 'small_cap', 'multi_cap', 'international', 'debt', 'other')");

            migrationBuilder.CreateIndex(
                name: "IX_instrument_cost_allocations_allocation_date",
                schema: "tt",
                table: "instrument_cost_allocations",
                column: "allocation_date");

            migrationBuilder.CreateIndex(
                name: "IX_instrument_cost_allocations_instrument_id",
                schema: "tt",
                table: "instrument_cost_allocations",
                column: "instrument_id");

            migrationBuilder.CreateIndex(
                name: "IX_instrument_cost_allocations_source_account_id",
                schema: "tt",
                table: "instrument_cost_allocations",
                column: "source_account_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "instrument_cost_allocations",
                schema: "tt");

            migrationBuilder.DropCheckConstraint(
                name: "CK_instruments_market_cap",
                schema: "tt",
                table: "instruments");

            migrationBuilder.DropColumn(
                name: "market_cap",
                schema: "tt",
                table: "instruments");

            migrationBuilder.DropColumn(
                name: "sector",
                schema: "tt",
                table: "instruments");
        }
    }
}
