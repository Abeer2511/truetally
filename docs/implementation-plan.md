# TrueTally implementation plan

How to use this file:
- **The agent does one task at a time**, the first unchecked task whose dependencies are all checked and whose owner is `agent`. Then it stops and reports.
- **He** does tasks owned by `him`. They use the runbooks and real data, which the agent never touches.
- A task is checked (`[x]`) only when its "Done when" is true **and** the global definition of done below holds.
- Stages 4 and later are outlines. Before a stage starts, the agent expands its outline into tasks in this file, in the same format, and he approves the expansion before any code is written.
- Decisions live in `docs/decisions.md`. If a task seems to need a different decision, the agent stops and asks; it does not change the decision.
- Status notes go in `progress.md`, never in this file. This file changes only when tasks are checked, expanded or re-planned.

## Global definition of done (every agent task)

1. `dotnet build` has no warnings (warnings are errors) and `dotnet test` passes.
2. If `web/` changed: `npm --prefix web run typecheck`, `npm --prefix web test` and `npm --prefix web run build` pass.
3. If an endpoint changed, `docs/api/openapi.yaml` was changed **first**, the types were regenerated (`npm --prefix web run gen:api`), and the contract test passes.
4. If the schema changed: there is a new migration (existing ones are never edited), the migration test passes, and `docs/schema.md` is updated in the same task.
5. The log scan test passes (D-063).
6. No new package unless the task names it. Any new package is pinned in `Directory.Packages.props` or `package.json`.
7. `progress.md` is updated: task done, what changed, anything he must do.

## Prerequisite: done in the design session, not in Antigravity

- [x] **DS-01 Design system.** Owner: him, in the Copilot design session. Steps:
  1. Write `PRODUCT.md`.
  2. Run unslop and impeccable on the three references in `docs/design/reference/`.
  3. Write `docs/design-system.md`: tokens, type, spacing, the chart library, shell layout and component rules.

  Done when `docs/design-system.md` exists and he has approved it. It blocks S1-18 and S2-11 only; all backend work can go ahead.

---

## Stage 1: Foundations

Goal: an empty but real app. It runs as the service, is locked by the passphrase, backs itself up, reports its health, and nothing in his login can reach its data.

- [x] **S1-01 Scaffold the repository.** Owner: agent. Depends: none.
  - Create `TrueTally.sln` and the projects in architecture §2 (src, tools, tests). Set the project references in the dependency direction given there.
  - `Directory.Build.props`: `net10.0`, `Nullable=enable`, `TreatWarningsAsErrors=true`, `ImplicitUsings=enable`.
  - `Directory.Packages.props` (central package management) with pinned versions for: EF Core SqlServer and Design, Serilog (AspNetCore and File sinks, compact JSON formatter), PdfPig, ClosedXML, Microsoft.Extensions.Hosting.WindowsServices, xUnit, a JSON schema/OpenAPI reader for the contract test, and FluentAssertions or Shouldly (pick one and record it in decisions.md as Proposed).
  - `.editorconfig`.
  - `.gitignore`: `bin/`, `obj/`, `artifacts/`, `node_modules/`; also `*.pdf`, `*.xlsx` and `*.bak*` everywhere except `tests/**/Fixtures/**/*.words.json`, which stays allowed.
  - `web/`:
    - Vite + React + TypeScript (strict), Tailwind, shadcn/ui initialised, TanStack Query, React Router, openapi-fetch, openapi-typescript, Vitest; all pinned.
    - Scripts: `dev`, `build`, `test`, `typecheck`, `gen:api` (writes `src/api/schema.d.ts` from `../docs/api/openapi.yaml`).
    - The Vite dev server proxies `/api` to `http://localhost:5080`.

  Done when `dotnet build`, `dotnet test` (zero tests is fine), `npm --prefix web run build` and `npm --prefix web run gen:api` all succeed.

