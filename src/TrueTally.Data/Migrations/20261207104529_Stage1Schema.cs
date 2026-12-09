using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace TrueTally.Data.Migrations
{
    /// <inheritdoc />
    public partial class Stage1Schema : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "tt");

            migrationBuilder.CreateTable(
                name: "accounts",
                schema: "tt",
                columns: table => new
                {
                    id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    kind = table.Column<string>(type: "varchar(20)", nullable: false),
                    name = table.Column<string>(type: "nvarchar(100)", nullable: false),
                    institution = table.Column<string>(type: "varchar(30)", nullable: false),
                    masked_identifier = table.Column<string>(type: "varchar(8)", nullable: true),
                    currency = table.Column<string>(type: "char(3)", nullable: false, defaultValue: "INR"),
                    opening_date = table.Column<DateOnly>(type: "date", nullable: false),
                    opening_balance = table.Column<decimal>(type: "decimal(18,2)", nullable: false),
                    is_spending_account = table.Column<bool>(type: "bit", nullable: false),
                    statement_due_day = table.Column<byte>(type: "tinyint", nullable: true),
                    archived_at = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", nullable: false, defaultValueSql: "sysutcdatetime()"),
                    updated_at = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", nullable: false, defaultValueSql: "sysutcdatetime()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_accounts", x => x.id);
                    table.CheckConstraint("CK_accounts_currency", "LEN([currency]) = 3");
                    table.CheckConstraint("CK_accounts_institution", "[institution] IN ('sbi', 'axis', 'sbi_card', 'icici', 'indmoney', 'cdsl', 'epfo', 'ppf_bank', 'self')");
                    table.CheckConstraint("CK_accounts_kind", "[kind] IN ('savings', 'credit_card', 'cash', 'epf', 'ppf', 'fd', 'rd', 'investment', 'us_broker', 'loan', 'money_lent', 'clearing')");
                    table.CheckConstraint("CK_accounts_statement_due_day", "[statement_due_day] IS NULL OR ([statement_due_day] >= 1 AND [statement_due_day] <= 31)");
                });

            migrationBuilder.CreateTable(
                name: "audit_log",
                schema: "tt",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    at = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", nullable: false),
                    actor = table.Column<string>(type: "varchar(8)", nullable: false),
                    action = table.Column<string>(type: "varchar(40)", nullable: false),
                    subject_table = table.Column<string>(type: "varchar(40)", nullable: false),
                    subject_id = table.Column<string>(type: "varchar(80)", nullable: false),
                    before_json = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    after_json = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", nullable: false, defaultValueSql: "sysutcdatetime()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_audit_log", x => x.id);
                    table.CheckConstraint("CK_audit_log_actor", "[actor] IN ('owner', 'system', 'deriver')");
                });

            migrationBuilder.CreateTable(
                name: "backup_runs",
                schema: "tt",
                columns: table => new
                {
                    id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    reason = table.Column<string>(type: "varchar(12)", nullable: false),
                    started_at = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", nullable: false),
                    finished_at = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", nullable: true),
                    status = table.Column<string>(type: "varchar(8)", nullable: false),
                    file_name = table.Column<string>(type: "varchar(120)", nullable: true),
                    size_bytes = table.Column<long>(type: "bigint", nullable: true),
                    sha256 = table.Column<byte[]>(type: "binary(32)", nullable: true),
                    copied_to_external = table.Column<bool>(type: "bit", nullable: false, defaultValue: false),
                    restore_verified_at = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", nullable: false, defaultValueSql: "sysutcdatetime()"),
                    updated_at = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", nullable: false, defaultValueSql: "sysutcdatetime()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_backup_runs", x => x.id);
                    table.CheckConstraint("CK_backup_runs_reason", "[reason] IN ('scheduled', 'pre_import', 'pre_migrate', 'manual')");
                    table.CheckConstraint("CK_backup_runs_size_bytes", "[size_bytes] IS NULL OR [size_bytes] >= 0");
                    table.CheckConstraint("CK_backup_runs_status", "[status] IN ('running', 'done', 'failed')");
                });

            migrationBuilder.CreateTable(
                name: "categories",
                schema: "tt",
                columns: table => new
                {
                    id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    kind = table.Column<string>(type: "varchar(10)", nullable: false),
                    name = table.Column<string>(type: "nvarchar(60)", nullable: false),
                    parent_id = table.Column<int>(type: "int", nullable: true),
                    default_bucket = table.Column<string>(type: "varchar(8)", nullable: false),
                    is_system = table.Column<bool>(type: "bit", nullable: false, defaultValue: false),
                    archived_at = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", nullable: false, defaultValueSql: "sysutcdatetime()"),
                    updated_at = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", nullable: false, defaultValueSql: "sysutcdatetime()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_categories", x => x.id);
                    table.CheckConstraint("CK_categories_default_bucket", "[default_bucket] IN ('need', 'want', 'none')");
                    table.CheckConstraint("CK_categories_kind", "[kind] IN ('income', 'expense', 'tax', 'equity', 'suspense')");
                    table.CheckConstraint("CK_categories_no_self_parent", "[parent_id] IS NULL OR [parent_id] <> [id]");
                    table.CheckConstraint("CK_categories_non_expense_bucket", "[kind] = 'expense' OR [default_bucket] = 'none'");
                    table.ForeignKey(
                        name: "FK_categories_categories_parent_id",
                        column: x => x.parent_id,
                        principalSchema: "tt",
                        principalTable: "categories",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "document_passwords",
                schema: "tt",
                columns: table => new
                {
                    institution = table.Column<string>(type: "varchar(30)", nullable: false),
                    protected_value = table.Column<byte[]>(type: "varbinary(512)", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", nullable: false, defaultValueSql: "sysutcdatetime()"),
                    updated_at = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", nullable: false, defaultValueSql: "sysutcdatetime()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_document_passwords", x => x.institution);
                    table.CheckConstraint("CK_document_passwords_institution", "[institution] IN ('sbi', 'axis', 'sbi_card', 'icici', 'indmoney', 'cdsl', 'epfo', 'ppf_bank', 'self')");
                });

            migrationBuilder.CreateTable(
                name: "jobs",
                schema: "tt",
                columns: table => new
                {
                    id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    kind = table.Column<string>(type: "varchar(20)", nullable: false),
                    subject_id = table.Column<int>(type: "int", nullable: true),
                    status = table.Column<string>(type: "varchar(8)", nullable: false),
                    attempts = table.Column<byte>(type: "tinyint", nullable: false, defaultValue: (byte)0),
                    error_code = table.Column<string>(type: "varchar(60)", nullable: true),
                    error_detail = table.Column<string>(type: "nvarchar(400)", nullable: true),
                    heartbeat_at = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", nullable: true),
                    started_at = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", nullable: true),
                    finished_at = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", nullable: false, defaultValueSql: "sysutcdatetime()"),
                    updated_at = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", nullable: false, defaultValueSql: "sysutcdatetime()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_jobs", x => x.id);
                    table.CheckConstraint("CK_jobs_kind", "[kind] IN ('parse_document', 'llm_extract', 'cas_parse', 'backup', 'rederive')");
                    table.CheckConstraint("CK_jobs_status", "[status] IN ('pending', 'running', 'done', 'failed')");
                });

            migrationBuilder.CreateTable(
                name: "settings",
                schema: "tt",
                columns: table => new
                {
                    key = table.Column<string>(type: "varchar(60)", nullable: false),
                    value_json = table.Column<string>(type: "nvarchar(2000)", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", nullable: false, defaultValueSql: "sysutcdatetime()"),
                    updated_at = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", nullable: false, defaultValueSql: "sysutcdatetime()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_settings", x => x.key);
                });

            migrationBuilder.CreateTable(
                name: "transfer_links",
                schema: "tt",
                columns: table => new
                {
                    id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    kind = table.Column<string>(type: "varchar(14)", nullable: false),
                    from_account_id = table.Column<int>(type: "int", nullable: false),
                    from_line_key = table.Column<string>(type: "char(64)", nullable: false),
                    to_account_id = table.Column<int>(type: "int", nullable: true),
                    to_line_key = table.Column<string>(type: "char(64)", nullable: true),
                    state = table.Column<string>(type: "varchar(10)", nullable: false),
                    matched_on = table.Column<string>(type: "varchar(10)", nullable: true),
                    decided_at = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", nullable: false, defaultValueSql: "sysutcdatetime()"),
                    updated_at = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", nullable: false, defaultValueSql: "sysutcdatetime()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_transfer_links", x => x.id);
                    table.CheckConstraint("CK_transfer_links_from_key_len", "LEN([from_line_key]) = 64");
                    table.CheckConstraint("CK_transfer_links_kind", "[kind] IN ('own_account', 'card_payment', 'investment', 'lrs', 'loan_given', 'loan_repaid')");
                    table.CheckConstraint("CK_transfer_links_matched_on", "[matched_on] IS NULL OR [matched_on] IN ('upi_ref', 'window', 'manual')");
                    table.CheckConstraint("CK_transfer_links_state", "[state] IN ('unmatched', 'suggested', 'confirmed', 'rejected')");
                    table.CheckConstraint("CK_transfer_links_to_key_len", "[to_line_key] IS NULL OR LEN([to_line_key]) = 64");
                    table.CheckConstraint("CK_transfer_links_to_pair", "([to_account_id] IS NULL AND [to_line_key] IS NULL) OR ([to_account_id] IS NOT NULL AND [to_line_key] IS NOT NULL)");
                });

            migrationBuilder.CreateTable(
                name: "source_documents",
                schema: "tt",
                columns: table => new
                {
                    id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    sha256 = table.Column<byte[]>(type: "binary(32)", nullable: false),
                    doc_type = table.Column<string>(type: "varchar(30)", nullable: false),
                    account_id = table.Column<int>(type: "int", nullable: true),
                    original_filename = table.Column<string>(type: "nvarchar(260)", nullable: false),
                    stored_path = table.Column<string>(type: "nvarchar(400)", nullable: false),
                    size_bytes = table.Column<int>(type: "int", nullable: false),
                    page_count = table.Column<short>(type: "smallint", nullable: true),
                    status = table.Column<string>(type: "varchar(12)", nullable: false),
                    reject_code = table.Column<string>(type: "varchar(60)", nullable: true),
                    parser_name = table.Column<string>(type: "varchar(60)", nullable: true),
                    parser_version = table.Column<string>(type: "varchar(20)", nullable: true),
                    received_at = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", nullable: false),
                    committed_at = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", nullable: false, defaultValueSql: "sysutcdatetime()"),
                    updated_at = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", nullable: false, defaultValueSql: "sysutcdatetime()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_source_documents", x => x.id);
                    table.CheckConstraint("CK_source_documents_doc_type", "[doc_type] IN ('sbi_statement', 'axis_statement', 'axis_card', 'sbi_card', 'icici_card', 'cdsl_cas', 'payslip', 'form16', 'epf_passbook', 'ppf_statement', 'indmoney_lrs', 'indmoney_wallet', 'indmoney_holdings', 'unknown')");
                    table.CheckConstraint("CK_source_documents_page_count", "[page_count] IS NULL OR [page_count] > 0");
                    table.CheckConstraint("CK_source_documents_size_bytes", "[size_bytes] >= 0");
                    table.CheckConstraint("CK_source_documents_status", "[status] IN ('received', 'parsing', 'parsed', 'committed', 'rejected', 'undone')");
                    table.ForeignKey(
                        name: "FK_source_documents_accounts_account_id",
                        column: x => x.account_id,
                        principalSchema: "tt",
                        principalTable: "accounts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "counterparties",
                schema: "tt",
                columns: table => new
                {
                    id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    display_name = table.Column<string>(type: "nvarchar(100)", nullable: false),
                    kind = table.Column<string>(type: "varchar(12)", nullable: false),
                    own_account_id = table.Column<int>(type: "int", nullable: true),
                    default_category_id = table.Column<int>(type: "int", nullable: true),
                    default_bucket = table.Column<string>(type: "varchar(8)", nullable: true),
                    default_entry_kind = table.Column<string>(type: "varchar(14)", nullable: true),
                    archived_at = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", nullable: false, defaultValueSql: "sysutcdatetime()"),
                    updated_at = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", nullable: false, defaultValueSql: "sysutcdatetime()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_counterparties", x => x.id);
                    table.CheckConstraint("CK_counterparties_default_bucket", "[default_bucket] IS NULL OR [default_bucket] IN ('need', 'want', 'none')");
                    table.CheckConstraint("CK_counterparties_default_entry_kind", "[default_entry_kind] IS NULL OR [default_entry_kind] IN ('spend', 'income', 'transfer', 'card_payment', 'investment', 'refund')");
                    table.CheckConstraint("CK_counterparties_kind", "[kind] IN ('person', 'merchant', 'own_account', 'employer', 'government', 'institution', 'other')");
                    table.ForeignKey(
                        name: "FK_counterparties_accounts_own_account_id",
                        column: x => x.own_account_id,
                        principalSchema: "tt",
                        principalTable: "accounts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_counterparties_categories_default_category_id",
                        column: x => x.default_category_id,
                        principalSchema: "tt",
                        principalTable: "categories",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "statement_lines",
                schema: "tt",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    account_id = table.Column<int>(type: "int", nullable: false),
                    line_key = table.Column<string>(type: "char(64)", nullable: false),
                    posting_date = table.Column<DateOnly>(type: "date", nullable: false),
                    value_date = table.Column<DateOnly>(type: "date", nullable: true),
                    amount = table.Column<decimal>(type: "decimal(18,2)", nullable: false),
                    direction = table.Column<string>(type: "char(1)", nullable: false),
                    currency = table.Column<string>(type: "char(3)", nullable: false),
                    reference = table.Column<string>(type: "varchar(40)", nullable: true),
                    occurrence = table.Column<byte>(type: "tinyint", nullable: false),
                    description = table.Column<string>(type: "nvarchar(400)", nullable: false),
                    running_balance = table.Column<decimal>(type: "decimal(18,2)", nullable: true),
                    channel = table.Column<string>(type: "varchar(10)", nullable: false),
                    upi_kind = table.Column<string>(type: "varchar(3)", nullable: true),
                    counterparty_name = table.Column<string>(type: "nvarchar(100)", nullable: true),
                    counterparty_vpa = table.Column<string>(type: "varchar(100)", nullable: true),
                    counterparty_bank = table.Column<string>(type: "varchar(20)", nullable: true),
                    parser_name = table.Column<string>(type: "varchar(60)", nullable: false),
                    parser_version = table.Column<string>(type: "varchar(20)", nullable: false),
                    first_document_id = table.Column<int>(type: "int", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", nullable: false, defaultValueSql: "sysutcdatetime()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_statement_lines", x => x.id);
                    table.CheckConstraint("CK_statement_lines_amount_positive", "[amount] > 0");
                    table.CheckConstraint("CK_statement_lines_channel", "[channel] IN ('upi', 'imps', 'neft', 'rtgs', 'ach', 'atm', 'card', 'rd', 'cheque', 'interest', 'charge', 'other')");
                    table.CheckConstraint("CK_statement_lines_currency", "LEN([currency]) = 3");
                    table.CheckConstraint("CK_statement_lines_direction", "[direction] IN ('D', 'C')");
                    table.CheckConstraint("CK_statement_lines_line_key_len", "LEN([line_key]) = 64");
                    table.CheckConstraint("CK_statement_lines_occurrence", "[occurrence] >= 1");
                    table.CheckConstraint("CK_statement_lines_upi_kind", "[upi_kind] IS NULL OR [upi_kind] IN ('P2A', 'P2M', 'CR', 'DR')");
                    table.ForeignKey(
                        name: "FK_statement_lines_accounts_account_id",
                        column: x => x.account_id,
                        principalSchema: "tt",
                        principalTable: "accounts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_statement_lines_source_documents_first_document_id",
                        column: x => x.first_document_id,
                        principalSchema: "tt",
                        principalTable: "source_documents",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "statement_periods",
                schema: "tt",
                columns: table => new
                {
                    id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    account_id = table.Column<int>(type: "int", nullable: false),
                    document_id = table.Column<int>(type: "int", nullable: false),
                    period_start = table.Column<DateOnly>(type: "date", nullable: false),
                    period_end = table.Column<DateOnly>(type: "date", nullable: false),
                    opening_balance = table.Column<decimal>(type: "decimal(18,2)", nullable: false),
                    closing_balance = table.Column<decimal>(type: "decimal(18,2)", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", nullable: false, defaultValueSql: "sysutcdatetime()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_statement_periods", x => x.id);
                    table.CheckConstraint("CK_statement_periods_range", "[period_end] >= [period_start]");
                    table.ForeignKey(
                        name: "FK_statement_periods_accounts_account_id",
                        column: x => x.account_id,
                        principalSchema: "tt",
                        principalTable: "accounts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_statement_periods_source_documents_document_id",
                        column: x => x.document_id,
                        principalSchema: "tt",
                        principalTable: "source_documents",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "counterparty_rules",
                schema: "tt",
                columns: table => new
                {
                    id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    counterparty_id = table.Column<int>(type: "int", nullable: false),
                    match_field = table.Column<string>(type: "varchar(24)", nullable: false),
                    pattern = table.Column<string>(type: "nvarchar(100)", nullable: false),
                    account_id = table.Column<int>(type: "int", nullable: true),
                    direction = table.Column<string>(type: "char(1)", nullable: true),
                    priority = table.Column<int>(type: "int", nullable: false),
                    effective_from = table.Column<DateOnly>(type: "date", nullable: true),
                    retired_at = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", nullable: true),
                    is_system = table.Column<bool>(type: "bit", nullable: false, defaultValue: false),
                    created_at = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", nullable: false, defaultValueSql: "sysutcdatetime()"),
                    updated_at = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", nullable: false, defaultValueSql: "sysutcdatetime()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_counterparty_rules", x => x.id);
                    table.CheckConstraint("CK_counterparty_rules_direction", "[direction] IS NULL OR [direction] IN ('D', 'C')");
                    table.CheckConstraint("CK_counterparty_rules_match_field", "[match_field] IN ('vpa_prefix', 'vpa_exact', 'name_prefix', 'name_contains', 'descriptor_contains', 'reference_exact', 'channel')");
                    table.ForeignKey(
                        name: "FK_counterparty_rules_accounts_account_id",
                        column: x => x.account_id,
                        principalSchema: "tt",
                        principalTable: "accounts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_counterparty_rules_counterparties_counterparty_id",
                        column: x => x.counterparty_id,
                        principalSchema: "tt",
                        principalTable: "counterparties",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "labels",
                schema: "tt",
                columns: table => new
                {
                    id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    account_id = table.Column<int>(type: "int", nullable: false),
                    line_key = table.Column<string>(type: "char(64)", nullable: false),
                    entry_kind = table.Column<string>(type: "varchar(20)", nullable: true),
                    counterparty_id = table.Column<int>(type: "int", nullable: true),
                    category_id = table.Column<int>(type: "int", nullable: true),
                    bucket = table.Column<string>(type: "varchar(8)", nullable: true),
                    note = table.Column<string>(type: "nvarchar(400)", nullable: true),
                    decide_later = table.Column<bool>(type: "bit", nullable: false, defaultValue: false),
                    source = table.Column<string>(type: "varchar(6)", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", nullable: false, defaultValueSql: "sysutcdatetime()"),
                    updated_at = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", nullable: false, defaultValueSql: "sysutcdatetime()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_labels", x => x.id);
                    table.CheckConstraint("CK_labels_bucket", "[bucket] IS NULL OR [bucket] IN ('need', 'want', 'none')");
                    table.CheckConstraint("CK_labels_entry_kind", "[entry_kind] IS NULL OR [entry_kind] IN ('spend', 'income', 'transfer', 'card_payment', 'investment', 'refund', 'opening_balance', 'adjustment', 'unclassified')");
                    table.CheckConstraint("CK_labels_line_key_len", "LEN([line_key]) = 64");
                    table.CheckConstraint("CK_labels_source", "[source] IN ('manual', 'llm')");
                    table.ForeignKey(
                        name: "FK_labels_categories_category_id",
                        column: x => x.category_id,
                        principalSchema: "tt",
                        principalTable: "categories",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_labels_counterparties_counterparty_id",
                        column: x => x.counterparty_id,
                        principalSchema: "tt",
                        principalTable: "counterparties",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "entries",
                schema: "tt",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    entry_date = table.Column<DateOnly>(type: "date", nullable: false),
                    kind = table.Column<string>(type: "varchar(20)", nullable: false),
                    origin = table.Column<string>(type: "varchar(8)", nullable: false),
                    description = table.Column<string>(type: "nvarchar(200)", nullable: false),
                    statement_line_id = table.Column<long>(type: "bigint", nullable: true),
                    document_id = table.Column<int>(type: "int", nullable: true),
                    reverses_entry_id = table.Column<long>(type: "bigint", nullable: true),
                    posted = table.Column<bool>(type: "bit", nullable: false, defaultValue: false),
                    posted_at = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", nullable: false, defaultValueSql: "sysutcdatetime()"),
                    updated_at = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", nullable: false, defaultValueSql: "sysutcdatetime()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_entries", x => x.id);
                    table.CheckConstraint("CK_entries_kind", "[kind] IN ('spend', 'income', 'transfer', 'card_payment', 'investment', 'refund', 'opening_balance', 'adjustment', 'unclassified')");
                    table.CheckConstraint("CK_entries_no_self_reverse", "[reverses_entry_id] IS NULL OR [reverses_entry_id] <> [id]");
                    table.CheckConstraint("CK_entries_origin", "[origin] IN ('derived', 'manual')");
                    table.ForeignKey(
                        name: "FK_entries_entries_reverses_entry_id",
                        column: x => x.reverses_entry_id,
                        principalSchema: "tt",
                        principalTable: "entries",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_entries_source_documents_document_id",
                        column: x => x.document_id,
                        principalSchema: "tt",
                        principalTable: "source_documents",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_entries_statement_lines_statement_line_id",
                        column: x => x.statement_line_id,
                        principalSchema: "tt",
                        principalTable: "statement_lines",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "statement_line_sources",
                schema: "tt",
                columns: table => new
                {
                    statement_line_id = table.Column<long>(type: "bigint", nullable: false),
                    document_id = table.Column<int>(type: "int", nullable: false),
                    page = table.Column<short>(type: "smallint", nullable: false),
                    row_on_page = table.Column<short>(type: "smallint", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", nullable: false, defaultValueSql: "sysutcdatetime()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_statement_line_sources", x => new { x.statement_line_id, x.document_id });
                    table.CheckConstraint("CK_statement_line_sources_page", "[page] >= 1");
                    table.CheckConstraint("CK_statement_line_sources_row", "[row_on_page] >= 1");
                    table.ForeignKey(
                        name: "FK_statement_line_sources_source_documents_document_id",
                        column: x => x.document_id,
                        principalSchema: "tt",
                        principalTable: "source_documents",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_statement_line_sources_statement_lines_statement_line_id",
                        column: x => x.statement_line_id,
                        principalSchema: "tt",
                        principalTable: "statement_lines",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "label_splits",
                schema: "tt",
                columns: table => new
                {
                    id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    label_id = table.Column<int>(type: "int", nullable: false),
                    category_id = table.Column<int>(type: "int", nullable: true),
                    account_id = table.Column<int>(type: "int", nullable: true),
                    amount = table.Column<decimal>(type: "decimal(18,2)", nullable: false),
                    bucket = table.Column<string>(type: "varchar(8)", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", nullable: false, defaultValueSql: "sysutcdatetime()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_label_splits", x => x.id);
                    table.CheckConstraint("CK_label_splits_amount_positive", "[amount] > 0");
                    table.CheckConstraint("CK_label_splits_bucket", "[bucket] IS NULL OR [bucket] IN ('need', 'want', 'none')");
                    table.CheckConstraint("CK_label_splits_target", "([account_id] IS NOT NULL AND [category_id] IS NULL) OR ([account_id] IS NULL AND [category_id] IS NOT NULL)");
                    table.ForeignKey(
                        name: "FK_label_splits_accounts_account_id",
                        column: x => x.account_id,
                        principalSchema: "tt",
                        principalTable: "accounts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_label_splits_categories_category_id",
                        column: x => x.category_id,
                        principalSchema: "tt",
                        principalTable: "categories",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_label_splits_labels_label_id",
                        column: x => x.label_id,
                        principalSchema: "tt",
                        principalTable: "labels",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "postings",
                schema: "tt",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    entry_id = table.Column<long>(type: "bigint", nullable: false),
                    account_id = table.Column<int>(type: "int", nullable: true),
                    category_id = table.Column<int>(type: "int", nullable: true),
                    amount = table.Column<decimal>(type: "decimal(18,2)", nullable: false),
                    original_amount = table.Column<decimal>(type: "decimal(18,6)", nullable: true),
                    original_currency = table.Column<string>(type: "char(3)", nullable: true),
                    fx_rate = table.Column<decimal>(type: "decimal(18,6)", nullable: true),
                    fx_source = table.Column<string>(type: "varchar(12)", nullable: true),
                    bucket_override = table.Column<string>(type: "varchar(8)", nullable: true),
                    memo = table.Column<string>(type: "nvarchar(200)", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", nullable: false, defaultValueSql: "sysutcdatetime()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_postings", x => x.id);
                    table.CheckConstraint("CK_postings_amount_nonzero", "[amount] <> 0");
                    table.CheckConstraint("CK_postings_bucket_override", "[bucket_override] IS NULL OR [bucket_override] IN ('need', 'want', 'none')");
                    table.CheckConstraint("CK_postings_fx_all_or_none", "([original_amount] IS NULL AND [original_currency] IS NULL AND [fx_rate] IS NULL) OR ([original_amount] IS NOT NULL AND [original_currency] IS NOT NULL AND [fx_rate] IS NOT NULL)");
                    table.CheckConstraint("CK_postings_fx_rate", "[fx_rate] IS NULL OR [fx_rate] > 0");
                    table.CheckConstraint("CK_postings_fx_source", "[fx_source] IS NULL OR [fx_source] IN ('statement', 'indmoney', 'manual', 'derived')");
                    table.CheckConstraint("CK_postings_original_currency", "[original_currency] IS NULL OR LEN([original_currency]) = 3");
                    table.CheckConstraint("CK_postings_target", "([account_id] IS NOT NULL AND [category_id] IS NULL) OR ([account_id] IS NULL AND [category_id] IS NOT NULL)");
                    table.ForeignKey(
                        name: "FK_postings_accounts_account_id",
                        column: x => x.account_id,
                        principalSchema: "tt",
                        principalTable: "accounts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_postings_categories_category_id",
                        column: x => x.category_id,
                        principalSchema: "tt",
                        principalTable: "categories",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_postings_entries_entry_id",
                        column: x => x.entry_id,
                        principalSchema: "tt",
                        principalTable: "entries",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.InsertData(
                schema: "tt",
                table: "accounts",
                columns: new[] { "id", "archived_at", "created_at", "currency", "institution", "is_spending_account", "kind", "masked_identifier", "name", "opening_balance", "opening_date", "statement_due_day", "updated_at" },
                values: new object[,]
                {
                    { 1, null, new DateTimeOffset(new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "INR", "self", false, "clearing", null, "Salary clearing", 0.00m, new DateOnly(2026, 1, 1), null, new DateTimeOffset(new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { 2, null, new DateTimeOffset(new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "INR", "self", false, "clearing", null, "Card payments in transit", 0.00m, new DateOnly(2026, 1, 1), null, new DateTimeOffset(new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { 3, null, new DateTimeOffset(new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "INR", "self", false, "clearing", null, "Transfers in transit", 0.00m, new DateOnly(2026, 1, 1), null, new DateTimeOffset(new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) }
                });

            migrationBuilder.InsertData(
                schema: "tt",
                table: "categories",
                columns: new[] { "id", "archived_at", "created_at", "default_bucket", "is_system", "kind", "name", "parent_id", "updated_at" },
                values: new object[,]
                {
                    { 1, null, new DateTimeOffset(new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "none", true, "suspense", "Unclassified", null, new DateTimeOffset(new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { 2, null, new DateTimeOffset(new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "none", true, "equity", "Opening balance", null, new DateTimeOffset(new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { 3, null, new DateTimeOffset(new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "none", true, "income", "Salary", null, new DateTimeOffset(new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { 4, null, new DateTimeOffset(new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "none", false, "income", "Interest", null, new DateTimeOffset(new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { 5, null, new DateTimeOffset(new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "none", false, "income", "Dividends", null, new DateTimeOffset(new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { 6, null, new DateTimeOffset(new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "none", false, "income", "Cashback and rewards", null, new DateTimeOffset(new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { 7, null, new DateTimeOffset(new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "none", false, "income", "Other income", null, new DateTimeOffset(new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { 8, null, new DateTimeOffset(new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "none", true, "tax", "Income tax (TDS)", null, new DateTimeOffset(new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { 9, null, new DateTimeOffset(new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "none", true, "tax", "Professional tax", null, new DateTimeOffset(new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { 10, null, new DateTimeOffset(new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "need", false, "expense", "Rent", null, new DateTimeOffset(new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { 11, null, new DateTimeOffset(new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "need", false, "expense", "Groceries", null, new DateTimeOffset(new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { 12, null, new DateTimeOffset(new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "need", false, "expense", "Utilities", null, new DateTimeOffset(new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { 13, null, new DateTimeOffset(new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "need", false, "expense", "Mobile and internet", null, new DateTimeOffset(new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { 14, null, new DateTimeOffset(new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "need", false, "expense", "Fuel", null, new DateTimeOffset(new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { 15, null, new DateTimeOffset(new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "need", false, "expense", "Local transport", null, new DateTimeOffset(new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { 16, null, new DateTimeOffset(new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "need", false, "expense", "Health and medicines", null, new DateTimeOffset(new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { 17, null, new DateTimeOffset(new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "need", false, "expense", "Insurance premiums", null, new DateTimeOffset(new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { 18, null, new DateTimeOffset(new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "need", false, "expense", "Education", null, new DateTimeOffset(new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { 19, null, new DateTimeOffset(new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "need", false, "expense", "Loan interest", null, new DateTimeOffset(new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { 20, null, new DateTimeOffset(new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "need", false, "expense", "Bank and card fees", null, new DateTimeOffset(new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { 21, null, new DateTimeOffset(new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "need", false, "expense", "Family support", null, new DateTimeOffset(new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { 22, null, new DateTimeOffset(new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "want", false, "expense", "Dining out", null, new DateTimeOffset(new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { 23, null, new DateTimeOffset(new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "want", false, "expense", "Food delivery", null, new DateTimeOffset(new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { 24, null, new DateTimeOffset(new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "want", false, "expense", "Shopping", null, new DateTimeOffset(new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { 25, null, new DateTimeOffset(new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "want", false, "expense", "Entertainment", null, new DateTimeOffset(new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { 26, null, new DateTimeOffset(new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "want", false, "expense", "Subscriptions", null, new DateTimeOffset(new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { 27, null, new DateTimeOffset(new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "want", false, "expense", "Travel", null, new DateTimeOffset(new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { 28, null, new DateTimeOffset(new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "want", false, "expense", "Personal care", null, new DateTimeOffset(new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { 29, null, new DateTimeOffset(new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "want", false, "expense", "Gifts", null, new DateTimeOffset(new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { 30, null, new DateTimeOffset(new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "want", true, "expense", "Cash, not itemised", null, new DateTimeOffset(new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) }
                });

            migrationBuilder.InsertData(
                schema: "tt",
                table: "counterparties",
                columns: new[] { "id", "archived_at", "created_at", "default_bucket", "default_category_id", "default_entry_kind", "display_name", "kind", "own_account_id", "updated_at" },
                values: new object[] { 2, null, new DateTimeOffset(new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), null, null, "card_payment", "CRED", "institution", null, new DateTimeOffset(new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) });

            migrationBuilder.InsertData(
                schema: "tt",
                table: "settings",
                columns: new[] { "key", "created_at", "updated_at", "value_json" },
                values: new object[,]
                {
                    { "analytics.split_50_30_20", new DateTimeOffset(new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), new DateTimeOffset(new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "{\"need\":50,\"want\":30,\"savings\":20}" },
                    { "llm.max_input_tokens_per_doc", new DateTimeOffset(new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), new DateTimeOffset(new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "40000" },
                    { "llm.monthly_cap_usd", new DateTimeOffset(new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), new DateTimeOffset(new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "2.00" },
                    { "llm.warn_ratio", new DateTimeOffset(new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), new DateTimeOffset(new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "0.8" },
                    { "session.idle_minutes", new DateTimeOffset(new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), new DateTimeOffset(new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "30" }
                });

            migrationBuilder.InsertData(
                schema: "tt",
                table: "counterparties",
                columns: new[] { "id", "archived_at", "created_at", "default_bucket", "default_category_id", "default_entry_kind", "display_name", "kind", "own_account_id", "updated_at" },
                values: new object[] { 1, null, new DateTimeOffset(new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), null, 30, "spend", "ATM", "other", null, new DateTimeOffset(new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) });

            migrationBuilder.InsertData(
                schema: "tt",
                table: "counterparty_rules",
                columns: new[] { "id", "account_id", "counterparty_id", "created_at", "direction", "effective_from", "is_system", "match_field", "pattern", "priority", "retired_at", "updated_at" },
                values: new object[,]
                {
                    { 2, null, 2, new DateTimeOffset(new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), null, null, true, "descriptor_contains", "CRED", 100, null, new DateTimeOffset(new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { 3, null, 2, new DateTimeOffset(new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), null, null, true, "vpa_prefix", "cred.", 100, null, new DateTimeOffset(new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { 1, null, 1, new DateTimeOffset(new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), null, null, true, "channel", "atm", 100, null, new DateTimeOffset(new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) }
                });

            migrationBuilder.CreateIndex(
                name: "IX_accounts_name",
                schema: "tt",
                table: "accounts",
                column: "name",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_audit_log_at",
                schema: "tt",
                table: "audit_log",
                column: "at");

            migrationBuilder.CreateIndex(
                name: "IX_categories_name",
                schema: "tt",
                table: "categories",
                column: "name",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_categories_parent_id",
                schema: "tt",
                table: "categories",
                column: "parent_id");

            migrationBuilder.CreateIndex(
                name: "IX_counterparties_default_category_id",
                schema: "tt",
                table: "counterparties",
                column: "default_category_id");

            migrationBuilder.CreateIndex(
                name: "IX_counterparties_own_account_id",
                schema: "tt",
                table: "counterparties",
                column: "own_account_id");

            migrationBuilder.CreateIndex(
                name: "IX_counterparty_rules_account_id",
                schema: "tt",
                table: "counterparty_rules",
                column: "account_id");

            migrationBuilder.CreateIndex(
                name: "IX_counterparty_rules_counterparty_id",
                schema: "tt",
                table: "counterparty_rules",
                column: "counterparty_id");

            migrationBuilder.CreateIndex(
                name: "IX_counterparty_rules_priority_id",
                schema: "tt",
                table: "counterparty_rules",
                columns: new[] { "priority", "id" });

            migrationBuilder.CreateIndex(
                name: "IX_entries_document_id",
                schema: "tt",
                table: "entries",
                column: "document_id");

            migrationBuilder.CreateIndex(
                name: "IX_entries_entry_date",
                schema: "tt",
                table: "entries",
                column: "entry_date");

            migrationBuilder.CreateIndex(
                name: "IX_entries_reverses_entry_id",
                schema: "tt",
                table: "entries",
                column: "reverses_entry_id");

            migrationBuilder.CreateIndex(
                name: "IX_entries_statement_line_id",
                schema: "tt",
                table: "entries",
                column: "statement_line_id",
                unique: true,
                filter: "[statement_line_id] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_jobs_status_id",
                schema: "tt",
                table: "jobs",
                columns: new[] { "status", "id" });

            migrationBuilder.CreateIndex(
                name: "IX_label_splits_account_id",
                schema: "tt",
                table: "label_splits",
                column: "account_id");

            migrationBuilder.CreateIndex(
                name: "IX_label_splits_category_id",
                schema: "tt",
                table: "label_splits",
                column: "category_id");

            migrationBuilder.CreateIndex(
                name: "IX_label_splits_label_id",
                schema: "tt",
                table: "label_splits",
                column: "label_id");

            migrationBuilder.CreateIndex(
                name: "IX_labels_account_id_line_key_source",
                schema: "tt",
                table: "labels",
                columns: new[] { "account_id", "line_key", "source" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_labels_category_id",
                schema: "tt",
                table: "labels",
                column: "category_id");

            migrationBuilder.CreateIndex(
                name: "IX_labels_counterparty_id",
                schema: "tt",
                table: "labels",
                column: "counterparty_id");

            migrationBuilder.CreateIndex(
                name: "IX_postings_account_id",
                schema: "tt",
                table: "postings",
                column: "account_id");

            migrationBuilder.CreateIndex(
                name: "IX_postings_category_id",
                schema: "tt",
                table: "postings",
                column: "category_id");

            migrationBuilder.CreateIndex(
                name: "IX_postings_entry_id",
                schema: "tt",
                table: "postings",
                column: "entry_id");

            migrationBuilder.CreateIndex(
                name: "IX_source_documents_account_id",
                schema: "tt",
                table: "source_documents",
                column: "account_id");

            migrationBuilder.CreateIndex(
                name: "IX_source_documents_sha256",
                schema: "tt",
                table: "source_documents",
                column: "sha256",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_statement_line_sources_document_id",
                schema: "tt",
                table: "statement_line_sources",
                column: "document_id");

            migrationBuilder.CreateIndex(
                name: "IX_statement_lines_account_id_line_key",
                schema: "tt",
                table: "statement_lines",
                columns: new[] { "account_id", "line_key" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_statement_lines_account_id_posting_date",
                schema: "tt",
                table: "statement_lines",
                columns: new[] { "account_id", "posting_date" });

            migrationBuilder.CreateIndex(
                name: "IX_statement_lines_first_document_id",
                schema: "tt",
                table: "statement_lines",
                column: "first_document_id");

            migrationBuilder.CreateIndex(
                name: "IX_statement_periods_account_id_document_id",
                schema: "tt",
                table: "statement_periods",
                columns: new[] { "account_id", "document_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_statement_periods_document_id",
                schema: "tt",
                table: "statement_periods",
                column: "document_id");

            migrationBuilder.CreateIndex(
                name: "IX_transfer_links_from_account_id_from_line_key_to_account_id_to_line_key",
                schema: "tt",
                table: "transfer_links",
                columns: new[] { "from_account_id", "from_line_key", "to_account_id", "to_line_key" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "audit_log",
                schema: "tt");

            migrationBuilder.DropTable(
                name: "backup_runs",
                schema: "tt");

            migrationBuilder.DropTable(
                name: "counterparty_rules",
                schema: "tt");

            migrationBuilder.DropTable(
                name: "document_passwords",
                schema: "tt");

            migrationBuilder.DropTable(
                name: "jobs",
                schema: "tt");

            migrationBuilder.DropTable(
                name: "label_splits",
                schema: "tt");

            migrationBuilder.DropTable(
                name: "postings",
                schema: "tt");

            migrationBuilder.DropTable(
                name: "settings",
                schema: "tt");

            migrationBuilder.DropTable(
                name: "statement_line_sources",
                schema: "tt");

            migrationBuilder.DropTable(
                name: "statement_periods",
                schema: "tt");

            migrationBuilder.DropTable(
                name: "transfer_links",
                schema: "tt");

            migrationBuilder.DropTable(
                name: "labels",
                schema: "tt");

            migrationBuilder.DropTable(
                name: "entries",
                schema: "tt");

            migrationBuilder.DropTable(
                name: "counterparties",
                schema: "tt");

            migrationBuilder.DropTable(
                name: "statement_lines",
                schema: "tt");

            migrationBuilder.DropTable(
                name: "categories",
                schema: "tt");

            migrationBuilder.DropTable(
                name: "source_documents",
                schema: "tt");

            migrationBuilder.DropTable(
                name: "accounts",
                schema: "tt");
        }
    }
}
