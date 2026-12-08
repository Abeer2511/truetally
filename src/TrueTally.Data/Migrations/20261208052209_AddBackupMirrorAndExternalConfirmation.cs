using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TrueTally.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddBackupMirrorAndExternalConfirmation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "copied_to_mirror",
                schema: "tt",
                table: "backup_runs",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "external_confirmed_at",
                schema: "tt",
                table: "backup_runs",
                type: "datetimeoffset(3)",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "copied_to_mirror",
                schema: "tt",
                table: "backup_runs");

            migrationBuilder.DropColumn(
                name: "external_confirmed_at",
                schema: "tt",
                table: "backup_runs");
        }
    }
}
