# TrueTally architecture

How the pieces fit. Decisions are in `docs/decisions.md` (cited as D-xxx); tables in `docs/schema.md`; endpoints in `docs/api/openapi.yaml`; operating steps in `docs/runbooks.md`.

## 1. Runtime picture

```mermaid
flowchart LR
  subgraph Owner["His Windows login (Antigravity runs here)"]
    Browser["Browser\nholds unlock cookie"]
    Agent["Antigravity agent\nterminal + browser"]
    Repo["Repo checkout"]
    LocalDB[("LocalDB\ndev + tests only")]
  end
  subgraph Svc["truetally-svc account"]
    App["TrueTally.Api\nWindows service\n127.0.0.1:7410"]
    SQL[("SQL Server Express\ninstance TRUETALLY")]
    Store["C:\\TrueTally\\data\nlogs, keys, backups"]
    Py["Python + casparser\n(stage 4)"]
  end
  Ext["External backup drive"]
  OpenAI["OpenAI API\n(stage 4, pseudonymised text)"]

  Browser -- "HTTP + cookie" --> App
  Agent -. "blocked: no passphrase" .-> App
  Agent --> Repo
  Agent --> LocalDB
  App --> SQL
  App --> Store
  App --> Py
  App --> Ext
  App --> OpenAI
```

- **Two worlds.** Development happens under his login against LocalDB. Real use happens inside the service account. Nothing in his login can open the real database, the data folder or the backups (D-030).
- **The running app is locked** until he types the unlock passphrase (D-031). The agent can see the port but cannot read data through it.
- **Ports:** the real service listens on `http://127.0.0.1:7410`. In development, the API runs on `http://localhost:5080` and Vite on `http://localhost:5173` with a proxy for `/api`.

## 2. Repository layout

```
truetally/
  AGENTS.md                 standing rules for the coding agent
  progress.md               status only
  TrueTally.sln
  Directory.Build.props     nullable, warnings as errors, analyzers
  Directory.Packages.props  pinned NuGet versions (D-020)
  global.json               pins the .NET SDK
  docs/
    decisions.md  architecture.md  schema.md  runbooks.md
    implementation-plan.md  design-system.md (pending)
    api/openapi.yaml
    designs/truetally.md     RFC (history)
    design/reference/        visual references
  rules/                    rule book, stage 8 (D-101)
  src/
    TrueTally.Api/          host: endpoints, auth, static files, Windows service
    TrueTally.Core/         domain: ledger, classification, deriver, checks (no I/O)
    TrueTally.Data/         EF Core DbContext, migrations, SQL triggers
    TrueTally.Importers/    PDF word reading, bank parsers, narration splitter, xlsx readers
    TrueTally.Llm/          gateway, pseudonymiser, scanner, cap (stage 4)
    TrueTally.Jobs/         BackgroundService, job handlers
    TrueTally.Security/     DPAPI, data key, backup encryption, recovery key, unlock passphrase
  tools/
    TrueTally.Scrubber/     real PDF → scrubbed word-layout fixture (he runs it)
    TrueTally.PdfProbe/     prints a file's shape, no values (he runs it)
    casparser-bridge/       parse_cas.py (stage 4)
  tests/
    TrueTally.Core.Tests/        pure unit tests
    TrueTally.Data.Tests/        LocalDB: triggers, migrations, constraints
    TrueTally.Importers.Tests/   parsers against fixtures
    TrueTally.Api.Tests/         endpoints, contract test, auth, log scan
    fixtures/                    scrubbed fixtures only; never real files
  web/
    package.json  vite.config.ts  tailwind config
    src/
      api/          generated types (schema.d.ts) + typed client
      app/          shell: layout, navigation, routes
      features/     imports, review, ledger, analytics, accounts, health, months
      ui/           shadcn/ui components and shared primitives
      styles/       tokens.css (from design-system.md)
  scripts/
    deploy.ps1        he runs: publish and restart the service
    migrate.ps1       generates the idempotent script for review
    restore-test.ps1  monthly restore test
```

