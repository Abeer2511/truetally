# TrueTally schema v1

**Status:** Stage 1 implemented in `Stage1Schema` (seed categories and Stage 1 adjustments confirmed 2026-12-07); later stages draft for review (RFC B1, D-050).
**Engine:** SQL Server Express for real data, LocalDB for development and tests (D-014).
**Applies:** decisions D-050 to D-063 in `docs/decisions.md`.

Tables are grouped by the stage that adds them. **Core tables** (stage 1) are expensive to change once real data is in them, so they are complete here. Later tables are new tables added by their own stage; their columns here are the plan, and the stage task may refine them before its migration is written.

## Conventions

- Schema name `tt`. Table names are plural snake_case; columns snake_case. EF Core maps them explicitly (no convention guessing).
- Primary keys: `id int identity` unless stated; `bigint` for high-volume tables (`statement_lines`, `postings`, `audit_log`, `llm_calls`).
- Money in INR: `decimal(18,2)`. Foreign money: `decimal(18,6)` original amount plus `char(3)` currency. FX rate: `decimal(18,6)`. Units and NAV: `decimal(20,6)`. Share quantities: `decimal(18,8)`.
- Dates of money events: `date`. Moments: `datetimeoffset(3)` in UTC, column suffix `_at`.
- Financial year: computed in Asia/Kolkata, April to March, written `FY2026-27`. Tax year names follow the 2025 Act from 2026-27.
- Enumerations are `varchar` columns with a `CHECK` constraint listing the allowed values. The C# side uses matching string constants.
- Every table has `created_at datetimeoffset(3) not null default sysutcdatetime()`. Tables that may change have `updated_at`.
- No cascading deletes except where stated.
- Sign convention (D-052): posting `amount > 0` increases an asset or an expense; `amount < 0` increases a liability, income or equity. Statement-line amounts are positive with `direction` `D` (money out of the account) or `C` (money in).

---

## Stage 1: core tables

### `accounts`
Balance-sheet accounts: places money sits or is owed.

| Column | Type | Notes |
|---|---|---|
| id | int identity PK | |
| kind | varchar(20) not null | `savings`, `credit_card`, `cash`, `epf`, `ppf`, `fd`, `rd`, `investment`, `us_broker`, `loan`, `money_lent`, `clearing` |
| name | nvarchar(100) not null unique | e.g. "SBI savings", "Axis MyZone" |
| loan_group | nvarchar(60) null | `money_lent` only; optional group name (e.g. "Friend loan", "Family loan") |
| institution | varchar(30) not null | `sbi`, `axis`, `sbi_card`, `icici`, `indmoney`, `cdsl`, `epfo`, `ppf_bank`, `self` |
| masked_identifier | varchar(8) null | last 4 digits only, e.g. `8957` |
| currency | char(3) not null default 'INR' | `USD` for `us_broker` |
| opening_date | date not null | start of tracking for this account |
| maturity_date | date null | `fd`/`rd` only; must be after `opening_date`; required by the API when creating an FD/RD account (D-115) |
| annual_rate_percent | decimal(7,4) null | `fd`/`rd` only; optional annual interest rate percent (`0..100`) |
| principal_or_instalment | decimal(18,2) null | `fd`/`rd` only; optional principal (FD) or monthly instalment (RD), `> 0` |
| maturity_amount | decimal(18,2) null | `fd`/`rd` only; optional expected maturity payout amount, `> 0` |
| opening_balance | decimal(18,2) not null | in the account's currency; sign per D-052 |
| is_spending_account | bit not null | true for `savings`, `credit_card`; gates month closing (D-081) |
| statement_due_day | tinyint null | cards only; for later reminders (D-006) |
| archived_at | datetimeoffset(3) null | |

CHECK: `maturity_date IS NULL OR kind IN ('fd','rd')`. CHECK: `maturity_date IS NULL OR maturity_date > opening_date`. CHECK: `annual_rate_percent IS NULL OR (kind IN ('fd','rd') AND annual_rate_percent >= 0 AND annual_rate_percent <= 100)`. CHECK: `principal_or_instalment IS NULL OR (kind IN ('fd','rd') AND principal_or_instalment > 0)`. CHECK: `maturity_amount IS NULL OR (kind IN ('fd','rd') AND maturity_amount > 0)`. CHECK: `loan_group IS NULL OR kind = 'money_lent'`.

