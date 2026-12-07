# Progress

Status only. Decisions live in `docs/decisions.md`; tasks live in `docs/implementation-plan.md`.

## Current

- **Stage:** Stage 1 (Foundations) in progress; S1-06 complete.
- **Next agent task:** S1-07 API host basics.
- **Blocked:** S1-18 and S2-11 wait for DS-01 (`docs/design-system.md`).

## Open checks (him)

| Check | Needed by | Result |
|---|---|---|
| Windows edition (Home or Pro) and disk encryption state (runbooks §1) | S1-16 | — |
| SQL Server Express and LocalDB major versions match (runbooks §1, D-014) | S1-16 | — |
| PdfPig opens SBI's encrypted PDF (runbooks §13.1) | S2-02 | — |
| Browser download into the write-only inbox works (runbooks §12) | S3-12 | — |
| Disaster recovery drill on a spare user or VM (runbooks §15) | before stage 5 | — |
| Review the Proposed decisions in `docs/decisions.md` and the seed categories in `docs/schema.md` | S1-04 | Accepted as written (2026-12-07) |

## Log

Newest first. One entry per finished task: date, task ID, what changed, tests added, anything he must do.

- 2026-12-07: S1-06 Logging and the log scan test. Added static `LogEvents` event-code catalogue in `TrueTally.Core`, configured Serilog with `CompactJsonFormatter` and a rolling daily `.jsonl` file sink only (`TrueTallyLogging`, no console sink) in `TrueTally.Api`, and verified EF Core sensitive-data logging remains off. Added `CapturingLogSink` and `LogScan` in `TrueTally.Api.Tests` (detecting PAN, phone, account/card numbers, email, VPA, and supplied forbidden literals). Tests added (`TrueTally.Api.Tests`, 13 passing; solution totals: 43 Core, 33 Data, 13 Api): `LoggingAndLogScanTests` verifying unique `snake.case` event codes, fake VPA scan failure, sensitive pattern and fixture literal detection, compact JSON file-only logging, and EF Core LocalDB query log scan cleanliness. Next for him: review and commit `S1-06` changes (then prompt for `S1-07`).
- 2026-12-07: S1-05 Ledger triggers. Configured `.HasTrigger(...)` annotations on `statement_lines`, `entries`, and `postings` in `Stage1ModelConfiguration`, added raw-SQL migration `LedgerTriggers` (`20261207105046_LedgerTriggers`) implementing `trg_statement_lines_immutable`, `trg_entries_post`, `trg_postings_lock`, and `trg_entries_delete`, and updated `docs/schema.md` and `docs/deviation.md`. Tests added (`TrueTally.Data.Tests`, 33 total passing on LocalDB): `LedgerTriggerTests` (unbalanced / <2 postings / direct posted insert / unpost rejection, posted postings lock on insert/update/delete, `statement_lines` immutability, derived replacement allowed only with matching `SESSION_CONTEXT(N'tt.replace_derived')` and blocked on manual entries, plus `Stage1Schema` → `LedgerTriggers` migration preserving row counts and posting sums) and updated `LocalDbMigrationRoundTripTests`. Next for him: review and commit `S1-05` changes.

- 2026-12-07: S1-04 Stage 1 schema migration. Added Stage 1 EF Core entities (`AccountEntity`..`SettingEntity`), configurations (`Stage1ModelConfiguration`, `CheckSql`), seeds (`Stage1Seeds`: 3 clearing accounts, 30 categories, 2 counterparties, 3 counterparty rules, 5 settings), and `Stage1Schema` migration (`20261207104529_Stage1Schema`) with no stage-3/4 tables. With owner approval, widened `counterparty_rules.match_field` (`varchar(16)` → `varchar(24)`), `entries.kind` (`varchar(14)` → `varchar(20)`), and `labels.entry_kind` (`varchar(14)` → `varchar(20)`), updated `docs/schema.md`, and created `docs/deviation.md` to track deviations. Tests added (`TrueTally.Data.Tests`, 28 total passing on LocalDB): `Stage1SchemaTests` (table/seed checks, every unique key and check constraint violation, cascade delete on `label_splits`, restrict on other FKs) and updated `LocalDbMigrationRoundTripTests` (`InitialEmpty` → `Stage1Schema` → `0` → `Stage1Schema` round-trip). Next for him: review and commit `S1-03`/`S1-04` changes.
- 2026-12-07: S1-03 Core ledger primitives. Added `LedgerConstants`, `Money` (strict two-decimal value type with API string parsing/formatting), `LedgerSignConventions` (D-052), `LineKey` (`account|date|amount|dir|ref|occurrence` canonical form + lowercase SHA-256), and `EntryBuilder` (balance checks, allowed kind/posting combinations, FX details) in `TrueTally.Core`. Tests added (`TrueTally.Core.Tests`, 43 passing): `MoneyTests`, `LedgerSignConventionsTests`, `LineKeyTests` (including occurrence index on identical rows), and `EntryBuilderTests`. Next for him: review and commit with `S1-04`.

- 2026-12-07: S1-02 LocalDB-only test base. Added `LocalDbGuard`, `TrueTallyDbContext` (`tt` schema), `TrueTallyDbContextFactory`, local tool manifest `dotnet-tools.json` (`dotnet-ef` `10.0.15`), and the `InitialEmpty` EF Core migration in `TrueTally.Data`. Added `LocalDbDatabaseFixture` and `LocalDbTestBase` in `TrueTally.Data.Tests` to create `tt_test_<guid>` on `(localdb)\MSSQLLocalDB`, apply migrations, guard every connection string, and drop the database on disposal. Tests added (24 passing): `LocalDbGuardTests` (rejects `.\TRUETALLY`, `localhost`, `127.0.0.1`, and invalid/non-LocalDB connection strings; accepts `(localdb)\...`) and `LocalDbMigrationRoundTripTests` (shared fixture migration check, empty migration down/up round-trip, and `sys.databases` create/drop lifecycle check). Next for him: review and commit the changes, and review the Proposed decisions in `docs/decisions.md` and seed categories in `docs/schema.md` before `S1-04`.
- 2026-12-07: S1-01 Scaffold the repository. Created `TrueTally.sln`, `global.json`, `Directory.Build.props`, `Directory.Packages.props` (central pinned packages), `.editorconfig`, `.gitignore`, the `src/`, `tools/` and `tests/` projects per architecture §2, and the `web/` workspace (Vite, React, TypeScript strict, Tailwind CSS, shadcn/ui, TanStack Query, React Router, openapi-fetch, openapi-typescript, Vitest, pinned in `package.json` and `package-lock.json` with `/api` proxy to `http://localhost:5080`). Fixed non-breaking spaces (`\u00A0`) in `docs/api/openapi.yaml` so YAML parsing succeeds, and recorded `D-023` (Shouldly, Proposed) in `docs/decisions.md`. Tests added: minimal React smoke test in `web/src/app/App.test.tsx`; .NET test projects compile and run cleanly with zero tests. Next for him: review and commit the scaffold, and review Proposed decision `D-023` alongside the existing Proposed decisions before S1-04.
- 2026-12-07: design session. Added decisions.md, schema.md, architecture.md, api/openapi.yaml, runbooks.md, implementation-plan.md and AGENTS.md.