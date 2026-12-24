# Decisions

This file is the single source of truth for what TrueTally is and how it is built. When another file disagrees with this one, this one wins.

- `AGENTS.md` holds standing rules for the coding agent and links here.
- `progress.md` holds status only and never restates a decision.
- `docs/designs/truetally.md` is the review record (RFC) that most decisions came from. It keeps rejected options for history; do not build from it directly.

**Status values:**
- **Decided:** settled by the author. Change only by editing this file with a new date.
- **Proposed:** written by the planning model while drafting the architecture. Treat as decided unless the author marks it otherwise. Each one says why.

To change a decision, edit its row, add the date and the reason, and note which files must follow.

---

## 1. Product and scope

| ID | Decision | Status | Source |
|---|---|---|---|
| D-001 | TrueTally is a personal finance ledger and adviser for one owner, built from scratch. No users table, no multi-user features. | Decided | RFC decision 1, B1 |
| D-002 | It runs only on his personal Windows machine. Statements, the database and backups never leave it, except text sent to his private paid OpenAI org API (`store: false`, `D-039`, `D-040`) when needed for extraction, onboarding, or layout-diff troubleshooting. | Decided (updated 2026-12-10) | RFC decision 2; owner 2026-12-10 (private paid OpenAI org API; follow: `architecture.md`, `implementation-plan.md`) |
| D-003 | Tracking and the adviser are both in scope. The adviser is built only after the checkpoint (D-090). | Decided | RFC decision 3 |
| D-004 | Nothing is live. The app changes only when he imports a file or edits something. No market prices, bank APIs, Account Aggregator or SMS. | Decided | RFC decision 4, non-goals |
| D-005 | Success at six months: spending analytics he finds clear, a net worth he trusts, advice that names where he broke his rules. Failure: buggy, or little value. | Decided | RFC overview |
| D-006 | Non-goals: dark mode; depreciating gadgets as assets; advice to anyone else. Deferred from v1: phone access, reminders, notifications, `.ics` export, push, Tailscale, PWA, OCR, Ollama, fetching statements from email. | Decided | RFC non-goals, decisions 17 |

## 2. Platform and stack

| ID | Decision | Status | Source |
|---|---|---|---|
| D-010 | Built with Google Antigravity (Gemini). Planning and design are done separately with stronger models; this repo's `docs/` carries the result. | Decided | RFC decision 6 |
| D-011 | Backend: ASP.NET Core on **.NET 11 (STS)**, C#. One process that also serves the built React bundle. *Updated 2026-12-24:* upgraded from .NET 10 (LTS) to .NET 11 (STS) per owner approval (follow: `global.json`, `Directory.Build.props`, `Directory.Packages.props`, `dotnet-tools.json`, `Readme.md`). | Decided (updated 2026-12-24) | RFC decision 6, Major H; owner 2026-12-24 |
| D-012 | Frontend: **React + TypeScript + Vite**, with Tailwind CSS and shadcn/ui components, TanStack Query for server state, React Router. | Decided (React), Proposed (rest) | RFC decision 6, alternatives |
| D-013 | Animation: **Motion** only. No GSAP, no Rive or Lottie. | Decided | RFC decision 7, Major I |
| D-014 | Database: **SQL Server Express** (2025, or the current major version at install) as a Windows service for real data. **LocalDB** of the same major version for development and tests. No Docker anywhere. | Decided | RFC decision 10 |
| D-015 | Data access: **EF Core** (SQL Server provider). Triggers and constraints the model cannot express are written as raw SQL inside migrations. | Proposed: the author knows SQL Server and C#; EF Core keeps migrations scriptable (D-061). | |
| D-016 | Background work: an in-process `BackgroundService`. Each job is a row in `jobs` with a status. No Hangfire. LLM jobs are never retried automatically. | Decided | RFC open decision 3 |
| D-017 | PDF text: **PdfPig** (MIT). Words are read with their coordinates so columns survive. | Decided (library proposed in RFC) | RFC decision 11, 2026-12-07 note |
| D-018 | CAS parsing: **`casparser`** (Python, MIT) run locally through a small bridge script. Python is installed only for this. | Decided | RFC decision 11 |
| D-019 | LLM access: OpenAI through **Microsoft.Extensions.AI**, model **gpt-6-luna** for extraction. One gateway class is the only code that may call the API. | Decided | RFC Major D, F |
| D-020 | Versions are pinned: NuGet through `Directory.Packages.props`, npm through `package-lock.json` with exact versions. The agent upgrades a package only when a task says so. | Decided | RFC Major I |
| D-021 | Tests: xUnit for .NET, Vitest for the frontend. Integration tests run against LocalDB. | Proposed: standard choices with no extra services. | |
| D-022 | Logging: Serilog writing JSON lines to a rolling file in the service's log folder. No console sink in the service. | Proposed: one sink, easy to scan in the PII test (D-063). | |
| D-023 | Test assertions: **Shouldly** for .NET tests. | Proposed (2026-12-07): permissive open-source licence (unlike FluentAssertions v8+), concise readable failure messages. | S1-01 |

