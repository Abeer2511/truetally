# Progress

Status only. Decisions live in `docs/decisions.md`; tasks live in `docs/implementation-plan.md`.

## Current

- **Stage:** Stage 1 (Foundations) in progress; S1-01 complete.
- **Next agent task:** S1-02 LocalDB-only test base.
- **Blocked:** S1-18 and S2-11 wait for DS-01 (`docs/design-system.md`).

## Open checks (him)

| Check | Needed by | Result |
|---|---|---|
| Windows edition (Home or Pro) and disk encryption state (runbooks §1) | S1-16 | — |
| SQL Server Express and LocalDB major versions match (runbooks §1, D-014) | S1-16 | — |
| PdfPig opens SBI's encrypted PDF (runbooks §13.1) | S2-02 | — |
| Browser download into the write-only inbox works (runbooks §12) | S3-12 | — |
| Disaster recovery drill on a spare user or VM (runbooks §15) | before stage 5 | — |
| Review the Proposed decisions in `docs/decisions.md` and the seed categories in `docs/schema.md` | S1-04 | — |

## Log

Newest first. One entry per finished task: date, task ID, what changed, tests added, anything he must do.

- 2026-12-07: S1-01 Scaffold the repository. Created `TrueTally.sln`, `global.json`, `Directory.Build.props`, `Directory.Packages.props` (central pinned packages), `.editorconfig`, `.gitignore`, the `src/`, `tools/` and `tests/` projects per architecture §2, and the `web/` workspace (Vite, React, TypeScript strict, Tailwind CSS, shadcn/ui, TanStack Query, React Router, openapi-fetch, openapi-typescript, Vitest, pinned in `package.json` and `package-lock.json` with `/api` proxy to `http://localhost:5080`). Fixed non-breaking spaces (`\u00A0`) in `docs/api/openapi.yaml` so YAML parsing succeeds, and recorded `D-023` (Shouldly, Proposed) in `docs/decisions.md`. Tests added: minimal React smoke test in `web/src/app/App.test.tsx`; .NET test projects compile and run cleanly with zero tests. Next for him: review and commit the scaffold, and review Proposed decision `D-023` alongside the existing Proposed decisions before S1-04.
- 2026-12-07: design session. Added decisions.md, schema.md, architecture.md, api/openapi.yaml, runbooks.md, implementation-plan.md and AGENTS.md.