Seed rows (migration): `Salary clearing`, `Card payments in transit`, `Transfers in transit`, all `kind = 'clearing'`, `institution = 'self'`, opening balance 0.

### `categories`
Income, expense and other non-balance-sheet buckets that postings can hit.

| Column | Type | Notes |
|---|---|---|
| id | int identity PK | |
| kind | varchar(10) not null | `income`, `expense`, `tax`, `equity`, `suspense` |
| name | nvarchar(60) not null unique | |
| parent_id | int null FK categories | one level of nesting at most |
| default_bucket | varchar(8) not null | `need`, `want`, `none`; `none` for income, tax, equity, suspense |
| is_system | bit not null default 0 | system rows cannot be deleted or renamed |
| archived_at | datetimeoffset(3) null | |

Seed (migration, `is_system = 1` where marked ★):
- **suspense:** Unclassified ★
- **equity:** Opening balance ★
- **income:** Salary ★, Interest, Dividends, Cashback and rewards, Other income
- **tax:** Income tax (TDS) ★, Professional tax ★
- **expense, need:** Rent, Groceries, Utilities, Mobile and internet, Fuel, Local transport, Health and medicines, Insurance premiums, Education, Loan interest, Bank and card fees, Family support
- **expense, want:** Dining out, Food delivery, Shopping, Entertainment, Subscriptions, Travel, Personal care, Gifts, Cash, not itemised ★

### `source_documents`
Layer 1 (D-053). One row per distinct file.

| Column | Type | Notes |
|---|---|---|
| id | int identity PK | |
| sha256 | binary(32) not null unique | of the original bytes |
| doc_type | varchar(30) not null | `sbi_statement`, `axis_statement`, `axis_card`, `sbi_card`, `icici_card`, `cdsl_cas`, `payslip`, `form16`, `epf_passbook`, `ppf_statement`, `indmoney_lrs`, `indmoney_wallet`, `indmoney_holdings`, `unknown` |
| selected_doc_type | varchar(30) null | optional owner-selected document type at upload (`null` = Auto-detect) |
| detected_doc_type | varchar(30) null | document type detected from file bytes (`unknown` if indeterminate) |
| account_id | int null FK accounts | set once the parser identifies the account |
| selected_account_id | int null FK accounts | optional owner-selected account/card hint at upload (`null` = Auto-detect) |
| original_filename | nvarchar(260) not null | stored only here; never logged |
| size_bytes | int not null | |
| page_count | smallint null | |
| status | varchar(12) not null | `received`, `parsing`, `parsed`, `committed`, `rejected`, `undone` |
| reject_code | varchar(60) null | e.g. `no_text_layer`, `balance_break`, `password_protected` |
| reject_detail | nvarchar(400) null | check name, location, expected and found (D-063) |
| parser_name | varchar(60) null | |
| parser_version | varchar(20) null | |
| received_at | datetimeoffset(3) not null | |
| committed_at | datetimeoffset(3) null | |

Bytes in `source_document_contents`.

### `source_document_contents`
Layer 1 bytes (D-053). Listing documents never loads this table.

| Column | Type | Notes |
|---|---|---|
| source_document_id | int PK, FK source_documents | restrict delete |
| content | varbinary(max) not null | original file bytes |

### `staged_statement_sections`
Staging sections produced by `parse_document` before commit.

| Column | Type | Notes |
|---|---|---|
| id | int identity PK | |
| document_id | int not null FK source_documents | |
| section_index | int not null | 0-based order inside document |
| account_type | varchar(40) not null | e.g. `SAVING ACCOUNT`, `DL/TL ACCOUNT` |
| is_liability | bit not null default 0 | `1` when printed balance increases on debits |
| masked_account_number | varchar(32) null | e.g. `XXXXXXX5951` |
| masked_last4 | char(4) null | |
| matched_account_id | int null FK accounts | |
| period_start | date not null | |
| period_end | date not null | |
| opening_balance | decimal(18,2) not null | |
| closing_balance | decimal(18,2) not null | |
| rounding_adjustments_json | nvarchar(4000) null | JSON array of tiny bank rounding jumps tolerated during parse |

Unique: (`document_id`, `section_index`).

### `staged_statement_lines`
Staging lines produced by `parse_document` before commit.