**Why each component exists** (RFC Major I asks for one line each):

| Component | Why it is here |
|---|---|
| ASP.NET Core | One process for API, jobs and static files; the author's strongest language. |
| SQL Server Express | Exact decimals, triggers for sum-to-zero, runs as a Windows service, the author knows it. |
| LocalDB | Same engine for tests, with no way to reach real data. |
| EF Core | Typed queries and scriptable, reviewable migrations. |
| PdfPig | Reads bank and card PDFs locally with word positions. |
| `casparser` + Python | Exact CAS parsing that keeps the PAN-heavy CAS away from the LLM. |
| Microsoft.Extensions.AI | Thin client for the one gateway; swappable model. |
| Serilog | Structured, file-only logs that a test can scan. |
| React, Vite, TypeScript | The UI ecosystem the author chose over Blazor. |
| Tailwind + shadcn/ui | Tokens as CSS variables; components the agent can own and edit. |
| TanStack Query | Caching and refetching of API data without hand-written state. |
| Motion | The only animation library. |
| openapi-typescript + openapi-fetch | TypeScript types and a typed client generated from `docs/api/openapi.yaml`. |

## 3. Security and privacy

| ID | Decision | Status | Source |
|---|---|---|---|
| D-030 | **A separate Windows account is the wall.** The real app runs as a Windows service under a dedicated local account (`truetally-svc`). Only that account can reach the real SQL Server instance, the data folder, logs and backups. His everyday login, where Antigravity runs, can reach LocalDB and nothing else. | Decided | RFC B3 |
| D-031 | **Unlock passphrase on the running app.** On localhost with no login, any process running as his user (including the coding agent and its browser) could call the real API. So the app is locked until he types a passphrase. It stays unlocked for 30 minutes of inactivity, through an HttpOnly, SameSite=Strict cookie that only his browser holds. This is not a multi-user login: there is one owner and no account management. | Decided (author, 2026-12-07) | Conflict between RFC B3 and decision 17 |
| D-032 | The API accepts requests only with a `Host` header of `localhost` or `127.0.0.1` (blocks DNS rebinding), and Kestrel binds to `127.0.0.1` only. Every API response sends `Cache-Control: no-store`. | Proposed: required for D-031 to mean anything. | RFC Major H |
| D-033 | He deploys; the agent builds. A publish script copies a release build into the service's folder and restarts the service. The agent never runs it. | Decided | RFC B3 |
| D-034 | Secrets (the backup data key, the OpenAI key, the identity list) are protected with DPAPI under the service account. Nothing secret is in `appsettings*.json`, user-secrets or environment variables. No document password is ever stored (D-042). *Changed 2026-12-07: PDF passwords and the document-store key removed. Follow: architecture §6, schema.md.* | Decided | RFC B3, B6; owner 2026-12-07 |
| D-035 | Three-tier backup & recovery design: (1) local encrypted backups in `C:\TrueTally\data\backups\` (last 14 kept, AES-256-GCM with the service DPAPI-protected data key); (2) automatic secondary mirror to a separate physical internal HDD folder (`D:\TrueTally-backup`, outside OneDrive, configured via `externalBackupPath` + `truetally-backup.marker`; existing folder permissions kept as-is with `truetally-svc` granted Modify, safe because `.bak.enc` and `recovery-key.json` are encrypted); (3) periodic manual copy of `recovery-key.json` and the latest `truetally-*.bak.enc` to an external disk or offline storage, confirmed by checking the external-copy checkbox in Health (`PATCH /api/backups/{backupId}`, 30-day reminder window). A **recovery key** wraps the backup data key with a recovery passphrase kept in his password manager. **Owner responsibility & new-machine rule:** he keeps the `truetally-svc` 32+ char password, `tt_admin` SQL login password, unlock passphrase, recovery passphrase, and `recovery-key.json` outside git; on a new machine or Windows reinstall, `truetally-svc`'s password does not restore DPAPI keys, so recovery requires `recovery-key.json` + recovery passphrase + `.bak.enc`. *Changed 2026-12-08: separated automatic internal-HDD mirror (`D:\TrueTally-backup`) from manual external-drive confirmation (30-day window).* | Decided (2026-12-08) | owner 2026-12-07, 2026-12-08 |
| D-036 | Real data in SSMS: he connects with a SQL login and types the password each time; it is never saved. | Decided | RFC B3 |
| D-037 | Statement files leave Downloads straight away. He removes the password (D-042), uploads the unlocked copy through the drop zone, then deletes both files from Downloads. The service stores the original bytes in the database (D-053). There is no inbox folder. *Changed 2026-12-07: the inbox was dropped as not worth its permission setup, and the encrypted file copy was replaced by database storage.* | Decided (2026-12-07) | RFC B3, B6; owner |
| D-038 | LLM privacy: text only, never page images, sent through his private paid OpenAI org API with `store: false` (`D-039`, `D-040`; data not used for training). Mandatory pseudonymisation and the pre-send blocking scanner (`blocked_scanner`) are removed so real financial text can be sent when needed without blocking extraction, onboarding, or layout-diff troubleshooting. | Decided (updated 2026-12-10) | RFC Major D, E; owner 2026-12-10 (removed mandatory redaction & pre-send block for private OpenAI org API; follow: `architecture.md`, `schema.md`, `implementation-plan.md`) |
| D-039 | Every LLM request sends `store: false`. Structured chat calls set it through `ChatOptions.RawRepresentationFactory` with `StoredOutputEnabled = false`; Responses API KB chat calls set `"store": false` explicitly in the request body. HTTP-level tests capture the real request bodies and check them. `OpenTelemetryChatClient.EnableSensitiveData` is set to `false` in code. | Decided (updated 2026-12-22) | RFC Facts checked; owner 2026-12-22 |
| D-040 | The OpenAI API key is a restricted key with Assistants and Batch set to None, and Vector stores set to read/search (for the KB-only `file_search` chatbot). Files remains None unless uploading from TrueTally is added later. Auto-recharge is off. | Decided (updated 2026-12-22) | RFC Major E, F; owner 2026-12-22 (allowed Vector stores read/search for KB chatbot) |
| D-041 | Full-disk encryption on the machine. The machine runs Windows Home and Device Encryption is on (checked 2026-12-07). Windows Home cannot turn on BitLocker To Go, so the secondary mirror (`D:\TrueTally-backup`) and external drive copies rely on the app's AES-256-GCM backup encryption only (D-035). | Decided (2026-12-07, updated 2026-12-08) | RFC Major H |
| D-042 | **Passwords are removed before upload.** He opens the protected PDF in Edge or Chrome, types the password, and saves it through Print → **Save as PDF**. For an `.xlsx`: File → Info → Protect Workbook → Encrypt with Password, clear the box, and save as a new file. He uploads the unlocked copy. The app never asks for, stores or uses a document password. A PDF that PdfPig cannot open without a password, or an `.xlsx` that is an encrypted package, is refused at upload with `password_protected`, and nothing is stored. A PDF with only an owner password (print or copy restrictions) is accepted. If a browser-saved copy loses its text layer or breaks formatting (confirmed on CDSL CAS, 2026-12-22), he unlocks locally with `qpdf --decrypt` before upload instead (runbooks §12). | Decided (2026-12-07, updated 2026-12-22) | owner |
| D-043 | **No hidden network access.** Only `TrueTally.Llm` may reference network or LLM types. A test reads the metadata of every TrueTally assembly in `src/` and `tools/`. It fails if any other assembly references types in `System.Net.Http`, `System.Net.Sockets`, `System.Net.WebSockets`, `System.Net.Mail`, `System.Net.NetworkInformation` or `System.Net.Quic`, or the types `System.Net.WebClient`, `WebRequest`, `HttpWebRequest`, `FtpWebRequest`, `HttpListener` or `System.Diagnostics.Process`, or anything in `OpenAI` or `Microsoft.Extensions.AI`. The allowlist changes only when a task's text says so; in stage 4 the casparser runner will need `Process`. Non-API responses carry a Content-Security-Policy that allows only the app's own origin. Until the LLM gateway goes live, a Windows Firewall rule blocks all outbound traffic from the service executable (runbooks §6). | Decided (2026-12-07) | owner |

## 4. Data model and ledger

| ID | Decision | Status | Source |
|---|---|---|---|
| D-050 | `truetally_erd.md` is superseded. The schema is `docs/schema.md`. | Decided | RFC B1 |
| D-051 | **Light double-entry.** Each event is one entry with signed postings. Postings must sum to zero, enforced in the database: postings are written first, then the entry is flipped to `posted = 1` in the same transaction, and a trigger rejects the flip unless the sum is zero. Screens show plain transactions, never debits and credits. | Decided | RFC open decision 1, Major A |
| D-052 | **Sign convention:** a positive posting increases an asset or an expense; a negative posting increases a liability, income or equity. A card's balance is negative when he owes money. Amounts on statement lines are always positive with a separate direction (`D`/`C`). | Proposed: one convention, tested from the first commit (RFC Major A). | |
| D-053 | **Four layers** (RFC B2): (1) original documents, stored as bytes in the database (`source_document_contents`) and indexed by SHA-256, protected by the wall (D-030), disk encryption (D-041) and encrypted backups (D-035); (2) immutable statement lines with natural keys; (3) his labels, notes and links, attached to line keys; (4) derived data, rebuildable from 2 and 3. *Changed 2026-12-07: originals moved from the encrypted file store into the database, so that one backup holds everything.* | Decided | RFC B2; owner 2026-12-07 |
| D-054 | **Line key:** account + posting date + amount + direction + reference (UPI/bank reference, when present) + occurrence index (1st, 2nd… identical line on that day, counted within one document in document order). The running balance and the description are not in the key. | Decided | RFC B2 |
| D-055 | **Entries derived from statement lines are replaceable as a whole.** A posted entry's postings are never edited. When a label, rule or transfer link changes, the deriver deletes the derived entry and inserts a new one in the same transaction, and writes an audit row. Manual entries are corrected only by a new reversing entry. | Proposed: reconciles "posted postings never change" (Major A) with "derived data is rebuildable" (B2). | |
| D-056 | **Clearing accounts** hold money in transit, so classifying never waits for pairing: `Salary clearing` (bank salary credits land here; the payslip's compound entry clears it), `Card payments in transit` (a CRED or bank-to-card payment whose card is not yet known), `Transfers in transit` (own-account moves whose other side is not imported yet). Clearing balances are never spending or income. | Proposed: makes Major A's "classify as transfer whether or not paired" and the payslip compound entry work without rewriting history. | |
| D-057 | **Payslip as one compound entry:** gross → income; his EPF share → EPF account; TDS → tax; professional tax → tax; other deductions → their categories; net → Salary clearing. Until a payslip is imported, the Salary clearing credit is treated as net income in analytics. | Decided (compound entry), Proposed (clearing) | RFC Major A |
| D-058 | **Cash:** an ATM withdrawal is spending at once, in the category "Cash, not itemised" (a want by default, changeable per entry). No cash wallet account and no counts. Analytics show the cash share each month. Revisit if cash goes above about 5% of monthly spending. | Decided | RFC open decision 5 |
| D-059 | **Classification:** one scheme. Every entry has a kind (spend, income, transfer, card payment, investment, refund, opening balance, adjustment, unclassified). Categories have a default bucket (need, want, none); a posting may override it. Unlabelled money goes to the `Unclassified` category and is always shown as "Unlabelled ₹X (Y%)", never folded into "Other". The 50/30/20 mapping is a setting. | Decided | RFC Major A, B |
| D-060 | **Changes over time:** every rule change and relabel states whether it applies to all past data or only from a date. | Decided | RFC Major A |
| D-061 | **Migrations:** forward-only; generated with `dotnet ef migrations script --idempotent`; reviewed; applied by him by hand after a full `BACKUP DATABASE`. Any DROP or column type change needs his explicit approval in the task. Never `Database.Migrate()` against the real database. Migration tests load synthetic data into the old schema, migrate, and check row counts and totals. | Decided | RFC B3 |
| D-062 | Column types: INR as `decimal(18,2)`; units and NAV as `decimal(20,6)`; quantities as `decimal(18,8)`; FX rates as `decimal(18,6)`; `date` for posting dates; `datetimeoffset` in UTC for events; financial year computed in Asia/Kolkata. | Decided | RFC B1, 2026-12-07 samples |
| D-063 | Logs carry IDs, counts, hashes and error codes only. Exceptions never embed input text. Job arguments are IDs only. EF Core sensitive-data logging is off. A test scans log output from fixture runs for PAN, account, phone, email and VPA patterns. | Decided | RFC B3 |
| D-064 | The only thing ever shared with the coding agent from real use is a **diagnostic bundle** the app exports: versions, error codes, check names, counts and row positions, no values. | Decided | RFC B3 |
| D-115 | **Deposits are accounts.** Each FD or RD is its own `fd`/`rd` account with an opening date and a maturity date (`accounts.maturity_date`). The maturity date is required at creation and editable afterwards. Instalments are transfers into the account. The maturity credit is **one** Transfer line split into an account row for the principal, coming back from the deposit account, and an *Interest* income row for the interest. A **credit** Transfer may carry income-category split rows for this, and at least one row must be an account. When the maturity date is on or before today (Asia/Kolkata) and the balance is exactly 0.00, the account shows "Ready to archive". He archives it with a toggle after a confirmation; nothing is archived automatically. Archiving **any** account needs a balance of exactly 0.00 (`account_balance_not_zero`), and unarchiving is always allowed. Archived accounts are hidden from lists and new label choices, but their history stays and existing labels that point at them keep working. A renewed deposit is a new account. The separate FD/RD form is removed from the Accounts page. The `fixed_deposits` table and `/api/fixed-deposits` stay in place but unused until a later task, with his approval, removes them. | Decided (2026-12-11) | owner 2026-12-11 |

## 5. Imports

| ID | Decision | Status | Source |
|---|---|---|---|
| D-070 | **Bank statements are PDF only.** Runtime parsing stays deterministic in code from the PDF text layer with PdfPig: SBI (`S2-05`) and Axis (`S3-03`) keep custom hand-written C# parsers, while post-Stage 5 additional banks use a bounded layout-recipe interpreter (`concepts_brief.md`) with shared UPI/NEFT/IMPS splitters, custom bank support, and immediate `provisional` onboarding (promoted to `confirmed` on a second continuous statement). When onboarding a new bank or when an existing parser/recipe breaks due to layout drift, try local math/geometry first and fall back to his OpenAI API (`LlmGateway`) to propose a recipe fix or explain structurally what changed (safe to relay to the coding agent without pasting sensitive data). The in-app FAQ chatbot (`chat_kb`, KB-only via OpenAI Vector Store `file_search`) also runs solely through `LlmGateway` without sending ledger data. | Decided (updated 2026-12-22) | RFC decision 11 correction; owner 2026-12-10, 2026-12-22 (added KB-only FAQ chatbot via `LlmGateway`) |
| D-071 | **UPI narrations** are split into fields in code. Axis: `UPI/P2A/<ref>/<name>/<note>`, `UPI/P2M/<ref>/<merchant>/…`. SBI: `UPI/CR/<ref>/<name>/<bank>/<vpa>/<note>`, `UPI/DR/…`. SBI cuts names and VPAs short, so rules match VPAs by prefix or fall back to the name. | Decided | RFC 2026-12-07 samples |
| D-072 | **CDSL CAS** through `casparser`. | Decided | RFC decision 11 |
| D-073 | **Card statements, payslips, Form 16 (Form No. 130 from tax year 2026-27), EPF passbook, PPF statement:** LLM extraction into a JSON schema per document type, then code checks. A failed check sends the document to the manual review queue; nothing is posted automatically. At most one automatic retry, only for invalid JSON, on the same model (manual UI-triggered onboarding or layout-diff fallback calls under `D-070` are explicit user actions, not automatic job retries). | Decided (updated 2026-12-10) | RFC Major D; owner 2026-12-10 (clarified manual bank onboarding/diff fallback alongside D-070) |
| D-074 | Card issuers offer PDF only (Axis for both Axis cards, SBI Card, ICICI). All cards use D-073, one issuer at a time. | Decided (2026-12-07) | RFC samples |
| D-075 | **INDmoney** exports (`.xlsx`) are parsed in code: the LRS report, the wallet statement and the holdings export. Holdings give the valuation snapshot dated by `As Of Date`; holdings rebuilt from wallet trades must agree within $0.10 per ticker. The USD→INR rate for a snapshot is entered by hand or copied from the INDmoney app. | Decided (2026-12-07) | RFC decision 13 and samples |
| D-076 | **Duplicate safety:** importing any document any number of times, in any order, gives the same ledger. A file whose hash is already stored is skipped before any parsing or LLM call. Each import shows a preview (date range, new rows, rows already present, possible duplicates) and has one-step undo. | Decided | RFC B2 |
| D-077 | **Parser fixtures come from a local scrubber.** He runs it on a real file on his machine. It writes the PDF's words with their positions as JSON, with every value faked and balances recomputed so they still add up. He checks it by eye and commits it. Parsers read this word layout, so tests use the bank's real layout and none of his data. | Proposed: the RFC asks for layout-preserving fixtures (Major D); a word-layout JSON is much easier to scrub and review than a regenerated PDF. | RFC Major D |
| D-078 | Every statement line and entry records the parser name and version (or model, prompt version and schema version for LLM routes). | Decided | RFC Major D |

## 6. Monthly routine, net worth, LLM cost

| ID | Decision | Status | Source |
|---|---|---|---|
| D-080 | **Monthly session:** drop the month's files, review unknown payees and pending transfers, close the month. Target 30 minutes; the app times each session and shows the trend. Extra imports are allowed any time. | Decided | RFC B6 |
| D-081 | **Months are closed by hand** from a checklist built from coverage. Spending accounts gate closing (SBI, Axis, each card); valuation sources do not. A dormant card can be marked "no statement this cycle". The app nudges when every spending account is covered past a month's end. A late row reopens a closed month and marks it "changed after close". | Decided | RFC B4 |
| D-082 | Monitors and the adviser run only on closed months. Charts mark partial months. Every figure shows an as-of date. | Decided | RFC B4 |
| D-083 | **Net worth** is built from valuation snapshots: the latest per account, each showing its age and source. Market value minus money paid in is unrealised gain, never income. A statement value replaces an estimate. *Updated 2026-12-23:* for securities whose imported statement omits cost basis (such as Indian equities in CDSL CAS), manual cost allocations (`instrument_cost_allocations`) carry forward across future statement imports, and a linked broker cash wallet contributes only its idle unallocated balance (`max(0, funded − allocated)`) to Net Worth so wallet cash and stock market values are never double-counted. | Decided (updated 2026-12-23) | RFC Major C; owner 2026-12-23 |
| D-084 | **LLM cost visibility (no hard monthly cap):** Record `llm_calls` cost locally for tracking and optional soft UI warnings, with **no hard monthly dollar cap or refusal lock** (`refused_cap` removed). HTTP 429 `insufficient_quota` is never retried automatically; no automatic escalation to a stronger model. | Decided (updated 2026-12-10) | RFC open decision 10; owner 2026-12-10 (removed hard $2/month cap so private API credits are never artificially blocked; follow: `architecture.md`, `schema.md`, `implementation-plan.md`) |
| D-085 | Before any LLM call: a page count and token estimate; documents over the per-document limit are refused, not truncated. The per-document limit starts at **40,000 input tokens** and lives in configuration. | Decided (pre-check), Proposed (number: about 13 pages of card statement) | RFC Major D |

## 7. Build order and the agent

| ID | Decision | Status | Source |
|---|---|---|---|
| D-090 | **Stages:** 1 Foundations → 2 Thin working path (SBI PDF to one spending chart) → 3 Ledger complete → 4 Other documents and net worth → 5 Checkpoint → 5B Bank-agnostic PDF onboarding & layout-diff diagnosis → 6 Design system on real data → 7 Monitors → 8 Adviser → 9 Deferred items. Details in `docs/implementation-plan.md` and `concepts_brief.md`. | Decided (updated 2026-12-10) | RFC staging; owner 2026-12-10 (scheduled bank-agnostic onboarding track immediately after Stage 5 checkpoint) |
| D-091 | **Checkpoint:** two consecutive months closed through the monthly session, with no new features built during it. Each month passes when every account's ledger balance matches its statement's closing balance, the session takes about 30 minutes or less, under 10% of transactions are unlabelled, and from the second month no bug forced a correction to past numbers. A failed month is fixed and the count restarts. | Decided | RFC decision 18 |
| D-092 | Foundations fixes the design tokens and the app shell. No screen is polished until stage 6, on real data. | Decided | RFC B5 |
| D-093 | **Contract first.** `docs/api/openapi.yaml` is written before the UI that uses it. TypeScript types are generated from it. A contract test checks that the running API matches it. Mock data, if any, is generated from it. | Decided | RFC B5 |
| D-094 | Each stage ends with something he uses on his real data, not only passing tests. | Decided | RFC Major J |

## 8. Adviser and rules (stages 7–8)

| ID | Decision | Status | Source |
|---|---|---|---|
| D-100 | First monitors: 50/30/20 split, savings rate, category spikes, new recurring charges, card dues and utilisation, emergency fund. All deterministic. | Decided | RFC Major G |
| D-101 | Rule book: one Markdown file per rule in `rules/`, with frontmatter (id, version, financial years from/to, type statute/circular/heuristic, source URL, review-by date, status). Loaded at startup into an immutable `rules` table keyed by id + version with a content hash. An approved rule whose content changed without a version bump stops startup. | Decided | RFC open decision 8 |
| D-102 | Critic: code checks only. Code recomputes every number in a recommendation and validates every citation. A language critic is added only if disputes after about three months show judgement errors. | Decided | RFC open decision 7 |
| D-103 | Recommendations have a fingerprint and a lifecycle (new, seen, snoozed until a date, done, disputed with a reason) and store a copy of their inputs and the versions of model, prompt, rules and profile. Whether he acted is recorded. | Decided | RFC Major G |
| D-104 | Mascot: original artwork, static until the adviser exists, never the only signal of severity. | Decided | RFC decision 7, Major I |

## 9. Visual direction

| ID | Decision | Status | Source |
|---|---|---|---|
| D-110 | Light theme only. | Decided | RFC decision 7 |
| D-111 | Inspired by the owner's light glass, bento, and dark-ink contrast card references for widget craft, frosted-glass hierarchy, crisp dot-matrix/capsule/arc data graphics, smooth area curves, and high-contrast surfaces. Use a light frosted-glass canvas paired with bright crisp white cards and high-contrast deep pine-ink focal hero/chart cards (`#111B17`) led by emerald-pine, cobalt blue, and warm amber accents (never dark mode, purple/neon glows, or copied brand copy). `motion-feel-only-dark-glass.jpg` palette remains excluded. | Decided (updated 2026-12-23) | RFC decision 7; owner 2026-12-08, 2026-12-23 (approved Option 1 light frosted bento + deep pine-ink contrast cards) |
| D-112 | `docs/design-system.md` is the source of truth for the visual system and tokens are derived from it, not invented separately by the agent. | Decided | RFC B5 |
| D-113 | Use the Motion library (D-013) for brief app-load entrances and widget action/state feedback. Motion must explain a state change, respect reduced-motion preferences, and avoid loops or layout animation. The static reference image supplies no motion behavior. | Decided (owner, 2026-12-08) | Owner 2026-12-08 |
| D-114 | Use modular `@visx` packages as the React chart foundation, with app-owned SVG chart components and only the modules each chart needs. Pin packages when implementation adds them; do not add dependencies during DS-01. Keep API money as decimal strings and never use JavaScript `number` arithmetic on money. | Decided (owner delegated research, 2026-12-08) | [visx README](https://github.com/airbnb/visx); [Recharts README](https://github.com/recharts/recharts); owner 2026-12-08 |