**Dependency direction:** `Api` → `Jobs`, `Importers`, `Llm`, `Data`, `Security` → `Core`. `Core` references nothing but the BCL. Parsers return plain records; only `Data` touches the database.

## 3. Request flow and security

1. Kestrel binds to `127.0.0.1` only. A middleware rejects any request whose `Host` is not `localhost` or `127.0.0.1` (D-032).
2. `/api/session/unlock` takes the passphrase, compares it with a PBKDF2-SHA256 hash (600,000 iterations, random salt) stored in `C:\TrueTally\data\keys\unlock.json`, and sets cookie `tt_session`: HttpOnly, SameSite=Strict, Path=/, no `Expires` (dies with the browser), sliding idle timeout from the `session.idle_minutes` setting. Five wrong attempts lock unlocking for 5 minutes.
3. Every other `/api/*` endpoint requires the cookie; without it the answer is `401` with problem code `locked`. The static UI loads without it and shows the unlock screen.
4. Every API response carries `Cache-Control: no-store`.
5. Responses outside `/api` (the SPA) carry `Content-Security-Policy: default-src 'self'; connect-src 'self'; img-src 'self' data:; font-src 'self'; style-src 'self' 'unsafe-inline'; frame-ancestors 'none'; base-uri 'none'; form-action 'self'` and `X-Content-Type-Options: nosniff` (D-043).
6. In Development, the passphrase is `dev` from `appsettings.Development.json`, so the same code path is exercised in tests and the agent's local runs.

**Error shape:** RFC 9457 `application/problem+json` with `code` (stable, snake_case), and for data checks `check`, `location`, `expected`, `found`. Example: `check = running_balance`, `location = page 3, row 14`, `expected = 41250.00`, `found = 41520.00`. These values are shown in the UI. They are never logged; the log gets `code`, `check` and `location` only (D-063).

## 4. Import pipeline (stages 2–4)

```mermaid
flowchart TD
  A["Drop zone upload\n(password already removed, D-042)"] --> B["Hash file\nskip if sha256 known"]
  B --> C["Store original bytes in DB\nsource_documents: received"]
  C --> D["jobs: parse_document"]
  D --> E{"Detect type"}
  E -->|"SBI / Axis PDF"| F["PdfPig words with positions\n→ bank parser"]
  E -->|"INDmoney xlsx"| G["xlsx parser"]
  E -->|"CAS PDF"| H["casparser bridge"]
  E -->|"Card, payslip, Form 16, EPF, PPF"| I["LLM gateway\nextract + code checks"]
  F --> J["Checks: running balance,\nopening + rows = closing"]
  G --> J
  H --> J
  I --> J
  J -->|"fail"| K["rejected, or extraction review queue"]
  J -->|"pass"| L["Preview: range, new, existing,\npossible duplicates"]
  L -->|"he commits"| M["statement_lines + sources\nstatement_periods"]
  M --> N["Deriver → entries + postings"]
  N --> O["Transfer matcher → transfer_links"]
```

### 4.1 Reading PDFs
- `PdfWordReader` (in `Importers`) opens the PDF with PdfPig **without a password** and returns a `WordDocument`: pages, each with words (`text`, `x`, `y`, `width`, `height`, `font size`). A file that cannot be opened without a password gives `password_protected` (D-042). Upload refuses such files before storing anything. A page with no words gives `no_text_layer` (D-070).
- **Parsers never see the PDF.** They take a `WordDocument`. Fixtures are scrubbed `WordDocument` JSON files (D-077), so a parser test uses the bank's real layout and no real data.