| Column | Type | Notes |
|---|---|---|
| id | bigint identity PK | |
| section_id | int not null FK staged_statement_sections | cascade delete |
| document_id | int not null FK source_documents | |
| line_index | int not null | 0-based within section |
| posting_date | date not null | |
| value_date | date null | |
| amount | decimal(18,2) not null | |
| direction | char(1) not null | `D` or `C` |
| reference | varchar(40) null | |
| occurrence | tinyint not null | |
| description | nvarchar(400) not null | |
| running_balance | decimal(18,2) null | |
| channel | varchar(10) not null | |
| upi_kind | varchar(3) null | |
| counterparty_name | nvarchar(100) null | |
| counterparty_vpa | varchar(100) null | |
| counterparty_bank | varchar(20) null | |
| page | smallint not null | |
| row_on_page | smallint not null | |

Unique: (`section_id`, `line_index`).

### `statement_periods`
One row per account per statement.

| Column | Type | Notes |
|---|---|---|
| id | int identity PK | |
| account_id | int not null FK accounts | |
| document_id | int not null FK source_documents | |
| period_start | date not null | |
| period_end | date not null | |
| opening_balance | decimal(18,2) not null | as printed |
| closing_balance | decimal(18,2) not null | as printed |

Unique: (`account_id`, `document_id`). Coverage for an account is the latest `period_end` among committed documents.

### `statement_lines`
Layer 2 (D-053). Immutable: an `INSTEAD OF UPDATE` trigger (`trg_statement_lines_immutable`) raises an error. Rows are deleted only by "undo import" when no document still contributes them.

| Column | Type | Notes |
|---|---|---|
| id | bigint identity PK | |
| account_id | int not null FK accounts | |
| line_key | char(64) not null | hex SHA-256 of the canonical key (below) |
| posting_date | date not null | the bank's chosen date field (one per bank, D-054) |
| value_date | date null | |
| amount | decimal(18,2) not null | positive |
| direction | char(1) not null | `D` or `C` |
| currency | char(3) not null | |
| reference | varchar(40) null | UPI RRN, IMPS ref, NACH mandate ref, card ref |
| occurrence | tinyint not null | 1, 2, … within a document for identical key parts on that day |
| description | nvarchar(400) not null | narration as printed, whitespace normalised |
| running_balance | decimal(18,2) null | check only, not in key |
| channel | varchar(10) not null | `upi`, `imps`, `neft`, `rtgs`, `ach`, `atm`, `card`, `rd`, `cheque`, `interest`, `charge`, `other` |
| upi_kind | varchar(3) null | `P2A`, `P2M`, `CR`, `DR` |
| counterparty_name | nvarchar(100) null | as printed (may be cut short by SBI) |
| counterparty_vpa | varchar(100) null | as printed (may be cut short) |
| counterparty_bank | varchar(20) null | |
| parser_name | varchar(60) not null | |
| parser_version | varchar(20) not null | |
| first_document_id | int not null FK source_documents | |

Unique: (`account_id`, `line_key`).

**Canonical key string** (D-054): `{account_id}|{posting_date:yyyy-MM-dd}|{amount:0.00}|{direction}|{reference or ''}|{occurrence}`. Reference is upper-cased and trimmed.

### `statement_line_sources`
Which documents contributed each line, and where.

| Column | Type | Notes |
|---|---|---|
| statement_line_id | bigint FK statement_lines | PK part |
| document_id | int FK source_documents | PK part |
| page | smallint not null | |
| row_on_page | smallint not null | |

Undo import of a document deletes its rows here; lines left with no source are deleted together with their derived entries. Labels and links survive because they are keyed by `line_key` (D-053).

### `entries`
Ledger events (D-051).

| Column | Type | Notes |
|---|---|---|
| id | bigint identity PK | |
| entry_date | date not null | |
| kind | varchar(20) not null | `spend`, `income`, `transfer`, `card_payment`, `investment`, `refund`, `opening_balance`, `adjustment`, `unclassified` |
| origin | varchar(8) not null | `derived` (from a statement line or document, replaceable as a whole, D-055) or `manual` |
| description | nvarchar(200) not null | shown on screen |
| statement_line_id | bigint null FK statement_lines | for entries derived from one line; unique when not null |
| document_id | int null FK source_documents | for compound entries from a document (payslip, statement rounding adjustment) |
| reverses_entry_id | bigint null FK entries | manual corrections |
| rounding_key | varchar(128) null | deterministic idempotency key for auto-posted statement rounding adjustments; unique when not null |
| posted | bit not null default 0 | see trigger |
| posted_at | datetimeoffset(3) null | |

