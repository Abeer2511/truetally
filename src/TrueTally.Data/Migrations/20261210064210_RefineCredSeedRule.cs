using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TrueTally.Data.Migrations
{
    /// <inheritdoc />
    public partial class RefineCredSeedRule : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.UpdateData(
                schema: "tt",
                table: "counterparty_rules",
                keyColumn: "id",
                keyValue: 2,
                columns: new[] { "direction", "match_field" },
                values: new object[] { "D", "name_prefix" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.UpdateData(
                schema: "tt",
                table: "counterparty_rules",
                keyColumn: "id",
                keyValue: 2,
                columns: new[] { "direction", "match_field" },
                values: new object[] { null, "descriptor_contains" });
        }
    }
}
