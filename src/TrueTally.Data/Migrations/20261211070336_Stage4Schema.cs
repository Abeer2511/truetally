using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TrueTally.Data.Migrations
{
    /// <inheritdoc />
    public partial class Stage4Schema : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "fixed_deposits",
                schema: "tt",
                columns: table => new
                {
                    id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    account_id = table.Column<int>(type: "int", nullable: false),
                    kind = table.Column<string>(type: "varchar(4)", nullable: false),
                    principal_or_instalment = table.Column<decimal>(type: "decimal(18,2)", nullable: false),
                    annual_rate_percent = table.Column<decimal>(type: "decimal(7,4)", nullable: false),
                    compounding = table.Column<string>(type: "varchar(16)", nullable: false),
                    start_date = table.Column<DateOnly>(type: "date", nullable: false),
                    maturity_date = table.Column<DateOnly>(type: "date", nullable: false),
                    maturity_amount = table.Column<decimal>(type: "decimal(18,2)", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", nullable: false, defaultValueSql: "sysutcdatetime()"),
                    updated_at = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", nullable: false, defaultValueSql: "sysutcdatetime()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_fixed_deposits", x => x.id);
                    table.CheckConstraint("CK_fixed_deposits_compounding", "[compounding] IN ('monthly', 'quarterly', 'half_yearly', 'yearly', 'at_maturity')");
                    table.CheckConstraint("CK_fixed_deposits_dates", "[maturity_date] >= [start_date]");
                    table.CheckConstraint("CK_fixed_deposits_kind", "[kind] IN ('fd', 'rd')");
                    table.CheckConstraint("CK_fixed_deposits_maturity_amount", "[maturity_amount] IS NULL OR [maturity_amount] > 0");
                    table.CheckConstraint("CK_fixed_deposits_principal", "[principal_or_instalment] > 0");
                    table.CheckConstraint("CK_fixed_deposits_rate", "[annual_rate_percent] >= 0");
                    table.ForeignKey(
                        name: "FK_fixed_deposits_accounts_account_id",
                        column: x => x.account_id,
                        principalSchema: "tt",
                        principalTable: "accounts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "instruments",
                schema: "tt",
                columns: table => new
                {
                    id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    kind = table.Column<string>(type: "varchar(10)", nullable: false),
                    symbol = table.Column<string>(type: "varchar(20)", nullable: true),
                    isin = table.Column<string>(type: "char(12)", nullable: true),
                    name = table.Column<string>(type: "nvarchar(150)", nullable: false),
                    currency = table.Column<string>(type: "char(3)", nullable: false, defaultValue: "INR"),
                    created_at = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", nullable: false, defaultValueSql: "sysutcdatetime()"),
                    updated_at = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", nullable: false, defaultValueSql: "sysutcdatetime()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_instruments", x => x.id);
                    table.CheckConstraint("CK_instruments_currency", "LEN([currency]) = 3");
                    table.CheckConstraint("CK_instruments_isin", "[isin] IS NULL OR LEN([isin]) = 12");
                    table.CheckConstraint("CK_instruments_kind", "[kind] IN ('stock_in', 'mf', 'etf', 'stock_us', 'bond', 'other')");
                });

            migrationBuilder.CreateTable(
                name: "insurance_policies",
                schema: "tt",
                columns: table => new
                {
                    id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    name = table.Column<string>(type: "nvarchar(120)", nullable: false),
                    insurer = table.Column<string>(type: "nvarchar(100)", nullable: false),
                    kind = table.Column<string>(type: "varchar(12)", nullable: false),
                    sum_assured = table.Column<decimal>(type: "decimal(18,2)", nullable: false),
                    premium = table.Column<decimal>(type: "decimal(18,2)", nullable: false),
                    frequency = table.Column<string>(type: "varchar(16)", nullable: false),
                    renewal_date = table.Column<DateOnly>(type: "date", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", nullable: false, defaultValueSql: "sysutcdatetime()"),
                    updated_at = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", nullable: false, defaultValueSql: "sysutcdatetime()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_insurance_policies", x => x.id);
                    table.CheckConstraint("CK_insurance_policies_frequency", "[frequency] IN ('monthly', 'quarterly', 'half_yearly', 'yearly', 'single')");
                    table.CheckConstraint("CK_insurance_policies_kind", "[kind] IN ('term', 'health', 'vehicle', 'other')");
                    table.CheckConstraint("CK_insurance_policies_premium", "[premium] >= 0");
                    table.CheckConstraint("CK_insurance_policies_sum_assured", "[sum_assured] >= 0");
                });

            migrationBuilder.CreateTable(
                name: "llm_calls",
                schema: "tt",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    purpose = table.Column<string>(type: "varchar(30)", nullable: false),
                    document_id = table.Column<int>(type: "int", nullable: true),
                    model_requested = table.Column<string>(type: "varchar(40)", nullable: true),
                    model_returned = table.Column<string>(type: "varchar(40)", nullable: true),
                    prompt_version = table.Column<string>(type: "varchar(20)", nullable: true),
                    schema_version = table.Column<string>(type: "varchar(20)", nullable: true),
                    input_tokens = table.Column<int>(type: "int", nullable: true),
                    output_tokens = table.Column<int>(type: "int", nullable: true),
                    cost_usd = table.Column<decimal>(type: "decimal(10,6)", nullable: false),
                    latency_ms = table.Column<int>(type: "int", nullable: true),
                    outcome = table.Column<string>(type: "varchar(16)", nullable: false),
                    attempt = table.Column<byte>(type: "tinyint", nullable: false),
                    at = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_llm_calls", x => x.id);
                    table.CheckConstraint("CK_llm_calls_attempt", "[attempt] >= 1 AND [attempt] <= 2");
                    table.CheckConstraint("CK_llm_calls_cost", "[cost_usd] >= 0");
                    table.CheckConstraint("CK_llm_calls_latency", "[latency_ms] IS NULL OR [latency_ms] >= 0");
                    table.CheckConstraint("CK_llm_calls_outcome", "[outcome] IN ('ok', 'invalid_json', 'refused_size', 'http_error')");
                    table.CheckConstraint("CK_llm_calls_purpose", "[purpose] IN ('extract_card', 'extract_payslip', 'extract_form16', 'extract_epf', 'extract_ppf', 'onboard_bank', 'diff_bank', 'advise')");
                    table.CheckConstraint("CK_llm_calls_tokens", "([input_tokens] IS NULL OR [input_tokens] >= 0) AND ([output_tokens] IS NULL OR [output_tokens] >= 0)");
                    table.ForeignKey(
                        name: "FK_llm_calls_source_documents_document_id",
                        column: x => x.document_id,
                        principalSchema: "tt",
                        principalTable: "source_documents",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "loans",
                schema: "tt",
                columns: table => new
                {
                    id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    account_id = table.Column<int>(type: "int", nullable: false),
                    counterparty_id = table.Column<int>(type: "int", nullable: true),
                    principal = table.Column<decimal>(type: "decimal(18,2)", nullable: false),
                    annual_rate_percent = table.Column<decimal>(type: "decimal(7,4)", nullable: false),
                    start_date = table.Column<DateOnly>(type: "date", nullable: false),
                    emi = table.Column<decimal>(type: "decimal(18,2)", nullable: true),
                    tenure_months = table.Column<int>(type: "int", nullable: true),
                    purpose = table.Column<string>(type: "nvarchar(200)", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", nullable: false, defaultValueSql: "sysutcdatetime()"),
                    updated_at = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", nullable: false, defaultValueSql: "sysutcdatetime()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_loans", x => x.id);
                    table.CheckConstraint("CK_loans_emi", "[emi] IS NULL OR [emi] > 0");
                    table.CheckConstraint("CK_loans_principal", "[principal] > 0");
                    table.CheckConstraint("CK_loans_rate", "[annual_rate_percent] >= 0");
                    table.CheckConstraint("CK_loans_tenure", "[tenure_months] IS NULL OR [tenure_months] >= 1");
                    table.ForeignKey(
                        name: "FK_loans_accounts_account_id",
                        column: x => x.account_id,
                        principalSchema: "tt",
                        principalTable: "accounts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_loans_counterparties_counterparty_id",
                        column: x => x.counterparty_id,
                        principalSchema: "tt",
                        principalTable: "counterparties",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "valuation_snapshots",
                schema: "tt",
                columns: table => new
                {
                    id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    account_id = table.Column<int>(type: "int", nullable: false),
                    instrument_id = table.Column<int>(type: "int", nullable: true),
                    as_of = table.Column<DateOnly>(type: "date", nullable: false),
                    units = table.Column<decimal>(type: "decimal(18,8)", nullable: true),
                    price = table.Column<decimal>(type: "decimal(20,6)", nullable: true),
                    value = table.Column<decimal>(type: "decimal(18,6)", nullable: false),
                    currency = table.Column<string>(type: "char(3)", nullable: false, defaultValue: "INR"),
                    value_inr = table.Column<decimal>(type: "decimal(18,2)", nullable: false),
                    fx_rate = table.Column<decimal>(type: "decimal(18,6)", nullable: true),
                    fx_source = table.Column<string>(type: "varchar(12)", nullable: true),
                    cost_inr = table.Column<decimal>(type: "decimal(18,2)", nullable: true),
                    origin = table.Column<string>(type: "varchar(10)", nullable: false),
                    document_id = table.Column<int>(type: "int", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", nullable: false, defaultValueSql: "sysutcdatetime()"),
                    updated_at = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", nullable: false, defaultValueSql: "sysutcdatetime()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_valuation_snapshots", x => x.id);
                    table.CheckConstraint("CK_valuation_snapshots_currency", "LEN([currency]) = 3");
                    table.CheckConstraint("CK_valuation_snapshots_fx_rate", "[fx_rate] IS NULL OR [fx_rate] > 0");
                    table.CheckConstraint("CK_valuation_snapshots_fx_source", "[fx_source] IS NULL OR [fx_source] IN ('statement', 'indmoney', 'manual', 'derived')");
                    table.CheckConstraint("CK_valuation_snapshots_origin", "[origin] IN ('statement', 'estimate', 'manual')");
                    table.ForeignKey(
                        name: "FK_valuation_snapshots_accounts_account_id",
                        column: x => x.account_id,
                        principalSchema: "tt",
                        principalTable: "accounts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_valuation_snapshots_instruments_instrument_id",
                        column: x => x.instrument_id,
                        principalSchema: "tt",
                        principalTable: "instruments",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_valuation_snapshots_source_documents_document_id",
                        column: x => x.document_id,
                        principalSchema: "tt",
                        principalTable: "source_documents",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "extraction_reviews",
                schema: "tt",
                columns: table => new
                {
                    id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    document_id = table.Column<int>(type: "int", nullable: false),
                    llm_call_id = table.Column<long>(type: "bigint", nullable: true),
                    extracted_json = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    failed_check = table.Column<string>(type: "varchar(60)", nullable: true),
                    failed_detail = table.Column<string>(type: "nvarchar(400)", nullable: true),
                    state = table.Column<string>(type: "varchar(10)", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", nullable: false, defaultValueSql: "sysutcdatetime()"),
                    updated_at = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", nullable: false, defaultValueSql: "sysutcdatetime()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_extraction_reviews", x => x.id);
                    table.CheckConstraint("CK_extraction_reviews_state", "[state] IN ('open', 'fixed', 'discarded')");
                    table.ForeignKey(
                        name: "FK_extraction_reviews_llm_calls_llm_call_id",
                        column: x => x.llm_call_id,
                        principalSchema: "tt",
                        principalTable: "llm_calls",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_extraction_reviews_source_documents_document_id",
                        column: x => x.document_id,
                        principalSchema: "tt",
                        principalTable: "source_documents",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_extraction_reviews_document_id",
                schema: "tt",
                table: "extraction_reviews",
                column: "document_id");

            migrationBuilder.CreateIndex(
                name: "IX_extraction_reviews_llm_call_id",
                schema: "tt",
                table: "extraction_reviews",
                column: "llm_call_id");

            migrationBuilder.CreateIndex(
                name: "IX_extraction_reviews_state_created_at",
                schema: "tt",
                table: "extraction_reviews",
                columns: new[] { "state", "created_at" });

            migrationBuilder.CreateIndex(
                name: "IX_fixed_deposits_account_id",
                schema: "tt",
                table: "fixed_deposits",
                column: "account_id");

            migrationBuilder.CreateIndex(
                name: "IX_instruments_isin",
                schema: "tt",
                table: "instruments",
                column: "isin",
                unique: true,
                filter: "[isin] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_instruments_symbol",
                schema: "tt",
                table: "instruments",
                column: "symbol");

            migrationBuilder.CreateIndex(
                name: "IX_llm_calls_at",
                schema: "tt",
                table: "llm_calls",
                column: "at");

            migrationBuilder.CreateIndex(
                name: "IX_llm_calls_document_id",
                schema: "tt",
                table: "llm_calls",
                column: "document_id");

            migrationBuilder.CreateIndex(
                name: "IX_loans_account_id",
                schema: "tt",
                table: "loans",
                column: "account_id");

            migrationBuilder.CreateIndex(
                name: "IX_loans_counterparty_id",
                schema: "tt",
                table: "loans",
                column: "counterparty_id");

            migrationBuilder.CreateIndex(
                name: "IX_valuation_snapshots_account_instrument_asof_origin",
                schema: "tt",
                table: "valuation_snapshots",
                columns: new[] { "account_id", "instrument_id", "as_of", "origin" },
                unique: true,
                filter: "[instrument_id] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_valuation_snapshots_account_whole_asof_origin",
                schema: "tt",
                table: "valuation_snapshots",
                columns: new[] { "account_id", "as_of", "origin" },
                unique: true,
                filter: "[instrument_id] IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_valuation_snapshots_document_id",
                schema: "tt",
                table: "valuation_snapshots",
                column: "document_id");

            migrationBuilder.CreateIndex(
                name: "IX_valuation_snapshots_instrument_id",
                schema: "tt",
                table: "valuation_snapshots",
                column: "instrument_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "extraction_reviews",
                schema: "tt");

            migrationBuilder.DropTable(
                name: "fixed_deposits",
                schema: "tt");

            migrationBuilder.DropTable(
                name: "insurance_policies",
                schema: "tt");

            migrationBuilder.DropTable(
                name: "loans",
                schema: "tt");

            migrationBuilder.DropTable(
                name: "valuation_snapshots",
                schema: "tt");

            migrationBuilder.DropTable(
                name: "llm_calls",
                schema: "tt");

            migrationBuilder.DropTable(
                name: "instruments",
                schema: "tt");
        }
    }
}