**Triggers** (created in S1-05 and extended in `AllowUnusedAccountOpeningCleanup` and `AllowManualEntriesResetCleanup`):
1. `trg_entries_post` (AFTER INSERT, UPDATE): reject `INSERT` with `posted = 1`; for any row whose `posted` changes 0 → 1, `THROW` unless its postings number at least 2 and `SUM(amount) = 0`. Also `THROW` if `posted` changes 1 → 0.
2. `trg_postings_lock` (AFTER INSERT, UPDATE, DELETE on `postings`): `THROW` if the parent entry has `posted = 1`, unless the session context key `tt.replace_derived` equals the derived entry id being replaced (D-055), `trg_entries_delete` is atomically cleaning up an `opening_balance` entry for an unused account matching `tt.cleanup_account_opening`, or `trg_entries_delete` is atomically wiping `origin = 'manual'` entries during a full reset when `tt.reset_manual_entries = 1` and `statement_lines`, `statement_periods`, and `origin = 'derived'` entries are all empty.
3. `trg_entries_delete` (INSTEAD OF DELETE): allow only `origin = 'derived'` rows matching `tt.replace_derived`, `origin = 'manual' AND kind = 'opening_balance'` rows belonging solely to an account matching `tt.cleanup_account_opening` that has zero `statement_lines`, zero `statement_periods`, and zero non-`opening_balance` postings, OR `origin = 'manual'` rows when `tt.reset_manual_entries = 1` and `statement_lines`, `statement_periods`, and `origin = 'derived'` entries are all empty; delete postings first.

### `postings`

| Column | Type | Notes |
|---|---|---|
| id | bigint identity PK | |
| entry_id | bigint not null FK entries | |
| account_id | int null FK accounts | exactly one of `account_id`, `category_id` is set (CHECK) |
| category_id | int null FK categories | |
| amount | decimal(18,2) not null | INR, signed (D-052); the sum-to-zero amount |
| original_amount | decimal(18,6) null | for non-INR accounts |
| original_currency | char(3) null | |
| fx_rate | decimal(18,6) null | INR per unit of original currency |
| fx_source | varchar(12) null | `statement`, `indmoney`, `manual`, `derived` |
| bucket_override | varchar(8) null | `need`, `want`, `none`; overrides the category default |
| memo | nvarchar(200) null | |

CHECK: `amount <> 0`. CHECK: the three FX columns are all null or all set.

**Allowed combinations** (enforced in the domain layer and tested; D-059):

| Entry kind | Postings |
|---|---|
| spend | one or more account postings (money out) + one or more expense/tax category postings |
| income | account posting(s) + income category posting(s) |
| refund | account posting (money in) + expense category posting (negative) |
| transfer, card_payment, investment | account postings only (including clearing accounts), no categories |
| opening_balance | one account posting + Opening balance (equity) |
| unclassified | one account posting + Unclassified (suspense) |
| adjustment | any; manual only; always audited |

### `counterparties`

| Column | Type | Notes |
|---|---|---|
| id | int identity PK | |
| display_name | nvarchar(100) not null | |
| kind | varchar(12) not null | `person`, `merchant`, `own_account`, `employer`, `government`, `institution`, `other` |
| own_account_id | int null FK accounts | for `own_account`: which of his accounts this is |
| default_category_id | int null FK categories | |
| default_bucket | varchar(8) null | |
| default_entry_kind | varchar(14) null | e.g. `card_payment` for CRED |
| archived_at | datetimeoffset(3) null | |

### `counterparty_rules`
Patterns that map lines to counterparties (RFC Major B, D-060).

| Column | Type | Notes |
|---|---|---|
| id | int identity PK | |
| counterparty_id | int not null FK counterparties | |
| match_field | varchar(24) not null | `vpa_prefix`, `vpa_exact`, `name_prefix`, `name_contains`, `descriptor_contains`, `reference_exact`, `channel` |
| pattern | nvarchar(100) not null | compared case-insensitively, whitespace normalised |
| account_id | int null FK accounts | limit to one account |
| direction | char(1) null | limit to `D` or `C` |
| amount | decimal(18,2) null | limit to an exact transaction amount (`> 0`) |
| split_mode | varchar(10) null | `fixed` (requires `amount` lock!) or `percent` |
| priority | int not null | lower wins; ties go to the newer rule |
| effective_from | date null | null = applies to all past data; a date = only lines on or after it (D-060) |
| retired_at | datetimeoffset(3) null | |
| is_system | bit not null default 0 | seed rules |

