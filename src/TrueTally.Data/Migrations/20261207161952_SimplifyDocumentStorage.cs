using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TrueTally.Data.Migrations
{
    /// <inheritdoc />
    public partial class SimplifyDocumentStorage : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "document_passwords",
                schema: "tt");

            migrationBuilder.DropColumn(
                name: "stored_path",
                schema: "tt",
                table: "source_documents");

            migrationBuilder.CreateTable(
                name: "source_document_contents",
                schema: "tt",
                columns: table => new
                {
                    source_document_id = table.Column<int>(type: "int", nullable: false),
                    content = table.Column<byte[]>(type: "varbinary(max)", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", nullable: false, defaultValueSql: "sysutcdatetime()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_source_document_contents", x => x.source_document_id);
                    table.ForeignKey(
                        name: "FK_source_document_contents_source_documents_source_document_id",
                        column: x => x.source_document_id,
                        principalSchema: "tt",
                        principalTable: "source_documents",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "source_document_contents",
                schema: "tt");

            migrationBuilder.AddColumn<string>(
                name: "stored_path",
                schema: "tt",
                table: "source_documents",
                type: "nvarchar(400)",
                nullable: false,
                defaultValue: "");

            migrationBuilder.CreateTable(
                name: "document_passwords",
                schema: "tt",
                columns: table => new
                {
                    institution = table.Column<string>(type: "varchar(30)", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", nullable: false, defaultValueSql: "sysutcdatetime()"),
                    protected_value = table.Column<byte[]>(type: "varbinary(512)", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", nullable: false, defaultValueSql: "sysutcdatetime()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_document_passwords", x => x.institution);
                    table.CheckConstraint("CK_document_passwords_institution", "[institution] IN ('sbi', 'axis', 'sbi_card', 'icici', 'indmoney', 'cdsl', 'epfo', 'ppf_bank', 'self')");
                });
        }
    }
}