### 4.2 Bank parsers
One class per bank: `SbiStatementParser`, `AxisStatementParser`. Each:
1. Finds the header row by its column names and records the x-range of each column.
2. Groups words into rows by `y`, then assigns each word to a column by x-overlap. A row with no date continues the previous row's description (Axis wraps `Particulars` over two lines).
3. Reads the opening balance (SBI: above the table, "Your Opening Balance on …"; Axis: the `OPENING BALANCE` row) and the closing balance (SBI: below the table; Axis: the last balance or the summary).
4. Parses dates (SBI `DD-MM-YY`, Axis `DD-MM-YYYY`) and amounts (commas, `0` meaning empty in SBI, blank meaning empty in Axis).
5. **Checks:** each row's balance = previous balance − debit + credit; first row against the opening balance; last against the closing balance. A failure rejects the whole file with the first failing check (`running_balance` and its location).
6. Splits the narration (D-071) into `channel`, `upi_kind`, `reference`, `counterparty_name`, `counterparty_vpa`, `counterparty_bank`.
7. Assigns `occurrence` per identical key parts within the file, in file order, then computes `line_key`.
8. Returns a `ParsedStatement` (account match by masked number, period, opening, closing, lines). It never throws with input text in the message.

**Narration patterns seen** (RFC 2026-12-07):
- Axis: `UPI/P2A/<ref>/<name>/<note>`, `UPI/P2M/<ref>/<merchant>/<note>`, `RD/<number>/<name>`.
- SBI: `UPI/CR/<ref>/<name>/<bank>/<vpa>/<note>`, `UPI/DR/<ref>/…`, `IMPS/<ref>/…`, `DIRECT DR`, `ACHDr <mandate ref> <name>`, `ACHCr <ref> <name>`.
- Unknown shapes get `channel = other` and keep the full description. They never fail the import.

### 4.3 Preview, commit, undo
- **Preview** (no ledger writes): date range, line count, how many keys already exist, and "possible duplicate" rows: same account and amount within ±1 day, with a different key, from a different document (RFC B2). With no possible duplicates the preview is one click.
- **Commit** in one transaction: take a `pre_import` backup first (D-061 discipline applied to imports, RFC Major H); insert new lines; add `statement_line_sources` rows for all lines including existing ones; insert `statement_periods`; mark the document `committed`; queue `rederive` for affected lines.
- **Undo**: delete the document's `statement_line_sources`; delete lines left with no source and their derived entries; mark the document `undone`. Labels and links stay, keyed by line key.

### 4.4 The deriver
Turns each statement line into one entry (D-055), in `Core` with a thin `Data` adapter.

1. Find the effective classification: manual label → matching counterparty rule in effect on the line's date (lowest priority number, newest on ties) → `Unclassified`.
2. Build postings by kind:
   - spend: account `−amount` (out of a bank) or card `−amount`; category `+amount` (or one per split).
   - income: account `+amount`; category `−amount`. A salary credit from the employer counterparty goes to `Salary clearing` instead (D-056).
   - card_payment from a bank: bank `−amount`; `Card payments in transit` `+amount`. On the card side, a payment line posts card `+amount`, `Card payments in transit` `−amount`.
   - transfer to own account: bank `−amount`; `Transfers in transit` `+amount`; the other side reverses it.
   - investment: bank `−amount`; investment/RD/US broker account `+amount` at cost.
   - unclassified: account ±amount; `Unclassified` ∓amount.
3. Write the entry with `posted = 0`, insert postings, flip `posted = 1` (the trigger checks the sum).
4. If a derived entry already exists for the line and differs, replace it as a whole under session context `tt.replace_derived` and write `entry.replace` to the audit log.

**Re-derive** runs as a job after a label, rule or link change, for exactly the affected lines. A rule with `effective_from` only touches lines on or after that date (D-060).