CHECK `CK_counterparty_rules_fixed_split_requires_amount`: `[split_mode] IS NULL OR [split_mode] <> 'fixed' OR [amount] IS NOT NULL`.

### `counterparty_rule_splits`
Optional automatic split lines attached to a `counterparty_rules` row (for recurring shared bills, e.g. ₹100 subscription + 4 × ₹100 friend loan accounts).

| Column | Type | Notes |
|---|---|---|
| id | int identity PK | |
| rule_id | int not null FK counterparty_rules | cascade delete with rule |
| category_id | int null FK categories | exactly one of `account_id`, `category_id` set (CHECK) |
| account_id | int null FK accounts | |
| amount | decimal(18,2) null | fixed ₹ split (`> 0`); only when `split_mode = 'fixed'` and rule has `amount` lock |
| percent | decimal(7,2) null | percentage split (`0 < pct <= 100`); sums to `100.00` when `split_mode = 'percent'` |
| bucket | varchar(8) null | `need`, `want`, `none` |

Seed rules (migration): `channel = atm` → counterparty "ATM" with default category "Cash, not itemised" and kind `spend` (D-058); `name_prefix 'CRED'` (direction `D`) with `vpa_prefix 'cred.'` → counterparty "CRED" with kind `card_payment`. The stage 3 tasks add more after his first real imports.

### `labels`
Layer 3 (D-053): his own decisions about a line, keyed by line key so they survive re-import. Manual labels beat rules.

| Column | Type | Notes |
|---|---|---|
| id | int identity PK | |
| account_id | int not null | with `line_key`, identifies the line; no FK, so the label outlives an undone import |
| line_key | char(64) not null | |
| entry_kind | varchar(20) null | |
| counterparty_id | int null FK counterparties | |
| category_id | int null FK categories | ignored when `label_splits` exist |
| bucket | varchar(8) null | |
| note | nvarchar(400) null | |
| decide_later | bit not null default 0 | hides from the review queue without classifying (RFC Major B) |
| source | varchar(6) not null | `manual` (v1); `llm` reserved |
| updated_at | datetimeoffset(3) not null | |

Unique: (`account_id`, `line_key`, `source`).

### `label_splits`
Split bills and shared payments.

| Column | Type | Notes |
|---|---|---|
| id | int identity PK | |
| label_id | int not null FK labels (cascade delete) | |
| category_id | int null FK categories | |
| account_id | int null FK accounts | e.g. the `money_lent` account for a friend's share |
| amount | decimal(18,2) not null | positive; splits sum to the line amount (checked in code) |
| bucket | varchar(8) null | |

### `transfer_links`
Pairing two lines, for checking only (RFC Major A). Keyed by line keys so links survive rebuilds.

| Column | Type | Notes |
|---|---|---|
| id | int identity PK | |
| kind | varchar(14) not null | `own_account`, `card_payment`, `investment`, `lrs`, `loan_given`, `loan_repaid` |
| from_account_id | int not null | |
| from_line_key | char(64) not null | |
| to_account_id | int null | |
| to_line_key | char(64) null | null while unmatched |
| state | varchar(10) not null | `unmatched`, `suggested`, `confirmed`, `rejected` |
| matched_on | varchar(10) null | `upi_ref`, `window`, `manual` |
| matched_amount | decimal(18,2) null | optional partial-settlement amount (positive when set) |
| decided_at | datetimeoffset(3) null | |

Unique: (`from_account_id`, `from_line_key`, `to_account_id`, `to_line_key`). A rejected pair is never suggested again.

### `audit_log`

| Column | Type | Notes |
|---|---|---|
| id | bigint identity PK | |
| at | datetimeoffset(3) not null | |
| actor | varchar(8) not null | `owner`, `system`, `deriver` |
| action | varchar(40) not null | e.g. `label.set`, `rule.create`, `entry.replace`, `month.close` |
| subject_table | varchar(40) not null | |
| subject_id | varchar(80) not null | id or `account_id:line_key` |
| before_json | nvarchar(max) null | |
| after_json | nvarchar(max) null | |