- [x] **S1-02 LocalDB-only test base.** Owner: agent. Depends: S1-01.
  - A shared test fixture in `TrueTally.Data.Tests` creates `tt_test_<guid>` on `(localdb)\MSSQLLocalDB`, applies migrations and drops the database afterwards.
  - A guard parses every connection string the tests use and throws unless the data source starts with `(localdb)\`.

  Done when a test proves the guard throws for `.\TRUETALLY`, `localhost` and `127.0.0.1`, and an empty migration round-trip works.

- [x] **S1-03 Core ledger primitives.** Owner: agent. Depends: S1-01.
  - In `TrueTally.Core`:
    - a `Money` value type (`decimal`, two places, parse and format as the API's decimal string);
    - the sign conventions from schema.md and D-052;
    - an `EntryBuilder` that refuses unbalanced postings;
    - the allowed entry kind and posting combinations;
    - the line key canonical form and SHA-256, `account|date|amount|dir|ref|occurrence`, exactly as `docs/schema.md` defines it.

  Done when Core tests cover each rule, including occurrence on repeated identical rows.

- [x] **S1-04 Stage 1 schema migration.** Owner: agent. Depends: S1-02.
  - EF Core model and the first migration for the stage-1 tables in `docs/schema.md`, with every constraint, index and unique key the doc lists, and the seeds: system categories, clearing accounts and the seed categories.
  - No stage-3 or stage-4 tables yet.

  Done when the migration applies to LocalDB and Data tests check each unique key and check constraint by trying to violate it.

- [x] **S1-05 Ledger triggers.** Owner: agent. Depends: S1-04.
  - The three triggers in `docs/schema.md`, in a migration as raw SQL:
    - sum-to-zero when an entry is posted;
    - posted postings cannot change;
    - derived replacement allowed only with `SESSION_CONTEXT(N'tt.replace_derived')`.
  - Also the rule that statement lines cannot be updated.

  Done when the Data tests listed in architecture §9 pass, including the negative case for each trigger.

- [x] **S1-06 Logging and the log scan test.** Owner: agent. Depends: S1-01.
  - Serilog, compact JSON, file sink only (D-022). An event-code catalogue lives in one static class.
  - EF Core sensitive data logging stays off.
  - A capturing sink for tests, plus a `LogScan` helper that fails on PAN, phone, account/card number, email and VPA patterns, and on any string from a supplied list (fixture descriptions).

  Done when a test that deliberately logs a fake VPA fails the scan, and the normal test run passes it.

- [x] **S1-07 API host basics.** Owner: agent. Depends: S1-01, S1-06.
  - In `TrueTally.Api`: bind to `127.0.0.1`, with ports from configuration (dev 5080, Production 7410).
  - Host-header filter (D-032), `Cache-Control: no-store` on all `/api`, RFC 9457 problem+json with `code`.
  - Static files from `wwwroot` with an SPA fallback. `UseWindowsService()`.
  - Task mode: `--task <name>` runs a task and exits without starting Kestrel.
  - `GET /api/health/live`.

  Done when API tests show: a wrong Host gets 400, every API response has `no-store`, unknown paths under `/api` get problem+json 404, and `--task unknown` exits non-zero.

- [x] **S1-08 Unlock passphrase.** Owner: agent. Depends: S1-07.
  - `--task set-passphrase`: reads the passphrase twice from the console without echo and writes the PBKDF2-SHA256 hash (600,000 iterations, random salt) to `keys/unlock.json`.
  - `/api/session`, `/api/session/unlock` and `/api/session/lock` as in openapi.yaml. Cookie `tt_session`: HttpOnly, SameSite=Strict, no Expires, sliding idle timeout from settings.
  - Five wrong attempts lock unlocking for 5 minutes (429 `too_many_attempts`).
  - All other `/api` paths answer 401 `locked` without the cookie.
  - Development passphrase `dev` comes from `appsettings.Development.json` (architecture §3).

  Done when API tests cover unlock, lock, idle expiry (with a fake clock), lockout, and 401 on a protected path.

- [x] **S1-09 Contract test.** Owner: agent. Depends: S1-07.
  - A test in `TrueTally.Api.Tests` loads `docs/api/openapi.yaml`, lists every path and method, and checks each implemented one: its status codes and the JSON shape of a sample response, including required properties and `nullable` types.
  - Unimplemented operations are listed by `operationId` in `ContractPending.cs`. The list must only shrink.

  Done when the test passes with all but the S1-07/S1-08 operations pending, and fails if a response gains an undeclared property or loses a required one.

- [x] **S1-10 Settings, accounts and categories endpoints.** Owner: agent. Depends: S1-05, S1-08, S1-09.
  - The `settings`, `accounts` and `categories` operations from openapi.yaml.
  - Creating an account posts its `opening_balance` entry.
  - Changing the opening balance posts a correcting entry.
  - A default-bucket change takes `appliesFrom` (D-060). Re-derivation is a no-op until S2-09.

  Done when the operations are removed from `ContractPending.cs` and API tests check the ledger effect of an opening balance.

- [x] **S1-11 Job runner.** Owner: agent. Depends: S1-05.
  - `JobRunner` as in architecture §5: polling, heartbeat, stale reset on start, handler registry by kind, failure with `error_code`.
  - Endpoints `listJobs`, `getJob` and `retryJob`.

  Done when tests cover success, failure, retry and stale reset, all with a fake clock.

- [x] **S1-12 Keys and the document store (document store removed by S1-20).** Owner: agent. Depends: S1-01.
  - `TrueTally.Security`: an `IKeyProtector` with a DPAPI (CurrentUser) implementation and a test double.
  - The data key is created on first run and stored protected in `keys/`.
  - Document store: AES-256-GCM per file, named by the plaintext SHA-256.
  - `--task create-recovery-key` and `--task recover` (D-035, architecture §6).

  Done when tests show a round trip, that a tampered file fails, that recovery with the right passphrase restores the key, and that a wrong passphrase fails cleanly.

- [x] **S1-13 Backups.** Owner: agent. Depends: S1-11, S1-12.
  - Backup job: `BACKUP DATABASE … WITH CHECKSUM, COPY_ONLY`, then encrypt, then delete the plain `.bak`. Record `backup_runs`; keep 14.
  - Copy to the external path only when the marker file is present.
  - Schedule at 21:00, and on demand through `startBackup`/`listBackups`.
  - Tasks `--task restore-test` and `--task decrypt-backup`.
  - Tests run against LocalDB.

  Done when a test backs up a LocalDB database, restore-tests it, reports matching counts and posting sums, and cleans up the scratch database.

- [x] **S1-14 Health, diagnostics and the schema guard.** Owner: agent. Depends: S1-11, S1-13.
  - `getHealth`, with each component's message and fix text as in openapi.yaml.
  - `getDiagnosticBundle` (D-064). The last 200 log lines are already safe by S1-06.
  - The schema guard from architecture §6: a 503 `schema_behind` when migrations differ.

  Done when contract operations are removed from pending, and a test runs the bundle through the log scan.

- [x] **S1-15 Scripts.** Owner: agent. Depends: S1-07.
  - `scripts/deploy.ps1`, `scripts/migrate.ps1` and `scripts/restore-test.ps1`, exactly as runbooks §9–§11 describe.
  - Each script refuses to run when its preconditions fail, and none contains a password.
  - The agent writes the scripts but **never runs** deploy or restore-test. It may run `migrate.ps1` only to check that the script is generated, with the LocalDB startup configuration.

  Done when PSScriptAnalyzer reports no errors, and `migrate.ps1` produces an idempotent script from LocalDB settings.

- [x] **S1-20 Simplify document storage and add the egress guard.** Owner: agent. Depends: S1-12, S1-13, S1-14. Decisions: D-034, D-035, D-037, D-042, D-043, D-053 (changed 2026-12-07).
  - Contract first. In `openapi.yaml`:
    - remove `/api/document-passwords` (three operations);
    - add `password_protected` to `UploadResult.outcome`;
    - in the error-code list, replace `wrong_password` with `password_protected`;
    - rename health component `document_store` to `data_key`.
    Then regenerate the types and remove the three operations from `ContractPending.cs`.
  - New migration `SimplifyDocumentStorage`:
    - create `tt.source_document_contents`;
    - drop `tt.document_passwords`;
    - drop `tt.source_documents.stored_path`.
    **The owner approved this DROP TABLE and column removal on 2026-12-07; no real database exists.** `Down()` restores both. Update `docs/schema.md`.
  - Delete `EncryptedDocumentStore` and the documents folder path. Backups stop copying a documents folder. Health checks the data key instead of the document store, and the check is read-only: it never creates a key.
  - Egress guard test and CSP header (D-043).

  Done when:
  - the migration round-trips on LocalDB;
  - document bytes written to `source_document_contents` read back with a matching SHA-256;
  - the recovery test decrypts a file encrypted on "machine 1" after recovery on "machine 2";
  - Health reports `data_key` down when the key file is missing, and does not create a new one;
  - the egress guard passes on all TrueTally assemblies and detects `HttpClient` in the test assembly;
  - SPA responses carry the CSP header.

- [x] **S1-16 First install on the real machine.** Owner: him. Depends: S1-08, S1-12, S1-13, S1-14, S1-15, S1-20.
  - Runbooks §1–§8, in order.

  Done when all checks in those sections pass and the results are recorded in `progress.md` (edition, encryption, versions).

- [x] **S1-17 Development seed.** Owner: agent. Depends: S1-10.
  - `--task seed-dev` creates fake accounts (an SBI-like and an Axis-like savings account, a card and cash) in **LocalDB only**. The LocalDB guard from S1-02 applies to tasks too.

  Done when the dev UI has something to show and the task refuses a non-LocalDB connection.

- [x] **S1-18 Tokens, app shell, unlock and Health screens.** Owner: agent. Depends: DS-01, S1-08, S1-14.
  - `web/src/styles/tokens.css` from `docs/design-system.md`, with Tailwind configured to use only those tokens.
  - The shell from architecture §8: navigation, top bar with month picker, last import and last backup.
  - Unlock screen. A plain Health page with Back up now, the diagnostic bundle download, and a checkbox to confirm copying the latest backup to an external drive (`PATCH /api/backups/{backupId}`).
  - No other screens are polished (D-092).

  Done when Vitest covers the unlock flow and money formatting (Indian grouping from decimal strings), and he confirms the shell looks like the design system on his machine.

- [x] **S1-19 Stage 1 acceptance.** Owner: him. Depends: S1-16, S1-18.
  - Deploy. Unlock in the browser. Back up now mirrors to `D:\TrueTally-backup`, external-copy confirmation checkbox marks Health green, and the restore test passes.
  - From a normal window, `curl` to `/api/accounts` returns 401.

  Done when all of those hold, and the date is recorded in `progress.md`.

---

## Stage 2: Thin working path (SBI PDF → one spending chart)

Goal: he imports real SBI statements and sees a need/want spending chart, within a week of stage 2 starting (D-094).

- [x] **S2-01 PdfProbe tool.** Owner: agent. Depends: S1-01.
  - `tools/TrueTally.PdfProbe` as in runbooks §13.1. It never asks for a password.
  - Prints whether the file is still encrypted (and how), whether PdfPig opened it without a password, pages, words per page, column x-clusters and header words. It prints **no row content**.

  Done when, run on a synthetic PDF made in the test, the output contains no word from the rows.

- [x] **S2-02 Probe a real SBI statement.** Owner: him. Depends: S2-01.
  - Runbooks §12, then §13.1 on the **browser-saved** copy. Paste the output to the agent and record 'Browser-saved SBI PDF keeps a text layer with columns: yes/no' in `progress.md`. If **no**: stop. A decision is needed (for example `qpdf --decrypt` on his machine instead of the browser). The agent proposes options and he decides; the decision is recorded in decisions.md.

- [x] **S2-03 Word layout model and Scrubber.** Owner: agent. Depends: S2-01.
  - `WordDocument` (pages → words with text, x, y, width, height, font size) in `TrueTally.Importers`, plus `PdfWordReader` (PdfPig → WordDocument; a file that needs a password gives `password_protected`) and a JSON reader and writer for it.
  - `tools/TrueTally.Scrubber`, per runbooks §13.2 and D-077:
    - fakes values of the same shape;
    - maps UPI refs consistently;
    - recomputes running balances;
    - keeps the layout.

  Done when tests show that a synthetic statement scrubbed and parsed back keeps the row count, has balances that still reconcile, and has no original value left.

- [x] **S2-04 SBI fixtures.** Owner: him. Depends: S2-02, S2-03.
  - Make 2–3 fixtures with the Scrubber from different months: at least one with a duplicate ACH row on the same day and one with multi-line narrations.
  - Review them with runbooks §13.2 and commit them under `tests/TrueTally.Importers.Tests/Fixtures/sbi/`.

- [x] **S2-05 SBI parser.** Owner: agent. Depends: S2-04.
  - Columns Date (DD-MM-YY), Transaction Reference, Ref.No./Chq.No., Credit, Debit, Balance.
  - Opening and closing balances are printed outside the table.
  - Joins multi-line narrations.
  - Checks: running balance on every row, and opening + credits − debits = closing. A failure rejects the document with `check`, `location`, `expected` and `found`.
  - Occurrence index for identical rows. Parser name and version.

  Done when every fixture parses with exact counts and balances, and a fixture with one altered balance is rejected at the right page and row.

- [x] **S2-06 Narration splitter for SBI.** Owner: agent. Depends: S2-05.
  - Channel, UPI kind, 12-digit UPI ref, counterparty name (truncated as printed), VPA, NACH mandate reference, ATM, interest and charges, using the patterns in architecture §4.2.

  Done when a table-driven test covers each pattern seen in the fixtures. Unmatched narrations fall back to `other` and do not crash.

- [x] **S2-07 Documents: upload, preview, commit, undo.** Owner: agent. Depends: S1-11, S1-20, S2-05, S2-06.
  - `uploadDocuments`: hash the file, skip duplicates, refuse a password-protected PDF or `.xlsx` with outcome `password_protected` without storing it (D-042), store the original bytes in `source_document_contents` in the same transaction as the `source_documents` row, detect the doc type, and queue `parse_document`.
  - The parse job writes parsed lines to staging.
  - `getImportPreview`: new, existing and possible duplicates; checks; account match by masked number.
  - `commitImport`: backup first (D-076, architecture §6), then insert statement lines with line keys and statement periods, then derive.
  - `undoImport`.
  - Importing the same file, or an overlapping statement, in any order gives the same ledger (D-076).

  Done when tests cover: the same file twice; two overlapping statements in both orders; undo then re-import; a password-protected PDF and `.xlsx` are refused and nothing is stored (build both inputs in code: a minimal PDF whose trailer has an `/Encrypt` dictionary that an empty password does not open, and bytes that start with the CFB signature `D0 CF 11 E0 A1 B1 1A E1`; never commit a real or browser-saved file); and a rejected check.

- [x] **S2-08 Deriver and labels.** Owner: agent. Depends: S2-07.
  - The deriver from architecture §4.4. Each line becomes one derived entry. Unlabelled lines post to "Unclassified". Derived entries are replaced as a whole (D-055), using the session context from S1-05.
  - Endpoints: `listLines`, `setLabel`, `clearLabel`, `bulkLabel`, with splits (they must sum to the line amount).
  - `listEntries` and `getEntry`.

  Done when tests show that relabelling re-derives only the affected entries, postings always sum to zero, and labels survive undo and re-import (keyed by line key).

- [x] **S2-09 Spending analytics.** Owner: agent. Depends: S2-08.
  - `getMonthlySpending` and `getSpendingTrend`, with `isPartial`, `asOf`, the unlabelled amount and share, and the cash share (D-058, D-059, D-082).

  Done when tests check the numbers on a hand-built LocalDB ledger, including a partial month.

- [x] **S2-10 Development fixtures for the UI.** Owner: agent. Depends: S2-07.
  - `--task seed-dev` also imports the committed SBI fixtures into LocalDB, so every screen can be built against realistic shapes.

- [x] **S2-11 Import, lines and spending screens.** Owner: agent. Depends: DS-01, S1-18, S2-08, S2-09.
  - Import page: drop zone, job status, preview with duplicate decisions, commit, undo, and rejection details with page/row and both values.
  - Lines page: filter, label, bulk label, split.
  - Spending page: need/want/savings/unclassified for one month, plus a trend, using the chart library from `docs/design-system.md`. "Unlabelled ₹X (Y%)" and the as-of date are always visible.

  Done when Vitest covers the preview and labelling flows, and he confirms the screens work on his machine.

- [x] **S2-12 Use it.** Owner: him. Depends: S2-11.
  - Deploy. Import the last 2–3 months of SBI statements and label them.
  - Record in `progress.md`: time taken, problems, and the unlabelled share.

---

## Stage 3: Ledger complete

Goal: everything the monthly session needs, so stage 5's checkpoint can start once stage 4 is done.

> **Carry-over note from `dev` branch (interpersonal loans & splits):** Before starting **S3-01**, **S3-06**, and **S3-10**, read `git show dev:Readme.md`, `git show dev:apps/web/src/pages/LoansPage.tsx`, and `git show dev:apps/web/src/components/loans/LoanLinkModal.tsx`. Incorporate per-counterparty loan/advance balances ("who owes what"), **`matched_amount`** on `transfer_links` (so one split bill/loan settles partially across multiple months/accounts), and an **Open Loans / Counterparty Balances** view without distorting income or spending.

- [x] **S3-01 Stage 3 schema migration.** Owner: agent. Depends: S2-08.
  - `month_closes`, `coverage_exemptions` and `import_sessions` from `docs/schema.md`.

- [x] **S3-02 Axis fixtures.** Owner: him. Depends: S2-03.
  - As in S2-04, for Axis savings. Include a month where the opening balance is printed as a row.

- [x] **S3-03 Axis parser.** Owner: agent. Depends: S3-02, S2-06.
  - Columns Tran Date (DD-MM-YYYY), Chq No, Particulars, Debit, Credit, Balance, Init. Br.
  - The opening balance row becomes the opening balance, not a line.
  - Extend the narration splitter for Axis formats.

  Done when the S2-05 criteria hold on the Axis fixtures.

- [x] **S3-04 Counterparties and rules.** Owner: agent. Depends: S2-08.
  - All counterparty and counterparty-rule operations, including `previewCounterpartyRule`.
  - Rule priority and matching as in architecture §4.4. Manual labels always win.
  - `appliesFrom` re-derives only lines from that date (D-060).

  Done when tests cover precedence (manual > rule > none), preview counts, and re-derivation scope.

- [x] **S3-05 Unknown payees review.** Owner: agent. Depends: S3-04.
  - `listUnknownPayees`: group by VPA prefix, then name prefix, then mandate reference; largest total first.
  - Groups handle SBI's truncated names and the same mandate printed with different name lengths.

  Done when a fixture-based test shows the expected groups.

- [x] **S3-06 Transfer matcher.** Owner: agent. Depends: S3-03.
  - Architecture §4.5: UPI ref match first, then the amount and date window. Suggestions stay pending until confirmed.
  - Clearing accounts carry the unmatched side (D-056).
  - Endpoints: `listTransfers`, `createTransferLink`, `confirmTransfer`, `rejectTransfer`. A rejected pair is never suggested again.

  Done when tests cover the SBI→Axis transfer on the same UPI ref, a window match, reject-then-reimport, and a card payment in transit.

- [x] **S3-07 Coverage and closing months.** Owner: agent. Depends: S3-01, S3-06.
  - `getCoverage`, `listMonths`, `getCloseChecklist`, `closeMonth` and `addCoverageExemption` (D-081).
  - Importing into a closed month marks it `changed_after_close` and lists it in `ImportResult.reopenedMonths`.

  Done when tests show closing is refused with `month_not_covered` until every spending account is covered or exempt.

- [x] **S3-08 Import session timer.** Owner: agent. Depends: S3-01.
  - Import session operations. The first upload starts a session if none is open; closing a month ends it.

- [x] **S3-09 Manual entries.** Owner: agent. Depends: S2-08.
  - `createManualEntry`, audited, with `reversesEntryId` for corrections.

- [x] **S3-10 Review, transfers, months and ledger screens.** Owner: agent. Depends: S2-11, S3-05, S3-06, S3-07, S3-08, S3-09.
  - Review page (unknown payees with "create rule" and preview, decide-later list), Transfers page (pending, confirm, reject, pair by hand), Months page (checklist, close, exempt, session time trend), and Ledger page (entries, manual entry).
  - After this task, `ContractPending.cs` must be empty.

- [x] **S3-13 Close a real month.** Owner: him. Depends: S3-10.
  - Run the full monthly session for one month with SBI and Axis. Record the duration, the unlabelled share and any balance mismatch in `progress.md`.

---

## Stage 4: Other documents and net worth

Goal: bring credit cards, payslips/tax, retirement (EPF/PPF), mutual funds/stocks (CDSL CAS + INDmoney), FDs/insurance/loans, and Net Worth into the ledger.

- [x] **S4-01 Stage 4 OpenAPI contract additions.** Owner: agent. Depends: S3-10.
  - Add Stage 4 schemas and endpoints to `docs/api/openapi.yaml` (keeping wire money as decimal strings per D-093):
    - `Problem.code` additions (`refused_size`, `llm_quota_exceeded`, `cas_parse_failed`, `extraction_review_required`);
    - Extraction review queue (`/api/extraction-reviews`, `/api/extraction-reviews/{reviewId}`, `/api/extraction-reviews/{reviewId}/discard`) for failed LLM or INDmoney holdings checks (D-073);
    - LLM usage summary (`GET /api/llm/usage`) showing monthly call counts, tokens, cost, and optional soft warning state (no prompt/response text; no hard cap block per D-084);
    - `usdInrRate` optional field on `CommitImportInput` for INDmoney holdings FX conversion (D-075);
    - Valuation snapshots & Net Worth (`GET /api/net-worth`, `GET /api/valuations`, `POST /api/valuations`) per D-083;
    - Manual forms CRUD (`/api/fixed-deposits`, `/api/insurance-policies`, `/api/loans`) + settings keys for soft LLM warning and Python `casparser` executable path.
  - Regenerate `web/src/api/schema.d.ts` via `npm --prefix web run gen:api`.
  - **Approved `ContractPending.cs` staging:** temporarily list unimplemented Stage 4 operation IDs in `tests/TrueTally.Api.Tests/Contract/ContractPending.cs` until their Stage 4 tasks implement them; `ContractPending.cs` must only shrink from `S4-03` onward and be empty again after `S4-18`.

  Done when `docs/api/openapi.yaml` validates cleanly, `web/src/api/schema.d.ts` matches it, and `OpenApiContractTests` passes.

- [x] **S4-02 Stage 4 schema migration.** Owner: agent. Depends: S4-01.
  - New EF Core migration `Stage4Schema` matching `docs/schema.md` (`D-061`, `D-062`):
    - `llm_calls` (no prompt/response text, D-038/D-063);
    - `extraction_reviews`;
    - `instruments` (`isin` unique when not null);
    - `valuation_snapshots` (supporting nullable `instrument_id` uniqueness via filtered SQL indexes so `NULL` whole-account snapshots on the same date/origin still enforce uniqueness cleanly);
    - `fixed_deposits`, `insurance_policies`, `loans`.
  - Update `docs/schema.md` if any index/constraint detail is refined and extend `LocalDbMigrationRoundTripTests`.

  Done when `LocalDbMigrationRoundTripTests` passes `0 -> latest` and constraint tests verify checks, precision columns, and unique indexes on LocalDB.

- [x] **S4-03 OpenAI key store & LLM gateway.** Owner: agent. Depends: S4-02.
  - Pin `Microsoft.Extensions.AI` (`11.1.0`), `Microsoft.Extensions.AI.OpenAI` (`11.1.0`), and `OpenAI` (`2.15.0`) in `Directory.Packages.props` and `src/TrueTally.Llm/TrueTally.Llm.csproj`.
  - Add DPAPI-protected OpenAI API key storage (`OpenAiKeyStore` in `TrueTally.Security` + `--task set-openai-key` CLI command in `TrueTally.Api` per D-034).
  - Build `LlmGateway` in `TrueTally.Llm` (`architecture §4.6`, D-019, D-038, D-039, D-084, D-085):
    - PdfPig whole-document visual-row text extraction (text only, never images);
    - Pre-check page count & estimated input tokens against `llm.max_input_tokens_per_doc` (`40000` default -> reject `refused_size` before any API call);
    - Force `store: false` (`StoredOutputEnabled = false`) via `ChatOptions.RawRepresentationFactory` and keep OpenTelemetry sensitive data off (D-039);
    - Record every call in `llm_calls` (`cost_usd`, latency, outcome, model/prompt/schema versions per D-078), enforce at most 1 retry on invalid JSON (D-073), and never retry HTTP 429 `insufficient_quota` automatically;
    - Implement `GET /api/llm/usage` and soft monthly warning settings (no hard monthly block per D-084); expose OpenAI key status safely in Health.

  Done when HTTP-capture tests in `TrueTally.Llm.Tests` prove `store: false` in the wire JSON body, token-limit refusal, single invalid-JSON retry, zero retry on `insufficient_quota`, cost tracking in LocalDB, `OpenApiContractTests`, `EgressGuardTests`, and `LogScan` pass.

- [x] **S4-04 Extraction review queue & manual fix flow.** Owner: agent. Depends: S4-03.
  - Add `llm_extract` job handling (`JobRunner` leaves failed/interrupted LLM jobs unretried per D-016) and deterministic re-check pipeline: valid extractions proceed to staging/preview; failed checks create an `open` `extraction_reviews` row and post nothing to the ledger (D-073).
  - Implement `/api/extraction-reviews` endpoints (`listExtractionReviews`, `getExtractionReview`, `updateExtractionReview`, `discardExtractionReview`) and a functional Extraction Review UI (`Import` / `Review` screen) to inspect failed check details, edit extracted rows, re-run code checks, and promote fixed rows to preview/commit.

  Done when tests cover failure -> `open` review, invalid edit rejection, passing edit -> `fixed` -> commit, discard flow, and Vitest UI review coverage.

- [x] **S4-05 Manual asset/liability forms & manual valuations.** Owner: agent. Depends: S4-02.
  - Implement CRUD endpoints for `/api/fixed-deposits`, `/api/insurance-policies`, `/api/loans`, and `/api/valuations` (manual valuation estimates per D-083), plus simple functional tabs/forms in `Accounts` (D-092).

  Done when LocalDB tests verify validation, persistence, API contract compliance, and Vitest covers creating/editing FD, insurance, loan, and manual valuation entries.

- [x] **S4-05a Deposit accounts: maturity date, archive toggle, maturity interest split.** Owner: agent. Depends: S4-05. Follow `docs/modifications-deposit-accounts.md` Turn 2 and D-115.
  - Contract first: `Account.maturityDate`/`matured`/`readyToArchive`, `AccountInput.maturityDate`, `AccountPatch.maturityDate`, archive rule and 409 on `updateAccount`, `account_balance_not_zero` problem code, and transfer split description. Regenerate `web/src/api/schema.d.ts`.
  - Additive migration `AccountMaturityDate`: `tt.accounts.maturity_date date null`, check constraints (FD/RD only; after `opening_date`). Update `docs/schema.md`.
  - API: validate maturity date on create/patch; compute `matured` and `readyToArchive` with `TimeProvider` in Asia/Kolkata; block archiving unless balance is 0.00; audit and log archive/unarchive (IDs only).
  - Core/labels: a credit Transfer may split into account rows plus income-category rows; previously saved labels that point at an archived account keep working.
  - UI: maturity date field for FD/RD; "Ready to archive" and "Matured, balance left" badges; Archived toggle with confirmation; "Show archived"; remove the FD/RD section from `PortfolioSections`; Lines split editor offers income categories on credit transfers.

  Done when Core, LocalDB API (fake clock) and Vitest tests in Turn 2 §8 pass, together with the global definition of done.

- [x] **S4-06 Axis credit card fixtures (both cards).** Owner: him. Depends: S2-03.
  - Run `TrueTally.Scrubber` (after `PdfProbe` if needed) on browser-saved statements for both Axis credit cards, review per runbooks §13.2, and commit under `tests/TrueTally.Importers.Tests/Fixtures/cards/axis/`.

- [x] **S4-07 Axis credit card extractor & code checks.** Owner: agent. Depends: S4-04, S4-06.
  - Define prompt + JSON schema for Axis cards (`LlmGateway.ExtractCardStatement`) and deterministic code checks (`D-073`): previous balance + purchases/charges - payments/credits = closing balance and statement total reconciliation; failed checks enter `extraction_reviews`.
  - Stage card lines with `credit_card` negative-liability sign conventions (`D-052`) so `TransferMatchingService` pairs bank/CRED repayments (`D-056`).

  Done when replayed LLM fixture tests cover both Axis cards, commit reconciles statement balances, and tampered balances enter `extraction_reviews`.

- [x] **S4-08 SBI Card fixtures.** Owner: him. Depends: S2-03.
  - Scrub a browser-saved SBI Card PDF with `TrueTally.Scrubber`, review per runbooks §13.2, and commit under `tests/TrueTally.Importers.Tests/Fixtures/cards/sbi/`.

- [x] **S4-09 SBI Card extractor & code checks.** Owner: agent. Depends: S4-04, S4-08.
  - Implement SBI Card prompt, JSON schema, and deterministic balance/total checks via `LlmGateway.ExtractCardStatement`, routing failed checks to `extraction_reviews`.

  Done when replayed LLM fixture tests pass for valid and balance-mismatched SBI Card statements.

- [x] **S4-10 ICICI Card fixtures.** Owner: him. Depends: S2-03.
  - Scrub a browser-saved ICICI Card PDF with `TrueTally.Scrubber`, review per runbooks §13.2, and commit under `tests/TrueTally.Importers.Tests/Fixtures/cards/icici/`.

- [x] **S4-11 ICICI Card extractor & code checks.** Owner: agent. Depends: S4-04, S4-10.
  - Implement ICICI Card prompt, JSON schema, and deterministic balance/total checks via `LlmGateway.ExtractCardStatement`, routing failed checks to `extraction_reviews`.

  Done when replayed LLM fixture tests pass for valid and balance-mismatched ICICI Card statements.

- [ ] **S4-12 Salary, tax & retirement fixtures (Payslip, Form 16, EPF, PPF).** Owner: him. Depends: S2-03.
  - Scrub browser-saved samples (one Payslip, one Form 16 / Form No. 130 per D-073, one EPF passbook, one PPF statement) and commit under `tests/TrueTally.Importers.Tests/Fixtures/`.

- [ ] **S4-13 Payslip, Form 16, EPF & PPF extractors & postings.** Owner: agent. Depends: S4-04, S4-12.
  - Payslip (`D-056`, `D-057`): `LlmGateway.ExtractPayslip` + net-pay arithmetic check (`gross - EPF - TDS - PT - other = net`); commit posts one balanced derived compound entry (`DocumentId`) clearing `Salary clearing`.
  - Form 16 (`D-073`): `LlmGateway.ExtractForm16` + cross-check gross/TDS totals against payslips/metadata; route mismatches to `extraction_reviews`.
  - EPF passbook & PPF statement (`D-083`): extract contributions, interest, and closing balance into `valuation_snapshots` (`origin = statement`).

  Done when replayed tests verify payslip compound entry postings sum to zero, `Salary clearing` nets to zero with bank salary credit, EPF/PPF create statement valuations, and failures enter `extraction_reviews`.

- [x] **S4-14 Verify `casparser` on a browser-saved CDSL CAS.** Owner: him. Depends: D-042.
  - Check that local Python + `casparser` (D-018) reads a password-free browser-saved CDSL CAS, note the Python path to configure, and record the check result in `progress.md` (`Open checks`). Commit a synthetic/sanitized sample CAS payload if needed for fixtures.

- [x] **S4-15 CDSL CAS `casparser` bridge & importer.** Owner: agent. Depends: S4-02, S4-14.
  - Add `tools/casparser-bridge/parse_cas.py` (`architecture §4.7`): reads `{ "path": ... }` on stdin, calls `casparser.read_cas_pdf` with empty password (D-042), writes JSON to stdout.
  - Implement `CasparserRunner` (writes bytes to `data\tmp\` and deletes in `finally`, configured full Python path, 60s timeout, no automatic `casparser-isin --update`). **Egress-guard allowlist (D-043):** this task adds ONLY `CasparserRunner` for `System.Diagnostics.Process` in `EgressGuardTests` (still disallowing network types outside `TrueTally.Llm`).
  - Wire `cas_parse` job + importer creating `instruments` (deduped by ISIN), `valuation_snapshots` (`origin = statement`), and CAS transaction lines where present.

  Done when tests verify temp-file cleanup, timeout error handling, instrument/snapshot creation, `EgressGuardTests`, and `LogScan`.

- [x] **S4-15a Mutual fund SIPs & clickable Investments view.** Owner: agent. Depends: S4-15.
  - Add `tt.sips` table linking recurring SIPs to `mf`/`etf` instruments with case-insensitive `label_pattern`, `amount`, and `match_exact_amount` (preventing gateway collisions across ICCL/BSE mandates).
  - Add `/api/investments`, `/api/investments/{instrumentId}`, and `/api/sips` CRUD endpoints matching bank statement debit lines dynamically without mutating posted ledger entries.
  - Build `/investments` page showing Mutual Funds (with snapshot history, SIP management, and matched bank debit lines + source preview popup) and Stocks/ETF/Bond/US/NPS holding snapshots.

- [ ] **S4-16 INDmoney `.xlsx` fixtures (LRS, wallet, holdings).** Owner: him.
  - Provide sanitized `.xlsx` fixtures (real header/sheet layouts with fake data/amounts) for INDmoney LRS report, wallet statement, and holdings export under `tests/TrueTally.Importers.Tests/Fixtures/indmoney/`.

- [x] **S4-17 INDmoney `.xlsx` importers & USD-INR rate prompt.** Owner: agent. Depends: S4-02, S4-16.
  - Deterministic ClosedXML parsers (`architecture §4.8`, D-075): LRS (skip summary block, `Transaction Date`, summary check, `lrs` transfer + GST fee), Wallet (`Date`, `Money Movement` sign, clean line breaks, commissions as fees), Holdings (`As Of Date`, column prefix matching, `Qty * Price = Market Value` and P&L checks to 4 decimals, `$0.10`/ticker reconciliation with rebuilt wallet holdings -> review queue on larger gaps).
  - Update Import Preview UI to ask for `usdInrRate` on INDmoney holdings commits (D-075) and record USD + INR `valuation_snapshots`.

  Done when fixture tests cover LRS, wallet, holdings reconciliation (`<= $0.10` pass, `> $0.10` review), USD-INR commit, and UI rate entry.

- [x] **S4-18 Valuation snapshots & Net Worth endpoint + page.** Owner: agent. Depends: S4-05, S4-13, S4-15, S4-17.
  - Implement `GET /api/net-worth` (`D-083`): latest valuation snapshot per account/instrument (statements beat estimates; market value minus `cost_inr` shown as unrealised gain, never income), combined with bank/card/loan/FD balances, showing source and age for every figure.
  - Build functional Net Worth view in `web/` (using tokens from `tokens.css`, functional layout per D-092).
  - Remove all remaining items from `ContractPending.cs` (`ContractPending.PendingOperationIds` must be empty).

  Done when LocalDB tests verify snapshot precedence, unrealised gain math, empty `ContractPending.cs`, `OpenApiContractTests`, and Vitest Net Worth tests.

- [ ] **S4-19 Stage 4 acceptance ("Use it").** Owner: him. Depends: S4-18.
  - Configure OpenAI key (`--task set-openai-key`) and Python `casparser` path, deploy, import one of each document type (cards, payslip, Form 16, EPF, PPF, CDSL CAS, INDmoney), enter FD/insurance/loan details, and verify Net Worth against source statements in `progress.md`.

## Stage 5: Checkpoint (him)

[x] Completed by owner (recorded 2026-12-23). Remaining earlier items (`S4-12`, `S4-13`, `S4-16`, `S4-19`, and Stage 5B) will be revisited after Stage 6.

## Stage 5B: Bank-agnostic PDF onboarding & layout-diff diagnosis (outline)

Scheduled to follow Stage 6 (originally right after the Stage 5 checkpoint, reordered by owner 2026-12-23; `D-070`, `D-090`, detailed in `concepts_brief.md`).

- Keep SBI (`S2-05`) and Axis (`S3-03`) as custom hand-written C# parsers.
- Add a bounded deterministic layout-recipe interpreter + in-app wizard for additional text-layer bank PDFs (allowing custom bank names and sharing generic C# UPI/NEFT/IMPS narration splitters).
- Try local math/geometry first, then fall back to `LlmGateway` (private OpenAI org API) both when onboarding a new layout and when an existing bank layout breaks slightly—proposing a recipe fix in the UI or giving a safe structural diff summary for the coding agent.
- Start new bank recipes as `provisional` (transactions usable immediately to label and close Month 1) and promote to `confirmed` once a second continuous statement reconciles cleanly.

## Stage 6: Design system on real data

Apply `docs/design-system.md` (`D-110`–`D-114`) across every screen using real data, guided by `/unslop` (audit → 5-line direction → 9-pass polish) and the owner's 10 UX principles (one-shot confirm pulse, same-element expand/disclosure without moving neighboring amounts, subtle blur-crossfade icon transitions, gentle edge rubberbanding on scroll/drawer surfaces only, mask-reveal entrances, staged focus dimming, Fitts' law — bigger targets & less motion on frequent actions, Hick's law — reduced choice overload, Doherty threshold — instant optimistic feedback, and `/unslop` craft). All motion obeys `prefers-reduced-motion`, one easing curve `cubic-bezier(0.22, 1, 0.36, 1)`, and zero looping animations.

> **Carry-over note from `dev` branch (dashboard widgets & chart polish):** Adapted into `S6-03` from `git show dev:Readme.md`, `apps/web/src/components/dashboard/`, and `pages/TransactionsPage.tsx` (`HeroNetPosition`, `CashFlowChart`, `OpenLoansCard`, `RecentTransactions`, sorting/filtering UX) on the light-only palette and tokens of `docs/design-system.md` (`D-110`, `D-111`, `D-113`, `D-114`). No dark theme, no serif swap, no JS `number` money math or count-up animations on exact money (`D-093`).

- [x] **S6-01 Design system sign-off, Motion package, and shared UI primitives.** Owner: agent. Depends: owner direction & `motion` pin approval.
  - Mark `docs/design-system.md` approved (with the Stage 6 motion/UX nuances recorded cleanly) and confirm `web/src/styles/tokens.css` / `index.css` carry every needed token (add mask-reveal and quiet-focus utilities without raw hex/px in components).
  - Add pinned `motion` (`15.0.3`, or owner-specified version) in `web/package.json` (`D-013`, `D-113`).
  - Build shared primitives in `web/src/ui/`: `WidgetCard`, `Dialog`/`Drawer` (with staged-focus backdrop), `ConfirmPulse` (one-shot confirmation feedback), `IconCrossfade` (subtle blur+opacity morph), `EmptyState` / `ErrorState` / `PartialState`, and `DisclosurePanel` (same-element smooth reveal without shifting neighboring amounts), plus keyboard focus & reduced-motion defaults.

  Done when `docs/design-system.md` is updated, `motion` is pinned cleanly, shared primitives have Vitest coverage, and `typecheck`/`test`/`build` pass.

- [x] **S6-02 App shell, top bar, and Unlock screen.** Owner: agent. Depends: S6-01.
  - Reorganise `AppShell.tsx` sidebar into quiet Hick's-law groups (e.g. Everyday, Portfolio, System) with aligned icons and 36px rows.
  - Add **month picker**, **last import status**, and **last backup status** to the top bar (`architecture.md` §8, `design-system.md`), keeping **Ask KB** and **Lock** quiet and reachable.
  - Apply `/unslop` 9-pass polish, mask reveal, and instant feedback to `UnlockScreen.tsx` and the narrow-viewport navigation drawer (including gentle edge rubberbanding where appropriate).

  Done when Vitest covers the top bar statuses, grouped navigation, drawer Escape/focus return, and unlock screen states.

- [x] **S6-03 Executive Dashboard (`/`) and Spending breakdown (`/spending`).** Owner: agent. Depends: S6-02.
  - Build a dedicated `DashboardPage` at `/` (keeping `/spending` as the full breakdown page):
    - one headline cashflow summary (`Income − Spend`, excluding transfers and loans) with period, as-of date, and `Unlabelled ₹X (Y%)` always visible;
    - one primary interactive `@visx` chart (~2/3 width) with mask-reveal entrance, keyboard-navigable tooltip/focus inspection, muted grid/axes, and a compact table alternative (zero JS `number` money math per `D-093`);
    - a narrower side rail (~1/3 width) with an Action/Review queue (unlabelled outflows, pending transfers, open extraction reviews, coverage nudge), an **Open loans** summary card, and **Recent ledger entries**.
  - Polish `/spending` with the same chart/table craft and `/unslop` passes (remove `rounded-full` pills where controls/badges belong, drop redundant card walls).

  Done when Dashboard and Spending Vitest tests verify exact `BigInt` formatting, partial/empty/error states, keyboard chart inspection, and link targets.

- [x] **S6-04 Static TrueTally mascot (`D-104`).** Owner: agent. Depends: S6-01.
  - Generate an original, calm, light-palette static mascot image (`image-generator`) matched to `--background` / `--card` with zero text baked in and zero glossy/AI-slop tropes.
  - Save in `web/public/` (or `web/src/assets/`) and place subtly in calm moments only (e.g. all-caught-up Review empty state, Unlock/KB empty state), never as the sole severity indicator (`D-104`).

  Done when the owner approves the mascot artwork and its placement passes CSP (`img-src 'self' data:`) and Vitest checks.

- [x] **S6-05 Import, Review, Lines, and Transfers polish.** Owner: agent. Depends: S6-01, S6-02.
  - Run `/unslop` across `ImportPage.tsx`, `ExtractionReviewPanel.tsx`, `ImportPreviewDialog.tsx`, `ReviewPage.tsx`, `LinesPage.tsx`, `LineFilterBar.tsx`, `SplitCalculatorBar.tsx`, and `TransfersPanel.tsx`.
  - Fix audit hits (`uppercase`/`tracking-wide` labels, `channel.toUpperCase()`, dense bars), apply Fitts' law (generous hit areas, zero draggy animation on repeated line-labelling clicks), Hick's law (clear primary action, quiet secondary/destructive actions), same-element inline row/preview expansion, one-shot pulse on save/confirm, and instant optimistic feedback (Doherty threshold).

  Done when all Import/Review/Lines/Transfers Vitest tests pass and no audit hits remain in those files.

- [x] **S6-06 Ledger, Accounts, and Loan parties polish.** Owner: agent. Depends: S6-01, S6-02.
  - Run `/unslop` across `LedgerPage.tsx`, `AccountsPage.tsx`, `PortfolioSections.tsx`, and `LoanPartiesPage.tsx`.
  - Standardise table headers, right-aligned tabular amounts, row states (default/hover/selected/focus), inline expandable posting/passbook panels, quiet overflow menus (`⋮`), and consistent empty/loading/error states.

  Done when all Ledger/Accounts/LoanParties Vitest tests pass and no audit hits remain in those files.

- [x] **S6-07 Investments, Net worth, and Months polish.** Owner: agent. Depends: S6-01, S6-02.
  - Run `/unslop` across `InvestmentsPage.tsx`, `NetWorthPage.tsx`, and `MonthsPage.tsx`.
  - Fix `kind.toUpperCase()` badge, refine MF detail drawer/panel transitions (same-element expand + blur-crossfade icons), hierarchy of summary vs. tables, staleness/coverage badges, and narrow-width table simplification.

  Done when all Investments/NetWorth/Months Vitest tests pass and no audit hits remain in those files.

- [x] **S6-08 Health, Settings, Knowledge base, and Ask KB drawer polish.** Owner: agent. Depends: S6-01, S6-02.
  - Run `/unslop` across `HealthPage.tsx`, `SettingsPage.tsx`, `KnowledgeBasePage.tsx`, `PdfUnlockHelper.tsx`, and `KbChatDrawer.tsx`.
  - Fix `italic` emphasis in KB/Ask KB rendering and `uppercase tracking-wide` heading in `KnowledgeBasePage.tsx`; polish copy/button confirmation pulses (e.g. copy `qpdf` command with blur-crossfade Copy → Check icon), staged-focus drawer backdrop, and responsive layout.

  Done when all Health/Settings/KB/AskKB Vitest tests pass and no audit hits remain in those files.

- [ ] **S6-09 Stage 6 real-data visual walkthrough & sign-off.** Owner: him. Depends: S6-03, S6-04, S6-05, S6-06, S6-07, S6-08.
  - Redeploy via `.\scripts\deploy.ps1` and inspect every screen on real data across desktop and narrow window widths, checking contrast, keyboard focus, reduced motion, partial/empty/error states, and overall polish (`D-094`). Record sign-off or follow-up tweak tickets in `progress.md`.

## Stage 7: Monitors (outline)

Five or six monitors, run on closed months only (D-082). The list is chosen at the start of the stage, from what the checkpoint months showed.

## Stage 8: Adviser (outline)

Code checks on every number and citation; the recommendation lifecycle; and measuring whether he acts on the advice. The detailed design happens at the start of the stage.

## Stage 9: Deferred (outline)

OCR, Ollama, reminders (`.ics`, then push) and phone access with login. Each is built only when a real need has appeared and is written down in `progress.md`.

> **Carry-over note (FAQ knowledge base & in-app helper chatbot):** Build a knowledge base (KB) covering usage and labelling FAQs (e.g., deposit maturity splits, transfers vs. pairing, outward remittances, manual reversals) to power an in-app chatbot that helps sort out labelling and ledger questions. Revisit when ready.