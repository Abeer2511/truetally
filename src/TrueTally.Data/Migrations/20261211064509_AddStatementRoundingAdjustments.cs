using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TrueTally.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddStatementRoundingAdjustments : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "rounding_adjustments_json",
                schema: "tt",
                table: "staged_statement_sections",
                type: "nvarchar(4000)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "rounding_key",
                schema: "tt",
                table: "entries",
                type: "varchar(128)",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_entries_rounding_key",
                schema: "tt",
                table: "entries",
                column: "rounding_key",
                unique: true,
                filter: "[rounding_key] IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_entries_rounding_key",
                schema: "tt",
                table: "entries");

            migrationBuilder.DropColumn(
                name: "rounding_adjustments_json",
                schema: "tt",
                table: "staged_statement_sections");

            migrationBuilder.DropColumn(
                name: "rounding_key",
                schema: "tt",
                table: "entries");
        }
    }
}