This table holds real values. It lives only in the real database and is never logged or exported in the diagnostic bundle.

### `jobs`
The database row is the job (D-016).

| Column | Type | Notes |
|---|---|---|
| id | int identity PK | |
| kind | varchar(20) not null | `parse_document`, `llm_extract`, `cas_parse`, `backup`, `rederive` |
| subject_id | int null | e.g. document id; never text |
| status | varchar(8) not null | `pending`, `running`, `done`, `failed` |
| attempts | tinyint not null default 0 | |
| error_code | varchar(60) null | |
| error_detail | nvarchar(400) null | check name and location only, never input text (D-063) |
| heartbeat_at | datetimeoffset(3) null | |
| started_at | datetimeoffset(3) null | |
| finished_at | datetimeoffset(3) null | |

On startup, rows left `running` are set back to `pending`, except `llm_extract`, which becomes `failed` with `error_code = 'interrupted'` (no automatic LLM retry).

### `backup_runs`

| Column | Type | Notes |
|---|---|---|
| id | int identity PK | |
| reason | varchar(12) not null | `scheduled`, `pre_import`, `pre_migrate`, `manual` |
| started_at / finished_at | datetimeoffset(3) | |
| status | varchar(8) not null | `running`, `done`, `failed` |
| file_name | varchar(120) null | name only, no path |
| size_bytes | bigint null | |
| sha256 | binary(32) null | of the encrypted file |
| copied_to_mirror | bit not null default 0 | automatic copy to secondary mirror (`externalBackupPath`) succeeded |
| copied_to_external | bit not null default 0 | owner confirmed copied to external/off-machine drive |
| external_confirmed_at | datetimeoffset(3) null | when the owner confirmed external copy |
| restore_verified_at | datetimeoffset(3) null | set by the monthly restore test |

### `settings`

| Column | Type | Notes |
|---|---|---|
| key | varchar(60) PK | |
| value_json | nvarchar(2000) not null | |
| updated_at | datetimeoffset(3) not null | |

Seed: `analytics.split_50_30_20` = `{"need":50,"want":30,"savings":20}`; `llm.monthly_cap_usd` = `2.00`; `llm.warn_ratio` = `0.8`; `llm.max_input_tokens_per_doc` = `40000`; `session.idle_minutes` = `30`.

---

## Stage 3: ledger complete

### `month_closes`

| Column | Type | Notes |
|---|---|---|
| year_month | char(7) PK | `2026-11` |
| state | varchar(20) not null | `open`, `closed`, `changed_after_close` |
| closed_at | datetimeoffset(3) null | |
| reopened_at | datetimeoffset(3) null | |
| import_session_id | int null FK import_sessions | |

### `coverage_exemptions`
"No statement this cycle" for a dormant card (D-081).

| Column | Type | Notes |
|---|---|---|
| account_id | int FK accounts | PK part |
| year_month | char(7) | PK part |
| reason | nvarchar(100) null | |

### `import_sessions`
The monthly session timer (D-080).

| Column | Type | Notes |
|---|---|---|
| id | int identity PK | |
| started_at | datetimeoffset(3) not null | first file dropped, or Start pressed |
| ended_at | datetimeoffset(3) null | month closed, or End pressed |
| target_month | char(7) null | |
| documents_count | int not null default 0 | |

---

## Stage 4: other documents and net worth

### `llm_calls`

| Column | Type | Notes |
|---|---|---|
| id | bigint identity PK | |
| purpose | varchar(30) not null | `extract_card`, `extract_payslip`, `extract_form16`, `extract_epf`, `extract_ppf`, `onboard_bank`, `diff_bank`, `advise`, `chat_kb` |
| document_id | int null | |
| model_requested / model_returned | varchar(40) | |
| prompt_version / schema_version | varchar(20) | |
| input_tokens / output_tokens | int | |
| cost_usd | decimal(10,6) not null | |
| latency_ms | int | |
| outcome | varchar(16) not null | `ok`, `invalid_json`, `refused_size`, `http_error` |
| attempt | tinyint not null | 1 or 2 |
| at | datetimeoffset(3) not null | |

No prompt or response text is stored.

*(Unbuilt `identity_terms`, `pseudonyms`, and mandatory redaction counters were removed per the 2026-12-10 `D-038` / `D-084` updates.)*

### `extraction_reviews`
The manual review queue for LLM extraction (D-073).

