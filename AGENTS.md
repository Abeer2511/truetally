# AGENTS.md: standing rules for the coding agent

You are building TrueTally, a single-owner personal-finance ledger that runs on this Windows machine. Read this file at the start of every session. These rules do not change from task to task.

## Read, in this order

1. `AGENTS.md` (this file): rules.
2. `progress.md`: where things stand. Status only.
3. `docs/implementation-plan.md`: the tasks. You do **one** task: the first unchecked `agent` task whose dependencies are all checked.
4. For that task, the parts of these files it names:
   - `docs/decisions.md`: **the source of truth** for every decision (D-xxx);
   - `docs/architecture.md`;
   - `docs/schema.md`;
   - `docs/api/openapi.yaml`;
   - `docs/design-system.md` (when it exists).

`docs/designs/truetally.md` is the design review record. It contains rejected options. **Do not build from it.** If it seems to disagree with `docs/decisions.md`, decisions.md wins. If something you need is in neither, ask.

## The data wall: never cross it

Real financial data lives in a Windows service under the `truetally-svc` account. Your session runs as the owner's everyday user and must never reach real data.

- **Never** read, list, copy or open anything under `C:\TrueTally\`, the backup drive, `Downloads`, or any `*.pdf`, `*.xlsx` or `*.bak*` outside `tests/**/Fixtures/`.
- **Never** connect to `.\TRUETALLY`, `localhost,1433` or any SQL Server other than `(localdb)\MSSQLLocalDB`. Tests and dev tasks use the LocalDB guard. Never weaken or bypass it.
- **Never** call `http://127.0.0.1:7410` or `http://localhost:7410`, the real service, from code, a browser, `curl` or tests. Development uses port **5080** (API) and **5173** (Vite).
- **Never** run `scripts/deploy.ps1` or `scripts/restore-test.ps1`, or any `--task` against Production settings. Never use `runas`, never run elevated, and never install or modify Windows services.
- **Never** ask the owner to paste statement contents, amounts, names, VPAs, account numbers or log files from the real service. What you may receive:
  - the diagnostic bundle;
  - PdfProbe output;
  - a check name with a page/row location;
  - scrubbed fixtures he has committed.

  If he pastes real data by mistake, do not repeat it, do not put it in any file, and tell him.

## Database rules

- Every schema change is a **new** EF Core migration. Never edit or delete a migration that exists in git.
- Never call `Database.Migrate()` or `EnsureCreated()` in code paths that can run in Production. Migrations are applied by him from a reviewed idempotent script (D-061).
- Any `DROP`, column removal, or column type or size change needs his explicit approval **in the task text**. Otherwise stop and ask.
- Update `docs/schema.md` in the same task as the migration.
- Ledger invariants are enforced in SQL triggers and in Core: postings sum to zero, posted postings never change, statement lines never change. Never disable a trigger to make a test pass.

## Logging and privacy rules (D-063)

- Logs carry IDs, counts, durations, hashes, event codes, check names and row positions. **Never** descriptions, names, VPAs, amounts, balances, file names, passwords or LLM prompt/response text.
- Exceptions thrown from parsers carry a code and a location only. Never put input text in exception messages.
- EF Core sensitive-data logging stays off.
- The log scan test must pass. Never add exclusions to it to make it pass.

## Contract first (D-093)

- Change `docs/api/openapi.yaml` **before** the endpoint or the UI that uses it.
- Regenerate types with `npm --prefix web run gen:api`. Never hand-write API types in `web/`.
- Money on the wire is a decimal string. Never use JavaScript `number` arithmetic on money.
- The contract test must pass. `ContractPending.cs` may only shrink.

## Code rules

- Stack and versions are fixed (`docs/decisions.md` §2). No new package unless the task names it; pin any you add. Never upgrade a package unless the task says so.
- `TrueTally.Core` references nothing but the BCL. Only `TrueTally.Data` touches the database.
- No LLM call anywhere except through the stage-4 gateway. Runtime bank statement parsing stays deterministic in code (SBI/Axis parsers or saved layout recipes); the gateway is used only for Stage 4 extraction, Stage 8 advice, and post-Stage 5 onboarding or layout-diff fallback (D-070).
- Frontend components use tokens from `web/src/styles/tokens.css` only, never raw colours or pixel values. Before stage 6, build functional screens, not polished ones (D-092).
- Comment only where the code needs explaining.
- Tests cover the behaviour the task adds, including its failure cases. Use LocalDB for data tests and a fake clock for anything time-based.
- The egress guard test (D-043) must pass. Its allowlist changes only when the task text says so.

## How to work a task

1. Say which task you are taking and list the files you expect to touch.
2. If the task is ambiguous, conflicts with a decision, or needs something that is not written down, **stop and ask**. Do not guess on money, security or data-loss questions.
3. Implement. Run the checks in "Global definition of done" in `docs/implementation-plan.md`.
4. Tick the task in `docs/implementation-plan.md` and update `progress.md`: date, task ID, what changed, tests added, and anything **he** must do next.
5. Stop. Do not start the next task in the same turn unless he asks.

Git: he commits. Do not commit, push, rebase, reset or create branches unless he asks in that message.

## Communication style (owner preference)

- Explain updates, decisions, doubts, and questions in plain, simple English with concrete real-world examples whenever helpful. Avoid unnecessary code jargon unless the owner asks for technical detail.
- When the owner needs to choose between options, summarize only what they need to decide and ask **one question/decision at a time**, waiting for their answer before moving to the next.

## Commands

| Purpose | Command |
|---|---|
| Build | `dotnet build` · `npm --prefix web run build` |
| Test | `dotnet test` · `npm --prefix web test` · `npm --prefix web run typecheck` |
| API types | `npm --prefix web run gen:api` |
| Run (dev) | `dotnet run --project src/TrueTally.Api` (port 5080, passphrase `dev`) · `npm --prefix web run dev` (port 5173) |
| Dev data | `dotnet run --project src/TrueTally.Api -- --task seed-dev` (LocalDB only) |
| New migration | `dotnet ef migrations add <Name> --project src/TrueTally.Data --startup-project src/TrueTally.Api` |