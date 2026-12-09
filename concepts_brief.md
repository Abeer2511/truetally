# Bank-Agnostic PDF Statement Ingestion

* **Author:** Abeer2511
* **Date:** 2026-12-09 (Owner decisions resolved: 2026-12-10)

> **Reviewer Status (`Mode: BRAINSTORM` -> Owner Decisions Resolved):** Reviewed directly in parallel across all 7 Goldfish lenses (`egm-structural`, `egm-comprehension`, `egm-zoom-out`, `egm-implementation-readiness`, `egm-inventive-catalyst`, `egm-design`, `egm-codebase-details`) after `egm-synthesizer` reported that subagent nesting is unsupported in this harness. On **2026-12-10**, the owner resolved the open design choices and updated `docs/decisions.md` (`D-002`, `D-038`, `D-070`, `D-073`, `D-084`, `D-090`), `AGENTS.md`, `docs/architecture.md`, `docs/schema.md`, and `docs/implementation-plan.md`. No code files were changed.

---

## Overview

This concept defines how TrueTally could support onboarding text-layer bank statement PDFs from additional Indian banks (beyond SBI and Stage 3's Axis) without writing custom C# parser code for every bank layout, while preserving deterministic accounting checks (`D-052`–`D-056`, `D-078`), privacy (`D-002`, `D-038`, `D-063`), and single-owner boundaries (`D-001`).

**Anchored Concept Summary:**
- **Format boundary:** Text-layer bank PDFs only. No OCR and no `.csv`/`.xlsx` bank statement imports (refused cleanly as unsupported on bank routes). Multi-user / family tenancy remains out of scope (`D-001`).
- **Timing:** Deferred until after the Stage 5 two-month closed checkpoint (`D-091`); Stage 3 (`S3-03` Axis parser) and Stage 4 (`LlmGateway`, `D-072`–`D-075`) proceed unchanged.
- **Pipeline split:** Two testable stages in `TrueTally.Importers`—`Reading` (`PdfWordReader` -> `WordDocument` geometry/grid) and `Interpreting` (a deterministic C# interpreter running a bounded, non-executable JSON layout spec: `table`, `rows`, `amounts`, `formats`, `sortOrder`, `sections`, using `RegexOptions.NonBacktracking` with timeouts and size caps).
- **Onboarding & privacy:** An in-app local column-mapping wizard is the primary path to create or edit a layout spec. Once Stage 4 exists, an optional `LlmGateway` assist may propose draft mappings from shape-only structural payloads (`KnownHeaderKeywords` + fixed payment terms + structural tokens, `D-038`-scanned), inside `D-084`'s shared `$2/month` cap.
- **Checks & lifecycle:** Keyed by bank/issuer plus normalized layout fingerprint. Requires running balance verification when present, otherwise `opening + credits - debits == closing` plus user confirmation of debit/credit sample rows, period containment, monotonic dates per `sortOrder`, and explicit `DD/MM` vs `MM/DD` confirmation if all sample dates fall on days `1–12`. Starts `provisional`, promotes to `confirmed` on multi-statement validation, rejects layout drift cleanly with explicit versioned `Re-onboard`, and retains hand-written C# parsers as the escape hatch (`D-070` amended).

The 7-lens Goldfish stress test confirmed that the core separation (JSON config + deterministic interpreter instead of LLM-generated C# or runtime LLM row extraction) aligns with TrueTally's safety model, **but uncovered several architectural, decision, schema, and YAGNI conflicts** that must be resolved before drafting a formal RFC or task plan.

---

## Analysis

### 1. Decision-Hierarchy & Governance Conflicts

| Decision / Doc | Current Rule | Concept Conflict | Required Resolution |
|---|---|---|---|
| **D-070** (`docs/decisions.md:108`) | *"PDF only, text layer, no OCR... No LLM... There is no LLM fallback. One parser per bank, no shared column map."* | Introduces both a bounded shared column-map interpreter and optional Stage 4 LLM pre-fill. | Amend `D-070`: separate **runtime parsing** (code-only C# parsers or bounded JSON interpreter; zero LLM at parse or retry time) from **one-time onboarding setup** (manual wizard primary, optional shape-only pre-fill). |
| **D-073 / D-016** (`decisions.md:38,111`, `schema.md:439`) | `D-073`: *"At most one retry, only for invalid JSON, on the same model."* `D-016`: *"LLM jobs are never retried automatically."* `llm_calls.attempt`: `1 or 2`. | Hypothesis proposes *"max 3 retries"* sending failing check name + row shape back to LLM. | Either drop semantic auto-retries (keep `D-073`'s max 1 JSON-repair retry + explicit user-clicked re-suggest in UI, capped cleanly) or amend `D-073` & `llm_calls` schema with an onboarding-specific exception. |
| **D-078** (`decisions.md:116`, `schema.md:166,184`) | Records `parser_name` (`varchar(60)`) + `parser_version` (`varchar(20)`) per line/doc. | `template_id` + version + fingerprint hash (`64` hex chars) + `Re-onboard` provenance do not fit `parser_name`, and `statement_lines` are immutable (`trg_statement_lines_immutable`). | Define compact provenance tokens (e.g. `tpl:<slug>` / `vN`), immutable template table rows (`bank_layout_specs`), and explicit `Re-onboard` rules when committed `LineKey`s could shift. |
| **D-084** (`decisions.md:126`) | Single `$2/month` OpenAI cap across all purposes; hard stop at 100%, never auto-override. | Onboarding calls share budget with Stage 4 (cards, payslips, Form 16, EPF, PPF) and Stage 8 adviser; mid-flow `refused_cap` could block bank onboarding. | Guarantee 100% lossless manual-wizard completion (and local deterministic heuristic pre-fill) on `refused_cap`, `refused_size`, `blocked_scanner`, or offline use. |
| **D-090 / D-006 / D-092** (`implementation-plan.md:371-387`) | **Stage 9** holds Deferred `D-006` items *after* Stage 6–8, built only when real need is logged in `progress.md`. Stage 6 (`D-092`) adds visual polish. | Naming this *"Post-Stage 5 checkpoint (Stage 9)"* conflicts between pre-Stage 6 unpolished UI vs post-Stage 8 Stage 9 after `progress.md` evidence. | Pick one explicit schedule slot and record upstream hard dependencies (`S3-03`, Stage 4 `LlmGateway` + `llm_calls`, Stage 5 `D-091`). |

---

### 2. YAGNI & Complexity Challenge (`egm-zoom-out` vs `egm-inventive-catalyst`)

- **YAGNI risk (`egm-zoom-out`):** A single owner (`D-001`) rarely holds accounts at enough banks to justify maintaining a general-purpose declarative layout engine, onboarding wizard, versioned spec state machine, and optional LLM pre-fill workflow—especially once SBI (`S2-05`) and Axis (`S3-03`) are already hand-written in C# and `TrueTally.PdfProbe` + `TrueTally.Scrubber` already exist. Hand-writing a ~250-line C# parser per rare 3rd bank (sharing `PdfWordReader` and `FinalizeSection` math checks) has far lower surface area than maintaining four parser/equivalence/wizard paths. Stage 9 also gates deferred features on pain documented in `progress.md`.
- **Two-part middle path (`egm-inventive-catalyst`):**
  1. **Cut LLM pre-fill complexity where deterministic math already works:** Local code can solve candidate `(Cr, Dr, Bal, SortOrder, Polarity)` permutations across numeric columns using `B[i] == B[i-1] ± (Cr[i] - Dr[i])`, locate opening/closing/total anchors by matching solved decimals, tag inter-page headers/footers by `(x, y)` repetition across pages, and infer date formats in `<50ms` at `$0.00` cost. This pre-fills ~90% of a wizard screen offline without sending any payload to OpenAI.
  2. **Drop SBI/Axis full equivalence as a spec requirement (or split engine complexity cleanly):** See Section 4 below.

---

### 3. Codebase, Database & Upload Route Blockers (`egm-implementation-readiness`, `egm-codebase-details`, `egm-design`)

1. **Closed `CHECK` Constraints & Hardcoded SBI Filtering:**
   - `tt.accounts.institution` (`CK_accounts_institution` in `Stage1ModelConfiguration.cs:40`, `Institutions.All` in `LedgerConstants.cs:24-40`, `openapi.yaml:1048-1050`) rejects any institution outside 9 fixed values (`sbi`, `axis`, `sbi_card`, `icici`, `indmoney`, `cdsl`, `epfo`, `ppf_bank`, `self`).
   - `tt.source_documents.doc_type` (`CK_source_documents_doc_type`, `DocTypes.All`, 14 values) similarly closes allowed document types.
   - `DocumentImportService` (`lines 226-245`, `1189-1204`) filters exclusively for `DocTypes.SbiStatement` and `Institutions.Sbi`, and `DiagnosticsEndpoints.cs:76-79` hardcodes `sbi_statement`.
   - *Design choice needed:* Add a generic `custom_bank` / `other_bank` institution (or relax `CK_accounts_institution` with explicit migration task approval per `AGENTS.md` / `D-061`), and route templated statements under one shared `doc_type` (e.g. `custom_bank_statement`) linked to versioned `(template_id, version)` metadata.

2. **Shared `POST /api/documents` Upload Route vs Stage 4 `.xlsx` (`INDmoney`) & `.xls` Magic-Byte Bug:**
   - The unified drop zone (`POST /api/documents`) must continue accepting Stage 4 INDmoney `.xlsx` workbooks (`D-075`). Refusing `.xlsx`/`.csv` globally in `DocumentTypeDetector.InspectForUpload` would break Stage 4. Bank PDF-only refusal must apply only when uploading into bank-statement onboarding or when a non-INDmoney `.xlsx`/`.csv`/`.xls` arrives.
   - `DocumentTypeDetector.InspectForUpload` (`DocumentTypeDetector.cs:30-33`) currently classifies any file with OLE/CFB magic bytes (`D0 CF 11 E0 A1 B1 1A E1`) as `password_protected`. Legacy binary `.xls` spreadsheets share those exact magic bytes and must instead return `unsupported` (not `password_protected`).
   - `openapi.yaml:1266` uses `"unsupported"` on `UploadResult.outcome`; introducing `"unsupported_format"` on `Problem.code` or onboarding routes needs explicit alignment.

3. **SHA-256 Lockout Blocking Re-Parse After Onboarding:**
   - `DocumentImportService.UploadDocumentsAsync` (`lines 82-131`) only re-queues `Undone` documents on matching `sha256`. A PDF rejected as `unknown_layout` (`Status == Rejected`) gets blocked as `"duplicate_file"` if re-uploaded after the user completes the wizard. Onboarding must work against the stored bytes in `source_document_contents` (or allow explicit re-parse of `Rejected` documents).

4. **`PdfWordReader` Empty-Page Rejection (`PdfWordReader.cs:55-68`):**
   - Today `PdfWordReader.Read` throws `no_text_layer` if **any** single page has 0 words, whereas `SbiStatementParser`, `PdfProbeAnalyzer`, and `StatementScrubber` tolerate individual blank/image pages as long as the document has text pages. A blank trailing page or promotional cover page will falsely reject a valid bank statement unless empty-page handling is relaxed (or explicitly flagged when non-blank gaps break balance continuity).

5. **`StatementModels.cs` Nullability & Liability Sign Bug:**
   - `ParsedStatementLine.RunningBalance` is non-nullable `Money` (`StatementModels.cs:20`), even though `staged_statement_lines`, `statement_lines`, and `LineDto` all allow `null`. Statements with only opening/closing + debit/credit totals require changing `RunningBalance` to `Money?` and updating `DocumentImportService` + `ImportPreview.checks`.
   - `DocumentImportService` (`lines 306-307, 940-941`) currently stores unsigned printed balances in `statement_periods`, while `SeedDevTask` (`lines 507-508`) stores `SignedOpeningBalance` / `SignedClosingBalance`. Liability accounts (loans, OD, cards) need consistent `D-052` sign alignment with `CloseChecklist`.

---

### 4. Technical Boundaries: `Reading`, `Interpreting`, SBI/Axis Equivalence & Narration Splitting

- **Why naive `"header directly above first date row"` and flat `Reading -> cells` fail on SBI and Axis:**
  - **SBI (`SbiStatementParser.cs`):** Multi-section summary (`SAVING ACCOUNT`, empty tables, `DL/TL` loan polarity flip); mangled opening line `"on DD-MM-YY:"` between header and first date row without `"Opening Balance"` words; line 1 of narration rendered `~3.2pt` *above* the date baseline (`AttachNarrations` up/down thresholds); slash-aware continuation joining; asymmetric header padding (`24–40pt`) for wide right-aligned balances; coordinate- and phrase-based footer cutoffs.
  - **Axis (`S3-03`):** Places an in-table `OPENING BALANCE` row directly above the first transaction row and wraps `Particulars`.
  - **Boundary requirement:** `Reading` must preserve geometric coordinates, line bands, inter-page repeating chrome tags, and Voronoi/header column midpoints (`WordDocument` -> geometric bands/candidate grid, refactoring `PdfProbeAnalyzer` off PdfPig `Word` onto `WordDocument`), **not** discard Y-geometry before `Interpreting` applies continuation and anchor rules. Even with bounded enum modes (`continuationMode`, `narrationJoinMode`, `polarityMode`), forcing full bit-for-bit SBI+Axis equivalence onto a JSON spec risks bloating the spec into a brittle DSL—especially since `D-070` already keeps SBI and Axis hand-written.

- **Missing `D-071` Narration Splitting -> Breaks `D-054` `LineKey`, `S3-05` & `S3-06`:**
  - `LineKey.Compute` (`LineKey.cs:46`) includes `reference` and `occurrence`. Today `SbiNarrationSplitter` extracts `Reference`, `Channel`, `UpiKind`, `CounterpartyName`, `CounterpartyVpa`, and `CounterpartyBank` for auto-rules (`Stage1Seeds`), unknown-payee grouping (`S3-05`), and UPI-ref transfer matching (`S3-06`).
  - The hypothesis specifies no narration/reference rules in the JSON spec. Without shared generic channel/reference extraction (e.g., deterministic C# UPI/NEFT/IMPS/RTGS/ACH extractors + optional table `Ref No` column fallback), new banks fall back to `channel = other` with broken transfer matching—and cannot match SBI/Axis `LineKey` equivalence tests.

- **Math Symmetry, `sortOrder`, Date Ambiguity & Regex Safety:**
  - **Swapped Debit/Credit + Inverted Polarity:** Both `running_balance` and `opening + credits - debits == closing` still balance mathematically if Debit/Credit columns are swapped *and* asset/liability polarity is inverted. Onboarding confirmation on concrete non-zero sample rows (and `opening + credits - debits == closing` alongside running balance whenever available, refusing statements with neither) is mandatory.
  - **`Dr/Cr` suffix vs loan polarity:** Per-row `Dr/Cr` suffixes on checking/OD running balances indicate signed positive/negative balances (able to cross zero), distinct from debt-positive loan sections (`DL/TL`).
  - **`sortOrder: descending`:** Visual multi-line continuation lines must attach top-to-bottom *before* reversing intra-section row order bottom-to-top, and chronological ordering must happen *before* computing `D-054` `occurrence` so same-day lines balance cleanly and keep stable keys.
  - **Date ambiguity:** When every date in an onboarding PDF has `day <= 12`, both `DD/MM` and `MM/DD` parse cleanly; the wizard must require explicit confirmation and runtime imports must fail with a coded error if future dates violate the chosen period/order.
  - **`RegexOptions.NonBacktracking`:** Throws `NotSupportedException` on lookarounds (`(?=...)`, used in existing `SbiNarrationSplitter`) and backreferences; template validation must reject unsupported patterns cleanly and enforce size/timeout limits.

---

### 5. Onboarding UX, Lifecycle (`provisional` -> `confirmed`, `Re-onboard`) & Privacy (`D-038`, `D-063`)

- **"Offline wizard" ambiguity & sync latency:** Replace "offline" with **"in-app local wizard (runs in `TrueTally.Api` with zero outbound network calls by default; optional `LlmGateway` button when Stage 4 exists)"**—a CLI tool outside `truetally-svc` cannot access the `LlmGateway`, OpenAI key (`D-034`), or `$2` `llm_calls` database (`D-084`). Interactive column mapping also requires a fast synchronous preview endpoint rather than 2-second `JobRunner` polling, rendering reconstructed cell grids (since page images are never sent externally and PDF raw text stays local).
- **Layout fingerprint & upload chicken-and-egg:** Hashing raw `X/Y` bounds breaks on minor PDF print scaling, while hashing generic header words (`Date | Particulars | Debit | Credit | Balance`) alone collides across banks. Keying needs `(Account/Issuer Scope + Page Bank Signature Anchor + Normalized Header Column Topology & Width Quantiles)`, plus handling ambiguous matches cleanly in upload/preview.
- **Ambiguous `provisional` vs ledger immutability (`trg_statement_lines_immutable`, `D-081`):**
  - Clarify whether `provisional` lives on the **template** (`draft -> provisional -> confirmed -> superseded`, distinct from `source_documents.status`) and whether statements imported under a `provisional` template commit to `statement_lines` (usable immediately, but flagging `CloseChecklist` until 2+ statements and continuity checks confirm) or require explicit user warning/undo on `Re-onboard` if `LineKey`-affecting fields (`posting_date`, `sortOrder`, `reference`) change.
  - `Re-onboard` must create an **immutable new version (`v2`)**, keeping `v1` active for historical exports (`D-078`).
- **Privacy & diagnostics traps:**
  - **Retry leak (`StatementParseException`):** `FormatRejectDetail()` includes real monetary `Expected` and `Found` amounts (`SbiStatementParser.cs:356–357`), which `D-038`'s scanner does **not** filter. Any retry prompt sent to `LlmGateway` must strip numeric balances and pass only `(checkCode, page, row, rowShapes)`. Avoid colon/comma regressions against `RejectDetailRegex`.
  - **Shape tokens vs `D-038` scanner:** Use symbolic shape tags (`<DATE_DMY>`, `<AMT>`, `<NUM12>`, `<ALPHA5>`), never dummy digits like `9999999999` or `AAAAA9999A` that trip PAN/phone/account scanner rules; add `LogScan.VpaRegex` explicitly to `TrueTally.Llm`'s pre-send scanner; expand `PdfProbeAnalyzer.KnownHeaderKeywords` cautiously (fixed in code only).
  - **Scrubber (`D-077`) & Telemetry (`D-063`, `D-064`):** `TrueTally.Scrubber` currently supports only `ScrubBank.Sbi | Axis`; `LogEvents` and `DiagnosticsEndpoints` lack two-stage parse telemetry and hex-prefixed template fingerprints (`fp_<hex>` to avoid `LogScan`'s `\b\d{9,18}\b` violation).

---

## Goals vs. Non-Goals

* **In-Scope Goals:**
  - Onboard text-layer PDF statements from additional Indian banks post-Stage 5 without per-bank C# releases for standard tabular layouts.
  - Keep all runtime statement parsing strictly deterministic in C# (`PdfWordReader` -> geometric `Reading` -> bounded JSON `Interpreting` + shared math/balance verification), preserving hand-written parsers (`SBI`, `Axis`, C# escape hatch).
  - Make the in-app manual wizard (assisted locally by `PdfProbeAnalyzer`/math heuristics) 100% self-sufficient without requiring LLM availability, quota, or internet access.
  - Preserve strict privacy (`D-002`, `D-038`, `D-063`, `D-043`) and double-entry/immutability invariants (`D-052`–`D-056`, `D-078`).

* **Out-of-Scope Non-Goals:**
  - Scanned/image-only PDFs or OCR (`D-006`, Stage 9 separate trigger).
  - `.csv`, `.xls`, or `.xlsx` bank statement imports (refused cleanly without breaking Stage 4 INDmoney `.xlsx`).
  - Non-bank Stage 4 documents (`axis_card`, `sbi_card`, `icici_card`, `cdsl_cas`, `payslip`, `form16`, `epf_passbook`, `ppf_statement`, `indmoney_*` covered by `D-072`–`D-075`).
  - Runtime LLM extraction, LLM-generated C# code, or silent automatic re-onboarding on failure.
  - Multi-user accounts, family sharing, or cloud/community template registries (`D-001`, `D-002`).

---

## Alternatives Weighed

1. **Status Quo + Hand-Written C# Parser per New Bank (`D-070` as written):** Zero new abstractions or wizard UI; uses `PdfProbe` + `Scrubber` + coding agent when a rare 3rd bank appears (`egm-zoom-out`'s preferred default unless recurring multi-bank churn is logged in `progress.md`).
   * *Trade-off:* Lowest complexity and zero `D-070`/`D-073` churn, but forces developer sessions for every new bank account or minor layout change.
2. **Local Geometric + Arithmetic Spec Wizard (No LLM Pre-Fill):** Unifies `PdfProbeAnalyzer` onto `WordDocument`, uses local balance-equation permutations + X-cluster detection to pre-fill the wizard offline in `<50ms`, and runs a bounded JSON interpreter (`egm-inventive-catalyst` & `egm-zoom-out` compromise).
   * *Trade-off:* Eliminates OpenAI calls, `$2` cap contention, shape-whitelist risks, `D-073` retry conflicts, and `D-043`/`TrueTally.Llm` wiring on bank routes—requiring only manual tweaks for ambiguous columns.
3. **Full Proposal (Bounded JSON Spec + Offline Wizard + Stage 4 LLM Shape Pre-Fill + Full SBI/Axis Equivalence):** Adds shape-only `LlmGateway` pre-fill inside `D-084`, up to 3 attempts, and bit-for-bit SBI/Axis spec parity tests.
   * *Trade-off:* Highest UX automation for complex first-time headers, but hits all governance contradictions (`D-070`, `D-073`, `D-016`), DSL creep risk from SBI/Axis multi-section/Y-offset quirks, and extra security/UI surface area.

---

## Resolved Owner Decisions (2026-12-10)

The owner resolved all four open choices and updated the governing docs (`docs/decisions.md`, `AGENTS.md`, `docs/architecture.md`, `docs/schema.md`, `docs/implementation-plan.md`) as follows:

1. **Schedule Slot (`D-090` — Stage 5B):** Scheduled immediately after the Stage 5 two-month checkpoint (`D-091`), before Stage 6 design polish and Stage 9 deferred items.
2. **Local-First + Private OpenAI Org Fallback & Rule Changes (`D-002`, `D-038`, `D-070`, `D-073`, `D-084`):**
   - **Local first → LLM fallback:** Run local geometry + arithmetic heuristics first; fall back to the owner's private paid OpenAI org API (`LlmGateway`, `store: false`) both when onboarding a new bank layout and when an already-onboarded bank/parser breaks due to slight layout drift—proposing a recipe update in the UI or giving a safe, non-sensitive structural diff summary the owner can share with the Antigravity coding agent.
   - **Remove hard `$2/month` cap & strict redaction blocker:** Because TrueTally is single-owner using private paid OpenAI org credits (not used for training), `D-084` keeps cost logging/soft warnings with **no hard monthly block**, and `D-038` removes mandatory pseudonymisation and the pre-send blocking scanner (`blocked_scanner`).
3. **Equivalence Target:** Keep SBI (`S2-05`) and Axis (`S3-03`) as custom hand-written C# parsers; use the bounded JSON layout recipe + wizard/LLM fallback for additional banks (plus LLM layout-diff explanation if SBI or Axis ever changes slightly).
4. **Provisional Lifecycle, Custom Banks & Narration (`D-054`, `D-061`, `D-081`):**
   - Brand-new `provisional` bank recipes import transactions **immediately** into the ledger so Month 1 can be labeled and closed normally, promoting to `confirmed` once a second statement validates month-to-month continuity.
   - Open `accounts.institution` to support custom bank names and share generic C# UPI/NEFT/IMPS narration splitters so cross-bank transfer matching (`S3-06`) works automatically.