| Column | Type | Notes |
|---|---|---|
| id | int identity PK | |
| document_id | int FK source_documents | |
| llm_call_id | bigint null FK llm_calls | |
| extracted_json | nvarchar(max) | extracted payload; real data |
| failed_check | varchar(60) null | e.g. `card_closing_balance` |
| failed_detail | nvarchar(400) null | check, place and both values (RFC Nits) |
| state | varchar(10) | `open`, `fixed`, `discarded` |

### `instruments`

| Column | Type | Notes |
|---|---|---|
| id | int identity PK | |
| kind | varchar(10) | `stock_in`, `mf`, `etf`, `stock_us`, `bond`, `other` |
| symbol | varchar(20) null | ticker or scheme code |
| isin | char(12) null | unique when set |
| name | nvarchar(150) | |
| sector | nvarchar(60) null | optional offline sector tag (e.g. `Banking & Finance`, `IT`, `Consumer`); `null` displays as `Untagged` |
| market_cap | varchar(20) null | optional market-cap tier (`large_cap`, `mid_cap`, `small_cap`, `multi_cap`, `international`, `debt`, `other`) |
| currency | char(3) | |

### `instrument_cost_allocations`
Records manual cost-basis allocations, purchases, and sales per instrument (primarily Indian equities whose CDSL CAS omits `cost_inr`), optionally linked to a broker cash wallet account (`portfolio.stock_wallet_account_id` in `settings`). Cumulative `SUM(amount_inr)` gives an instrument's allocated cost basis and carries forward across future CAS snapshot imports (`D-083`).

| Column | Type | Notes |
|---|---|---|
| id | int identity PK | |
| instrument_id | int not null FK instruments | |
| source_account_id | int null FK accounts | linked broker cash wallet when allocating/returning wallet cash |
| allocation_date | date not null | |
| amount_inr | decimal(18,2) not null | signed INR cost delta (`CHECK <> 0`); positive adds cost, negative removes cost |
| kind | varchar(16) not null | `initial`, `buy`, `sell`, `adjustment` |
| note | nvarchar(200) null | optional user note |

### `valuation_snapshots`
(RFC Major C, D-083)

| Column | Type | Notes |
|---|---|---|
| id | int identity PK | |
| account_id | int FK accounts | |
| instrument_id | int null FK instruments | null for whole-account values (EPF, PPF, FD) |
| as_of | date | the source's own date (CAS date, INDmoney `As Of Date`) |
| units | decimal(18,8) null | |
| price | decimal(20,6) null | |
| value | decimal(18,6) | in `currency` |
| currency | char(3) | |
| value_inr | decimal(18,2) | |
| fx_rate | decimal(18,6) null | |
| fx_source | varchar(12) null | `indmoney`, `manual`, `derived` |
| cost_inr | decimal(18,2) null | money paid in, for unrealised gain |
| origin | varchar(10) | `statement`, `estimate`, `manual` |
| document_id | int null FK source_documents | |

Unique: filtered unique on (`account_id`, `instrument_id`, `as_of`, `origin`) when `instrument_id` is not null, and (`account_id`, `as_of`, `origin`) when `instrument_id` is null.

### `fixed_deposits`, `insurance_policies`, `loans`
Hand-entered (RFC stage 4). Each FD/RD and loan references an `accounts` row where it holds money.

- `fixed_deposits`: `id` (int PK), `account_id` (int FK accounts), `kind` (`fd`/`rd`), `principal_or_instalment` (`decimal(18,2)`), `annual_rate_percent` (`decimal(7,4)`), `compounding` (`monthly`/`quarterly`/`half_yearly`/`yearly`/`at_maturity`), `start_date`, `maturity_date`, `maturity_amount` (`decimal(18,2) null`).
  Unused since D-115 (deposits are accounts with `maturity_date`); kept until a later approved task removes it.
- `insurance_policies`: `id` (int PK), `name` (`nvarchar(120)`), `insurer` (`nvarchar(100)`), `kind` (`term`/`health`/`vehicle`/`other`), `sum_assured` (`decimal(18,2)`), `premium` (`decimal(18,2)`), `frequency` (`monthly`/`quarterly`/`half_yearly`/`yearly`/`single`), `renewal_date` (`date null`).
- `loans`: `id` (int PK), `account_id` (`loan` or `money_lent`), `counterparty_id` (`int null FK counterparties`), `principal` (`decimal(18,2)`), `annual_rate_percent` (`decimal(7,4)`), `start_date`, `emi` (`decimal(18,2) null`), `tenure_months` (`int null`), `purpose` (`nvarchar(200) null`). A purchase converted to EMI is recorded once as spending; instalments are transfers to the loan account (RFC Major A, EMIs).

