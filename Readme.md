# TrueTally

### From statements to a ledger you can trust.

TrueTally is a **single-owner, local-first personal finance ledger for Windows**. It turns imported statements into validated, balanced entries, lets the owner classify transactions, and explains spending without hiding unlabelled money.

The long-term product adds investment valuations, deterministic financial monitors, and a rule-backed adviser. Those are later stages, not capabilities of the current build.

**One owner. One Windows machine. No bank connections. No live market feeds.**

[Architecture](docs/architecture.md) · [Decisions](docs/decisions.md) · [API contract](docs/api/openapi.yaml) · [Schema](docs/schema.md) · [Runbooks](docs/runbooks.md)

---

## Contents

- [What works today](#what-works-today)
- [System architecture](#system-architecture)
- [Project dependencies](#project-dependencies)
- [Statement-to-chart flow](#statement-to-chart-flow)
- [Data model and ledger invariants](#data-model-and-ledger-invariants)
- [Frontend and API map](#frontend-and-api-map)
- [Privacy and runtime boundaries](#privacy-and-runtime-boundaries)
- [Local development](#local-development)
- [Tests and quality gates](#tests-and-quality-gates)
- [Repository map](#repository-map)
- [Roadmap](#roadmap)
- [Documentation guide](#documentation-guide)

## What works today

The implemented path is **SBI PDF → import preview → balanced ledger → labels → spending charts**.

| Area | Current capabilities |
|---|---|
| Imports | Password-free SBI PDFs, coordinate-aware text parsing, multi-account sections including loan sections, balance checks, duplicate detection, preview, commit, and undo |
| Classification | Individual and bulk labels, category splits, need/want overrides, and atomic replacement of derived entries |
| Ledger | Balanced postings, opening balances, account management, and entry list/detail API endpoints |
| Analytics | Monthly spending, category breakdowns, spending trends, income base, cash share, and explicit unlabelled totals |
| Operations | Passphrase unlock, automatic idle lock, schema readiness checks, persistent jobs, encrypted backups, mirror status, and diagnostic bundle export |
| Development tools | Safe PDF structure reports, layout-preserving fixture scrubbing, and synthetic LocalDB seed data |

**Not yet implemented:** Axis statement parsing, automatic transfer matching, counterparty rules, manual-entry creation, month closing, investment/net-worth screens, CAS and INDmoney imports, LLM extraction, monitors, and the adviser. The Ledger and Months UI routes are placeholders.

For the latest acceptance status, see [progress.md](progress.md). A declared document type, database field, or OpenAPI operation does not by itself mean its workflow is implemented.

## System architecture

Production is a **modular monolith**, not a collection of microservices. One ASP.NET Core process serves the built React application, HTTP API, and in-process background workers. SQL Server Express stores the ledger and original documents.

```mermaid
flowchart TB
    Browser["Owner's browser"]
    subgraph Service["Production: dedicated Windows service account"]
        Web["Built React SPA"]
        Api["TrueTally.Api: ASP.NET Core host"]
        Jobs["TrueTally.Jobs: in-process JobRunner"]
        Importers["TrueTally.Importers: PDF reader and SBI parser"]
        Core["TrueTally.Core: pure ledger logic"]
        Data["TrueTally.Data: EF Core and SQL operations"]
        Security["TrueTally.Security: keys and encryption"]
        SQL[("SQL Server Express: ledger and original bytes")]
        LocalBackup["Local encrypted backups"]
    end
    Mirror["Secondary physical-disk mirror"]
    Offline["Manual external-drive copy"]

    Browser -->|"HTTP on loopback; unlock cookie"| Api
    Api -->|"serves static files"| Web
    Api -->|"registers handlers and workers"| Jobs
    Jobs -->|"dispatches parse_document to API handler"| Api
    Api -->|"extracts and validates statements"| Importers
    Importers --> Core
    Api -->|"derives balanced entries"| Core
    Api -->|"persists and queries"| Data
    Data --> SQL
    Api -->|"protects backup data"| Security
    Api -->|"backs up through Data and Security"| LocalBackup
    LocalBackup -->|"automatic encrypted mirror"| Mirror
    LocalBackup -.->|"owner copies encrypted files and recovery key"| Offline
```

### Technology choices

| Layer | Technology | Responsibility |
|---|---|---|
| Host | C# / ASP.NET Core / .NET 10 | API, static files, Windows service, task commands |
| UI | React, TypeScript, Vite, React Router | App shell, screens, navigation |
| Server state | TanStack Query, openapi-fetch | Typed requests, caching, refetching |
| Design | Tailwind CSS, shadcn/ui, Radix, Geist | App-owned components and shared visual tokens |
| Charts | Modular `@visx` packages | App-owned SVG spending visualizations |
| Persistence | EF Core SQL Server provider | Explicit mappings, migrations, transactions |
| Database | SQL Server Express; LocalDB for dev/tests | Exact decimals, constraints, ledger triggers |
| PDF extraction | PdfPig | Local text reading with word coordinates |
| Jobs | .NET `BackgroundService` and database job rows | Persistent status with in-process execution |
| Security | Windows DPAPI, AES-256-GCM | Key protection and backup encryption |
| Logging | Serilog compact JSON files | Structured, value-free operational events |
| Testing | xUnit, Shouldly, Vitest, Testing Library | Domain, database, API, and UI behavior |

Python + `casparser`, OpenAI via Microsoft.Extensions.AI, and Motion are **planned integrations**, not active runtime dependencies. ClosedXML is referenced by the importer project, but INDmoney readers are not implemented.

## Project dependencies

These are the current **project-reference edges**, not runtime network calls. An arrow means “references”; `TrueTally.Core` depends only on the .NET base class library.

```mermaid
flowchart LR
    Api["src/TrueTally.Api"]
    Data["src/TrueTally.Data"]
    Importers["src/TrueTally.Importers"]
    Jobs["src/TrueTally.Jobs"]
    Security["src/TrueTally.Security"]
    Llm["src/TrueTally.Llm: placeholder"]
    Core["src/TrueTally.Core"]
    Probe["tools/TrueTally.PdfProbe"]
    Scrubber["tools/TrueTally.Scrubber"]

    Api --> Core
    Api --> Data
    Api --> Importers
    Api --> Jobs
    Api --> Security
    Api --> Llm
    Data --> Core
    Importers --> Core
    Jobs --> Core
    Security --> Core
    Llm --> Core
    Probe --> Core
    Probe --> Importers
    Scrubber --> Core
    Scrubber --> Importers
```

### Component responsibilities and entry points

| Component | Key implementation | Boundary |
|---|---|---|
| API host | [Program.cs](src/TrueTally.Api/Program.cs), [TrueTallyApiHost.cs](src/TrueTally.Api/Hosting/TrueTallyApiHost.cs) | Composition root: dependency injection, middleware, endpoints, workers, static files |
| Import orchestration | [DocumentImportService.cs](src/TrueTally.Api/Documents/DocumentImportService.cs), [ParseDocumentJobHandler.cs](src/TrueTally.Api/Documents/ParseDocumentJobHandler.cs) | Coordinates upload, parsing, preview, backup, commit, and undo |
| Parser | [PdfWordReader.cs](src/TrueTally.Importers/PdfWordReader.cs), [SbiStatementParser.cs](src/TrueTally.Importers/SbiStatementParser.cs), [SbiNarrationSplitter.cs](src/TrueTally.Importers/SbiNarrationSplitter.cs) | Produces plain statement records; no database writes or LLM calls |
| Domain | [EntryBuilder.cs](src/TrueTally.Core/EntryBuilder.cs), [LineKey.cs](src/TrueTally.Core/LineKey.cs), [StatementLineDeriver.cs](src/TrueTally.Core/StatementLineDeriver.cs) | Identity, sign conventions, balanced entries, classification-derived postings |
| Persistence | [TrueTallyDbContext.cs](src/TrueTally.Data/TrueTallyDbContext.cs), [StatementImportDataOperations.cs](src/TrueTally.Data/Import/StatementImportDataOperations.cs), [Migrations](src/TrueTally.Data/Migrations/) | Database access, import transactions, guarded entry replacement, SQL invariants |
| Labels and analytics | [LineLabelService.cs](src/TrueTally.Api/Ledger/LineLabelService.cs), [SpendingAnalyticsService.cs](src/TrueTally.Api/Ledger/SpendingAnalyticsService.cs) | Re-derives labels atomically and computes chart-ready aggregates |
| Job execution | [JobRunner.cs](src/TrueTally.Jobs/JobRunner.cs), [EfJobStore.cs](src/TrueTally.Data/Jobs/EfJobStore.cs) | Domain job contracts live in Core; Data persists jobs; API supplies handlers |
| Backups | [BackupService.cs](src/TrueTally.Api/Backups/BackupService.cs), [BackupScheduler.cs](src/TrueTally.Api/Backups/BackupScheduler.cs), [SqlBackupOperations.cs](src/TrueTally.Data/Backups/SqlBackupOperations.cs) | API coordinates SQL backup, encryption, retention, and mirroring |
| Key protection | [DataKeyStore.cs](src/TrueTally.Security/DataKeyStore.cs), [AesGcmFileCipher.cs](src/TrueTally.Security/AesGcmFileCipher.cs), [KeyProtector.cs](src/TrueTally.Security/KeyProtector.cs) | DPAPI-protected backup key and encrypted recovery material |
| Future AI boundary | [TrueTally.Llm](src/TrueTally.Llm/) | Project scaffold only; no gateway implementation or active OpenAI calls |

## Statement-to-chart flow

```mermaid
flowchart TD
    Upload["ImportPage: upload unlocked SBI PDF"]
    Detect["DocumentTypeDetector: validate file"]
    Hash{"Known SHA-256?"}
    Existing["Return existing document; no duplicate parsing"]
    Refuse["Refuse upload; store nothing"]
    Store["Store metadata and original bytes; enqueue parse_document"]
    Worker["JobRunner -> ParseDocumentJobHandler"]
    Words["PdfWordReader -> WordDocument"]
    Parse["SbiStatementParser + SbiNarrationSplitter"]
    Check{"Running and closing balances valid?"}
    Reject["Rejected document: coded check and location"]
    Stage["Persist staged sections and lines"]
    Preview["Preview: account sections, new/existing rows, possible duplicates"]
    Backup["Owner commits: pre_import backup"]
    Commit["Transaction: source links, statement lines, periods, derived entries"]
    Labels["LinesPage -> LineLabelService: labels and splits"]
    Derive["StatementLineDeriver: replace derived entry atomically"]
    Analytics["SpendingAnalyticsService"]
    Chart["SpendingPage: monthly totals and trends"]

    Upload --> Hash
    Hash -->|"yes"| Existing
    Hash -->|"no"| Detect
    Detect -->|"accepted"| Store
    Detect -->|"encrypted or unsupported"| Refuse
    Store --> Worker --> Words --> Parse --> Check
    Check -->|"no"| Reject
    Check -->|"yes"| Stage --> Preview --> Backup --> Commit
    Commit --> Labels --> Derive --> Analytics --> Chart
    Commit --> Analytics
```

- **Parsing is local and deterministic.** SBI parsers consume coordinate-preserving word records, not page images or LLM output.
- **Preview is not posting.** Staged rows are kept separate until the owner confirms the import.
- **Two duplicate barriers:** SHA-256 identifies an already-seen file; stable line keys identify overlapping transactions across documents.
- **Re-import after undo is explicit:** re-uploading an undone document reuses its stored bytes and queues parsing again.
- **Commit protects the existing state:** a pre-import backup precedes the transaction that writes ledger data.
- **Undo removes the document's contribution:** shared lines remain while another source document references them; labels remain keyed for re-import.
- **Labels do not rewrite source facts:** changing classification replaces the derived entry in one audited transaction.

## Data model and ledger invariants

The database uses the `tt` schema. Its four layers separate evidence from interpretation:

| Layer | Main tables | Role |
|---|---|---|
| 1. Original evidence | `source_documents`, `source_document_contents` | File metadata, SHA-256, original bytes |
| Import staging | `staged_statement_sections`, `staged_statement_lines` | Parsed, validated preview data before posting |
| 2. Statement facts | `statement_lines`, `statement_line_sources`, `statement_periods` | Immutable transactions, document provenance, closing balances |
| 3. Owner interpretation | `labels`, `label_splits` | Labels, notes, and category allocation |
| 4. Derived ledger | `entries`, `postings` | Rebuildable accounting representation |
| Supporting data | `accounts`, `categories`, `jobs`, `settings`, `audit_log`, `backup_runs` | Reference data, operations, and traceability |

The following is a **simplified logical relationship diagram**; label-to-line association uses stable keys rather than a line-row foreign key. See the [schema](docs/schema.md) for complete constraints and stage-specific tables.

```mermaid
flowchart LR
    Documents["source_documents"] -->|"owns original bytes"| Contents["source_document_contents"]
    Documents -->|"parsed preview"| Staged["staged_statement_sections + staged_statement_lines"]
    Documents -->|"contributes provenance"| Sources["statement_line_sources"]
    Sources -->|"identifies shared facts"| Lines["statement_lines"]
    Documents -->|"records coverage"| Periods["statement_periods"]
    Accounts["accounts"] -->|"account identity"| Lines
    Labels["labels + label_splits"] -->|"account + line_key"| Lines
    Lines -->|"derived representation"| Entries["entries"]
    Entries -->|"contains"| Postings["postings"]
    Postings -->|"targets account or category"| Accounts
    Postings -->|"targets account or category"| Categories["categories"]
```

### Rules that make the numbers trustworthy

1. **Every posted entry sums to zero.** Core validates it; a SQL trigger rejects posting an unbalanced entry.
2. **Posted postings are not edited.** Derived entries are replaced as a whole under a guarded transaction with an audit record. Manual corrections are designed as reversing entries.
3. **Statement lines are immutable.** Labels and notes live separately from imported facts.
4. **Line identity excludes descriptions and running balances.** It uses account, posting date, amount, direction, reference, and occurrence index.
5. **Amounts stay exact.** INR is `decimal(18,2)` in SQL, `decimal` in C#, decimal strings on the API, and BigInt paise for frontend money arithmetic.
6. **Signs are consistent.** Positive postings increase assets or expenses; negative postings increase liabilities, income, or equity. Statement amounts are positive with separate `D`/`C` direction.
7. **Clearing accounts separate transit from spending.** Salary, card payments, and own-account transfers need not wait for the other document to arrive.
8. **Unlabelled money stays visible.** Analytics report its amount, share, and count rather than burying it in “Other.”

## Frontend and API map

[main.tsx](web/src/main.tsx) mounts [App.tsx](web/src/app/App.tsx). A session gate wraps the month context and app shell; TanStack Query manages server state. [client.ts](web/src/api/client.ts) uses generated [schema.d.ts](web/src/api/schema.d.ts) types from the [OpenAPI contract](docs/api/openapi.yaml).

| UI route | Screen | API area |
|---|---|---|
| Session gate | [UnlockScreen](web/src/features/auth/UnlockScreen.tsx) | `/api/session/*` |
| `/`, `/spending` | [SpendingPage](web/src/features/spending/SpendingPage.tsx) | `/api/analytics/spending`, `/api/analytics/spending/trend` |
| `/import` | [ImportPage](web/src/features/import/ImportPage.tsx) | `/api/documents`, document preview/commit/undo, `/api/jobs/*` |
| `/review`, `/lines` | [LinesPage](web/src/features/lines/LinesPage.tsx) | `/api/lines`, line labels, `/api/labels/bulk` |
| `/accounts` | [AccountsPage](web/src/features/accounts/AccountsPage.tsx) | `/api/accounts`, `/api/categories` |
| `/health` | [HealthPage](web/src/features/health/HealthPage.tsx) | `/api/health`, `/api/backups`, `/api/jobs`, `/api/diagnostics/bundle` |
| `/ledger`, `/months` | [StagePlaceholderPage](web/src/features/placeholders/StagePlaceholderPage.tsx) | Full workflows deferred; entry list/detail API already exists |

The [endpoint directory](src/TrueTally.Api/Endpoints/) groups routes by resource. API errors use `application/problem+json` with stable error codes. Sensitive check values can be displayed to the owner but are not logged.

**Contract-first workflow:** edit the OpenAPI contract, regenerate TypeScript types, then update the endpoint and its UI. [ContractPending.cs](tests/TrueTally.Api.Tests/Contract/ContractPending.cs) explicitly tracks declared operations that are not yet implemented.

## Privacy and runtime boundaries

### Development and production are separate worlds

| | Development | Production |
|---|---|---|
| Identity | Everyday Windows account | Dedicated `truetally-svc` account |
| Database | `(localdb)\MSSQLLocalDB`, synthetic data | SQL Server Express, real data |
| API | `http://127.0.0.1:5080` | Loopback port `7410`, owner access only |
| Frontend | Vite at `http://localhost:5173`, `/api` proxy | Built SPA served by the API |
| Unlock | Development-only passphrase `dev` | Owner-configured passphrase |
| Deployment | Build and test only | Owner-run installation and deployment |

- Kestrel binds to loopback; a Host-header filter accepts only `localhost` and `127.0.0.1`.
- The unlock cookie is HttpOnly and SameSite=Strict; the default inactivity timeout is 30 minutes.
- Every API response carries `Cache-Control: no-store`; the served SPA has a self-origin Content Security Policy.
- Production originals, logs, keys, database, and backups sit behind the service-account boundary. Original bytes are in the database, not a separate document store.
- Backups use AES-256-GCM; the data key is protected with service-account DPAPI. A recovery key and passphrase are required for recovery after reinstalling Windows or moving machines.
- Logs contain identifiers, counts, hashes, event codes, and check locations, never statement descriptions, amounts, passwords, or prompt text.
- Coding agents must not access production port `7410`, production data folders, real statements, or production SQL. They must not run deployment or restore scripts.

### Future external integrations

The current SBI workflow makes **no LLM calls**. Stage 4 plans a single gateway in [TrueTally.Llm](src/TrueTally.Llm/) for selected non-bank documents:

- Send pseudonymised text only, never PDFs or page images.
- Block residual identifiers with a pre-send scanner and request `store: false`.
- Enforce a local monthly cost cap and per-document size limit.
- Validate extracted JSON and financial checks before posting.
- Parse CAS locally through a Python bridge; bank statements remain code-only with no LLM fallback.

These are design requirements, not implemented safeguards for an active gateway. See [decisions D-038–D-043 and D-070–D-085](docs/decisions.md).

## Local development

### Prerequisites

- Windows with the .NET SDK pinned by [global.json](global.json).
- Node.js and npm compatible with the pinned dependencies in [web/package.json](web/package.json).
- SQL Server LocalDB installed and available as `(localdb)\MSSQLLocalDB`; use the same major engine version as production.

No Docker, Python, OpenAI key, or production service account is needed for the current development path.

Run these PowerShell commands from the repository root. Set **Development explicitly** so the application uses LocalDB and port `5080`, not production defaults.

```powershell
$env:ASPNETCORE_ENVIRONMENT = "Development"
$env:DOTNET_ENVIRONMENT = "Development"

dotnet restore
npm --prefix web ci

# Creates/migrates the development LocalDB database and seeds fake accounts/statements.
dotnet run --project .\src\TrueTally.Api -- --task seed-dev

# Start the development API.
dotnet run --project .\src\TrueTally.Api
```

In a second terminal:

```powershell
npm --prefix web run dev
```

Open `http://localhost:5173` and unlock with **`dev`**. The Vite proxy forwards `/api` calls to port `5080`.

Development configuration is in [appsettings.Development.json](src/TrueTally.Api/appsettings.Development.json). [LocalDbGuard](src/TrueTally.Data/LocalDbGuard.cs) rejects non-LocalDB connection strings in development/test paths. Seed data uses committed scrubbed fixtures and does not require real statements.

### Common commands

```powershell
dotnet build
dotnet test

npm --prefix web run typecheck
npm --prefix web test
npm --prefix web run build
npm --prefix web run gen:api
```

Production setup, migrations, backup recovery, and deployment are **owner-operated procedures** documented in the [runbooks](docs/runbooks.md). Production migrations are reviewed forward-only scripts applied manually after a full database backup; application startup does not automatically migrate production.

## Tests and quality gates

| Suite | What it protects |
|---|---|
| [TrueTally.Core.Tests](tests/TrueTally.Core.Tests/) | Money, signs, stable line keys, balanced entries, classification derivation |
| [TrueTally.Data.Tests](tests/TrueTally.Data.Tests/) | LocalDB constraints, ledger triggers, schema and migration round-trips |
| [TrueTally.Importers.Tests](tests/TrueTally.Importers.Tests/) | PDF reading, SBI parsing, narration splitting, scrubber and probe behavior |
| [TrueTally.Api.Tests](tests/TrueTally.Api.Tests/) | HTTP contracts, unlock, import/undo, labels, analytics, jobs, backups, schema guard |
| Frontend tests alongside [web/src](web/src/) | Session routing, account flows, import, labels, spending, health, exact money helpers |

Cross-cutting guards include [EgressGuardTests](tests/TrueTally.Api.Tests/Security/EgressGuardTests.cs), [LoggingAndLogScanTests](tests/TrueTally.Api.Tests/Logging/LoggingAndLogScanTests.cs), and [OpenApiContractTests](tests/TrueTally.Api.Tests/Contract/OpenApiContractTests.cs).

Database integration tests use isolated LocalDB databases. Parser fixtures are scrubbed word-layout JSON, not real financial documents. Dependency versions are pinned in [Directory.Packages.props](Directory.Packages.props) and [package-lock.json](web/package-lock.json); shared .NET build settings enforce nullable analysis and warnings as errors.

## Repository map

```text
truetally/
|-- Readme.md                     Product overview and architecture index
|-- AGENTS.md                     Coding-agent rules and production data wall
|-- product.md                    Product and interface direction
|-- progress.md                   Current implementation/acceptance status
|-- TrueTally.sln                 Backend, tools, and test solution
|-- Directory.Build.props         Shared .NET build rules
|-- Directory.Packages.props      Central pinned NuGet dependencies
|-- global.json                  .NET SDK selection
|-- docs/
|   |-- decisions.md              Authoritative product/technical decisions
|   |-- architecture.md           Detailed runtime and workflow design
|   |-- schema.md                 Tables, constraints, and planned additions
|   |-- api/openapi.yaml          API contract and type-generation input
|   |-- design-system.md          UI rules and token source
|   |-- implementation-plan.md    Stage tasks and acceptance criteria
|   |-- runbooks.md               Owner-operated install, backup, recovery
|   `-- design/                   Review history and visual references
|-- src/
|   |-- TrueTally.Api/            Composition root, endpoints, orchestration
|   |-- TrueTally.Core/           Pure domain logic and contracts
|   |-- TrueTally.Data/           EF Core, SQL operations, migrations
|   |-- TrueTally.Importers/      PDF words, SBI parser, narration parsing
|   |-- TrueTally.Jobs/           In-process persistent job runner
|   |-- TrueTally.Security/       Passphrase, DPAPI, backup/recovery crypto
|   `-- TrueTally.Llm/            Future gateway project scaffold
|-- web/
|   |-- src/api/                 Generated types and typed API client
|   |-- src/app/                 Session gate, routes, shell, month context
|   |-- src/features/            Accounts, auth, health, import, lines, spending
|   |-- src/lib/                 Money, date, download, and shared helpers
|   |-- src/ui/                  Reusable UI primitives
|   `-- src/styles/              Tokens and Tailwind integration
|-- tools/
|   |-- TrueTally.PdfProbe/       Value-free PDF structure inspection
|   `-- TrueTally.Scrubber/       Layout-preserving synthetic fixture creation
|-- tests/                       Core, Data, Importers, and API test projects
`-- scripts/
    |-- migrate.ps1              Generate reviewable migration SQL
    |-- deploy.ps1               Owner-only publish and service restart
    `-- restore-test.ps1         Owner-only recovery verification
```

### Reading this repository with GitDiagram

Use the **current project dependencies** and **statement-to-chart flow** above as the implemented graph:

- The root entry points are [Program.cs](src/TrueTally.Api/Program.cs) and [main.tsx](web/src/main.tsx).
- The backend composition root is [TrueTallyApiHost.cs](src/TrueTally.Api/Hosting/TrueTallyApiHost.cs); modules are libraries in one process, not separate deployed services.
- Frontend-to-backend edges go through [client.ts](web/src/api/client.ts) and the [OpenAPI contract](docs/api/openapi.yaml).
- Domain dependencies converge on [TrueTally.Core](src/TrueTally.Core/); SQL access belongs to [TrueTally.Data](src/TrueTally.Data/).
- Parsing and backup handlers are composed in the API and executed by the in-process job runner.
- Treat roadmap components, the LLM scaffold, pending contract operations, and later-stage schema descriptions as **planned nodes**, not active integrations.
- Use file paths and class names in the component table to connect the high-level diagram to source files.

## Roadmap

| Stage | Goal | State |
|---|---|---|
| 1. Foundations | Service, unlock, database invariants, backups, health, shell | Implemented; owner acceptance recorded |
| 2. Thin working path | SBI PDF to labels and a spending chart | Implementation complete; owner use/acceptance next |
| 3. Ledger complete | Rules, transfers, manual entries, coverage, month closing | Planned |
| 4. Other documents and net worth | Axis, CAS, INDmoney, selected LLM extraction, valuations | Planned |
| 5. Checkpoint | Close two consecutive months accurately and efficiently | Required before later features |
| 6. Design on real data | Refine screens and motion using actual workflows | Planned |
| 7. Monitors | Deterministic spending, savings, dues, and emergency-fund checks | Planned |
| 8. Adviser | Versioned rules, validated recommendations, lifecycle tracking | Planned |
| 9. Deferred items | Reconsider explicitly deferred capabilities | Deferred |

The checkpoint requires reconciled account balances, a monthly session of roughly 30 minutes or less, fewer than 10% unlabelled transactions, and no bug-driven corrections to past numbers from the second month.

Out of scope for the current product: multi-user accounts, live bank or market integrations, and dark mode. Phone access, notifications, OCR, email fetching, and other deferred capabilities are not part of v1.

## Documentation guide

| Document | Use it for |
|---|---|
| [decisions.md](docs/decisions.md) | Source of truth when documents disagree |
| [architecture.md](docs/architecture.md) | Detailed design, including explicitly future workflows |
| [schema.md](docs/schema.md) | Data definitions, invariants, and staged schema plans |
| [openapi.yaml](docs/api/openapi.yaml) | Request/response shapes and operation IDs |
| [design-system.md](docs/design-system.md) | Visual hierarchy, spacing, colors, charts, motion |
| [implementation-plan.md](docs/implementation-plan.md) | Task dependencies and definition of done |
| [progress.md](progress.md) | What is implemented, accepted, or awaiting owner action |
| [runbooks.md](docs/runbooks.md) | Safe production installation and operations |
| [AGENTS.md](AGENTS.md) | Contributor-agent constraints and safe development commands |

This README is an architectural index, not a replacement for the decisions or operational runbooks.