### 4.5 Transfer matching (stage 3)
- Classification never waits for matching (RFC Major A).
- For each outflow with kind `transfer`, `card_payment`, `investment` or `lrs`, the matcher looks for the other side:
  1. Same UPI reference on another of his accounts → `confirmed` with `matched_on = upi_ref` (both banks print the 12-digit ref, RFC 2026-12-07).
  2. Otherwise, an equal amount within the window for that account pair (default ±3 days; card payments up to 45 days) → `suggested`.
  3. More than one candidate → `suggested` for each, shown together for him to choose.
  4. Nothing → `unmatched` ("waiting for the other side").
- A `rejected` pair is never suggested again.
- Pairing never changes spending totals; it only moves money out of a clearing account when confirmed, through re-derive.

### 4.6 LLM extraction (stage 4)
All calls go through `LlmGateway`, the only class allowed to hold an OpenAI client. Its public methods are tasks, not chat: `ExtractCardStatement`, `ExtractPayslip`, `ExtractForm16`, `ExtractEpfPassbook`, `ExtractPpfStatement`.

Order of a call:
1. Hash check: an already-imported file never reaches the gateway.
2. Size pre-check: page count and token estimate. Over `llm.max_input_tokens_per_doc` → refused (`refused_size`).
3. Cap check: this calendar month's `llm_calls.cost_usd` plus the estimate must stay under `llm.monthly_cap_usd` → else `refused_cap` (D-084). At 80% the UI shows a warning.
4. Text: PdfPig words in reading order, one line per visual row, the whole document in one call (RFC Major D).
5. Pseudonymise: identity list by exact match (case and whitespace insensitive); then other people's VPAs, phone numbers and names in narrations get stable placeholders (D-038).
6. Pre-send scanner: PAN `[A-Z]{5}[0-9]{4}[A-Z]`, 10-digit phone starting 6–9, 9–18-digit account numbers, 16-digit cards, emails. Any hit → `blocked_scanner`, nothing sent.
7. Call with `store: false`, a JSON schema response format, the prompt version and the schema version. Log a `llm_calls` row (no text).
8. Invalid JSON → one retry on the same model. HTTP 429 `insufficient_quota` → never retried.
9. De-pseudonymise locally, then run the code checks for the document type (RFC Major D). Pass → preview as for banks. Fail → `extraction_reviews` with the failing check, the source page next to editable rows, re-checked after each edit.
10. Tests replay recorded responses; no test calls the API.