### `sips`
Links recurring mutual fund / ETF SIPs to an `instruments` row and matches bank statement debit lines dynamically by text pattern (plus optional exact amount & source account) without mutating posted ledger entries (`S4-15a`).

| Column | Type | Notes |
|---|---|---|
| id | int identity PK | |
| instrument_id | int not null FK instruments | mutual fund / ETF instrument |
| account_id | int null FK accounts | optional holding investment/demat account |
| source_account_id | int null FK accounts | optional bank account debited by the SIP |
| label_pattern | nvarchar(120) not null | case-insensitive match against description, counterparty name, or VPA |
| amount | decimal(18,2) not null | CHECK `> 0` |
| match_exact_amount | bit not null default 1 | prevents collisions when multiple SIPs share one gateway narration (e.g. ICCL/BSE) |
| debit_day | tinyint null | CHECK `1..31` |
| frequency | varchar(12) not null | `weekly`, `monthly`, `quarterly` |
| active | bit not null default 1 | |
| start_date | date null | |
| end_date | date null | CHECK `>= start_date` when both set |

---

## Stage 7: monitors

### `monitor_evaluations`

| Column | Type | Notes |
|---|---|---|
| id | bigint identity PK | |
| monitor | varchar(30) | `split_50_30_20`, `savings_rate`, `category_spike`, `new_recurring`, `card_utilisation`, `emergency_fund` |
| monitor_version | varchar(10) | |
| year_month | char(7) | closed months only (D-082) |
| result | varchar(8) | `ok`, `warn`, `breach`, `skipped` |
| numbers_json | nvarchar(4000) | every number shown, for code checks later |
| evaluated_at | datetimeoffset(3) | |

### `subscriptions`
Detected recurring charges he has confirmed (RFC Nits): counterparty_id, amount, cadence, first_seen, last_seen, state (`suggested`, `confirmed`, `ignored`, `ended`).

---

## Stage 8: adviser

### `rules`
Loaded from `rules/*.md` at startup (D-101). Immutable: id + version + content hash.

| Column | Type | Notes |
|---|---|---|
| rule_id | varchar(60) | PK part |
| version | int | PK part |
| type | varchar(10) | `statute`, `circular`, `heuristic` |
| fy_from / fy_to | char(9) / char(9) null | `FY2026-27` |
| status | varchar(10) | `draft`, `approved`, `withdrawn` |
| source_url | nvarchar(400) null | |
| review_by | date | |
| content_sha256 | binary(32) | |
| body_md | nvarchar(max) | |

### `profile_settings`
Structured, versioned profile (RFC Major G): setting_id, version, value_json, valid_from, valid_to. Plus one `profile_narrative` row of free text, also versioned.

### `recommendations`
(D-103) id, fingerprint (char(64)), headline, number_shown, action, state (`new`, `seen`, `snoozed`, `done`, `disputed`), snoozed_until, dispute_reason (`wrong_number`, `wrong_rule`, `unsuitable`, `already_done`), inputs_json (copy of monitor outputs), model, prompt_version, rules_json (id + version list), profile_version, acted (bit null), outcome_note, created_at.

### `recommendation_checks`
What the code checks removed: recommendation_id, check (`number_mismatch`, `citation_missing`, `citation_not_in_effect`), detail.

---

## Views (derived, layer 4)

- `v_account_balances`: sum of postings per account (native currency from `original_amount` for non-INR accounts).
- `v_coverage`: per account, the latest committed `period_end`.
- `v_line_effective_label`: per line, the winning classification: manual label → highest-priority matching rule in effect for the line's date → Unclassified.
- `v_monthly_spending`: expense postings by month, category and effective bucket, plus Unclassified outflows, plus a `is_partial` flag from coverage and `month_closes`.

## Questions for the author

1. **Seed categories:** confirmed as written on 2026-12-07 (S1-04).
2. **Bank date field:** the SBI and Axis samples print one date per row (`Date`, `Tran Date`). The parsers use that as `posting_date`.