### 4.7 CAS through casparser (stage 4)
- `tools/casparser-bridge/parse_cas.py` reads `{ "path": ... }` as JSON on stdin, calls `casparser.read_cas_pdf` with an empty password (the CAS is password-free, D-042), and writes JSON to stdout. The service writes the bytes from `source_document_contents` to a temp file under `C:\TrueTally\data\tmp\` and deletes it afterwards. This runner is the only code allowed to start a process (D-043).
- The service runs it with the Python install's full path from configuration, a 60-second timeout, and no network access needed (`casparser-isin --update` is never run automatically).
- Output becomes valuation snapshots and, where the CAS lists transactions, statement lines for the investment account.

### 4.8 INDmoney (stage 4)
- **LRS report:** skip the summary block; find the header row starting `Transaction Date`; read rows until the first blank; `-` means empty; USD withdrawals are negative. Check: the summary totals equal the sum of rows. Each deposit is an `lrs` transfer from the bank to the US broker account, with GST as a fee.
- **Wallet statement:** header row starting `Date`; sign from `Money Movement`; trim stray line breaks in cells; commission rows post as fees.
- **Holdings export:** `As Of Date` from the header block; columns matched by prefix (`($) Cost Pri`, `($) Market P`, `($) Market V`, `($) Unrealiz`) until the first real file confirms exact names. Checks: `Quantity × Market Price = Market Value` and `Market Value − Invested = Unrealized P&L` to 4 decimals. Holdings rebuilt from wallet trades must agree within $0.10 per ticker; larger gaps go to review.
- The USD→INR rate for the snapshot is asked for in the preview (D-075).

## 5. Background jobs

- `JobRunner : BackgroundService` polls `jobs` every 2 seconds for `pending` rows, one at a time (one user, no need for parallelism), sets `running`, writes `heartbeat_at` every 10 seconds, and finishes with `done` or `failed` plus `error_code`.
- On startup it resets stale `running` rows (see `schema.md`, `jobs`).
- Handlers receive the job id and `subject_id` only (D-063).
- A failed job appears on the health page with a Retry button. LLM jobs have no automatic retry.

## 6. Storage, keys and backups

**Folders** (owned by `truetally-svc`; his login has no access):
- `C:\TrueTally\app\` release build (he deploys here)
- `C:\TrueTally\data\keys\` DPAPI-protected key files, `unlock.json`
- `C:\TrueTally\data\logs\` Serilog JSON files, 30 days kept
- `C:\TrueTally\data\backups\` local encrypted backups, last 14 kept

**Original documents** are stored as bytes in `tt.source_document_contents` (D-053), so the database backup contains them. **Data key:** an AES-256-GCM key used for backups. It is DPAPI-protected under the service account and wrapped by the recovery key (D-035).

**Backups:**
1. `BACKUP DATABASE … TO DISK = 'C:\TrueTally\data\backups\tmp.bak' WITH CHECKSUM, COPY_ONLY` (Express has no SQL Server Agent, so the app's timer runs it; a Task Scheduler entry is the fallback).
2. The app encrypts the `.bak` with the same data key scheme, writes `truetally-<utc>.bak.enc`, deletes `tmp.bak`, and records `backup_runs`.
3. If the configured secondary backup mirror (`externalBackupPath`, e.g. `D:\TrueTally-backup\` on a separate physical HDD, outside OneDrive) exists and contains `truetally-backup.marker`, the app automatically copies the newest encrypted backup there and records `copied_to_mirror = 1`. Normal folder access is kept as-is (with `truetally-svc` granted Modify) because `.bak.enc` and `recovery-key.json` are encrypted.
4. Runs: daily at 21:00 if the machine is on, before every import commit, before every migration (by `migrate.ps1`'s checklist), and on demand.
5. Periodically (at least every 30 days), he manually copies the newest `truetally-*.bak.enc` (and `recovery-key.json`) from `D:\TrueTally-backup\` to an external drive / offline storage and checks the confirmation checkbox on the Health page (`PATCH /api/backups/{backupId}`, setting `copied_to_external = 1` and `external_confirmed_at`). The dashboard/Health shows "Last backup" and "Last copy to external drive"; Health warns if a configured mirror copy missed, and turns amber after 30 days without a confirmed external copy.
6. **Monthly restore test** (`scripts/restore-test.ps1`, run by him): decrypt the latest backup, restore it under a scratch database name on the real instance, compare row counts and the sum of postings per account, drop the scratch database, record `restore_verified_at`.
7. SQL Server reads and writes `.bak` files as its own identity (`NT SERVICE\MSSQL$TRUETALLY`), so that identity has Modify on `data\backups` only (runbooks §5).

**Admin tasks.** Anything that needs the service account's DPAPI keys runs as a subcommand of the same executable, started by him with `runas /user:truetally-svc /profile`. In task mode the app runs the task, prints a result and exits; it does not start Kestrel.

| Task | Does |
|---|---|
| `--task set-passphrase` | asks twice, writes `keys\unlock.json` (PBKDF2 hash) |
| `--task create-recovery-key --out <path>` | asks for the recovery passphrase, writes the wrapped data key (D-035) |
| `--task restore-test` | step 6 above |
| `--task decrypt-backup --in <enc> --out <bak>` | for a manual restore |
| `--task recover --recovery-key <path>` | unwraps the data key with the recovery passphrase and re-protects it with this account's DPAPI |

Tasks never print secrets or data values, and they log like the service does (§7).

**Schema guard.** At startup the service compares the newest migration in its build with `__EFMigrationsHistory`. If they differ, it serves only `/api/session*` and `/api/health*`, every other endpoint answers 503 with code `schema_behind`, and Health reports "Database schema behind: run migration <name>". The service's SQL login cannot alter the schema (runbooks §3).

## 7. Logging and the diagnostic bundle

- Serilog, JSON lines, file sink only. Each line: timestamp, level, event code, ids, counts, durations, check names, hashes.
- Forbidden in logs: descriptions, names, VPAs, amounts, balances, file names, passwords, prompt or response text. Parser exceptions carry a code and a location only.
- EF Core: `EnableSensitiveDataLogging` never called; parameter values are not logged.
- **Log scan test:** runs every fixture import and the API tests with a capturing sink, then fails on any match of PAN, phone, account, card, email or VPA (`[\w.\-]{2,}@[a-z]{2,}`) patterns, or any fixture description text.
- **Diagnostic bundle** (`GET /api/diagnostics/bundle`): app version, parser versions, last 200 log lines (already safe), job states and error codes, and counts per table. He can hand it to the agent.

## 8. Frontend

- **Shell:** left navigation (Dashboard, Import, Review, Ledger, Accounts, Months, Health), a top bar with the month picker, "last import" and "last backup", and the page area. Unlock screen before anything else.
- **Data:** types generated by `openapi-typescript` from `docs/api/openapi.yaml` into `web/src/api/schema.d.ts`; calls through `openapi-fetch`; caching with TanStack Query. No hand-written API types.
- **Money on the wire** is a decimal string (`"41250.00"`), never a JavaScript number. The UI formats it with the Indian grouping (`₹41,250.00`, `₹1,23,456`).
- **Tokens:** CSS variables in `web/src/styles/tokens.css`, generated from `docs/design-system.md`. Components use tokens, never raw colours or pixel values.
- **Every figure shows an as-of date;** partial months are marked; "Unlabelled ₹X (Y%)" is always visible on spending views (D-059, D-082).

## 9. Testing strategy

| Layer | What is tested | Where |
|---|---|---|
| Core | sign conventions, sum-to-zero builder, allowed kind/posting combinations, line key canonical form, narration splitter, matcher rules | `TrueTally.Core.Tests` |
| Data (LocalDB) | posting trigger rejects unbalanced entries; posted postings cannot change; statement lines cannot update; derived entry replace works only with session context; migration from previous version keeps row counts and totals | `TrueTally.Data.Tests` |
| Importers | each parser against scrubbed fixtures: row count, opening, closing, every running balance, keys, occurrence on repeated rows | `TrueTally.Importers.Tests` |
| API | contract test against `openapi.yaml` (every path, method, status and schema property); unlock and lock; Host filter; `no-store`; log scan; egress guard (D-043); CSP header | `TrueTally.Api.Tests` |
| LLM (stage 4) | pseudonymiser, scanner, cap, `store:false` in the captured HTTP body, replayed responses through code checks | `TrueTally.Llm.Tests` |
| Web | components with Vitest; type check with `tsc --noEmit` | `web/` |

**Database for tests:** each test class creates a LocalDB database `tt_test_<guid>`, applies migrations, and drops it afterwards. A guard in the test base refuses any connection string whose server is not `(localdb)\…`.

## 10. Commands (for the agent and for him)

| Purpose | Command |
|---|---|
| Build everything | `dotnet build` and `npm --prefix web run build` |
| Test .NET | `dotnet test` |
| Test web | `npm --prefix web test` and `npm --prefix web run typecheck` |
| Regenerate API types | `npm --prefix web run gen:api` |
| Run in development | `dotnet run --project src/TrueTally.Api` and `npm --prefix web run dev` |
| New migration | `dotnet ef migrations add <Name> --project src/TrueTally.Data --startup-project src/TrueTally.Api` |
| Migration script for review | `scripts/migrate.ps1` (he runs it; see runbooks) |
| Deploy | `scripts/deploy.ps1` (he runs it; see runbooks) |