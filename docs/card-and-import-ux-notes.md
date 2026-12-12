# Credit Card Rules, Current Import Behavior & UX Discussion Notes

**Purpose:** Document how TrueTally currently handles credit cards and imports (as of Stage 4 `S4-11`), and capture the owner's UX concerns to discuss with the reviewer before deciding whether to change `docs/decisions.md`.

> Status: Discussion note only. Current source of truth remains [decisions.md](decisions.md).

---

## 1. How TrueTally handles credit cards today

### A. Cards are stored as liability "accounts" with negative balances (`D-052`)
- On the **Accounts** page, a credit card is created as an account with `Type = Credit card`.
- Internally and in the UI balance field, money **owed** on a card is **negative**, and an **overpaid** credit balance is **positive**:
  - You owe **₹3,729.52** → balance is **`-3729.52`**.
  - You overpaid by **₹63.45** (`63.45 Cr`) → balance is **`+63.45`**.
- Statement lines themselves are stored as positive amounts with a direction flag:
  - `D` (debit — purchase, fee, GST, interest, cash advance): decreases the account balance (makes you owe more, e.g., `-500.00`).
  - `C` (credit — payment, refund, reversal, cashback credit): increases the account balance (reduces what you owe, e.g., `+500.00`).

### B. Opening balance & opening date rules
When you first add a credit card account:
- **Opening balance:** Enter the **negative** of the earliest statement's `Previous Balance` if it is marked `Dr` (owed), positive if `Cr` (overpaid), or `0.00` if zero.
  - *Example:* If your earliest statement shows `Previous Balance: 4,608.97 Dr`, enter **`-4608.97`**.
- **Opening date:** Enter **the day before** the earliest imported statement's `Statement Period` start date.
  - *Example:* If the first statement covers `12 Sep 2026 – 10 Oct 2026`, enter **`2026-09-11`**.
- **Why `openingDate` matters (`MonthCoverageService.cs`):**
  1. The opening balance entry is posted on that date, so it sits in the ledger right before your first imported card transaction.
  2. Coverage checks and the **Close checklist** include the card for every month where `openingDate <= monthEnd`. Setting it earlier creates missing-statement gaps for months you never plan to import.

### C. Billing cycles vs calendar months (`D-081`)
- Bank savings statements usually end on the last day of the calendar month (e.g., `31 Oct`).
- Credit card billing cycles usually end mid-month (e.g., `10 Oct`).
- Today, a month's **Close checklist** checks:
  - `coveredTo >= monthEnd` (so for October, a card billed on `10 Oct` is only considered covered once the `11 Oct – 10 Nov` statement is imported).
  - `balancesMatch` currently compares `ledgerBalance` against `statementClosing` **only when `period.PeriodEnd == monthEnd`**. For a card ending on the `10th`, `balancesMatch` stays blank (`null`) in the monthly checklist even when the card's own balance matches its statement.

### D. Card closing balance sign comparison (`MonthCoverageService.cs`)
- Extracted card statements store `openingBalance` / `closingBalance` as:
  - **positive** when `Dr` owed (e.g., `3729.52`);
  - **negative** when `Cr` overpaid (e.g., `-63.45`).
- `MonthCoverageService` negates `closingPeriod.ClosingBalance` for `CreditCard` accounts when checking against `ledgerBalance` (so `3729.52` checks against `-3729.52`, and `-63.45` checks against `+63.45`).

### E. Card account auto-matching rules (`DocumentImportService.cs`)
- After parsing/extraction, TrueTally tries to match the statement to an existing account using:
  1. **Institution** (`axis` for Axis cards, `sbi_card` or `sbi` for SBI Card, `icici` for ICICI Card),
  2. **Account kind** (`credit_card`), and
  3. **Last 4 digits** (`maskedIdentifier`).
- **Real-world friction found in fixtures:**
  - **Axis My Zone / Axis Flipkart** print `XXXX******1234` (4 digits visible → auto-matches).
  - **ICICI Amazon Pay** prints `XXXX XXXXXXXX 1234` (4 digits visible → auto-matches).
  - **SBI Pulse** prints `XXXX XXXX XXXX XX32` (**only 2 digits visible** → cannot auto-match via last-4; owner must pick the card from the dropdown in Preview).

### F. Repayments & clearing (`D-056`)
- Bank/CRED outflow (`D` on savings) labelled `card_payment` posts to **`Card payments in transit`**.
- Card repayment inflow (`C` on credit card) labelled `card_payment` clears **`Card payments in transit`**.
- `TransferMatchingService` suggests matches across accounts (up to 45-day window for card payments). Once confirmed, `Card payments in transit` nets back to `0.00` without double-counting spending.

### G. Statement totals & EMI edge case
- `ExtractedStatementVerifier` checks strictly:
  - `openingBalance + sum(D lines) - sum(C lines) == closingBalance`
  - `sum(D lines) == totalDebits` (when provided)
  - `sum(C lines) == totalCredits` (when provided)
- Any mismatch routes the document to the **Extraction Review** queue (`extraction_review_required`) without posting anything to the ledger.
- **SBI Card EMI nuance:** When a card has active EMIs, SBI prints two different numbers: `*Total Amount Due` (this month's payable bill) and `Total Outstanding` (including unbilled EMI principal). Prompts currently target `Total Outstanding` when reconciling with the statement summary.

### H. Upload auto-detection & AI model setting
- On the **Import** page today, there is **no upfront dropdown** to tell TrueTally what you are uploading. The user drops a PDF into a single drop zone, and `DocumentTypeDetector` inspects words inside the PDF to guess between:
  - bank statements (`sbi_statement`, `axis_statement`),
  - credit card statements (`axis_card`, `sbi_card`, `icici_card`),
  - and future types (`cdsl_cas`, `payslip`, `form16`, `epf_passbook`, `ppf_statement`, `indmoney_*`).
- **Real-world friction found while testing:** Issuers reuse common words in Terms & Conditions / Fee Schedule pages (for example, Axis My Zone and ICICI Amazon both have `Particulars` on fee/charge tables on later pages, which initially caused misclassification until detector rules were tightened).
- **LLM model configuration:** Currently `LlmGateway.DefaultModel` is `gpt-6-luna` (`D-019`), and there is **no UI box in Settings yet** to change `llmModel` (must be updated via `PATCH /api/settings`).

---

## 2. Owner concerns & proposals for reviewer discussion

### Concern 1: "We should treat cards as cards, not as accounts"
**Why the current experience feels awkward:**
- Asking a human user to type **`-4608.97`** for "opening balance" because their card bill says `4,608.97 Dr` is unintuitive and easy to get wrong.
- Showing a card balance as **`-3729.52`** reads like accounting jargon rather than "Amount owed: ₹3,729.52".
- Asking for a card's "opening date" as "the day before the first statement cycle starts" isn't obvious unless you know how `MonthCoverageService` filters accounts.
- Credit cards have concepts bank accounts do not: **billing cycle day / due date**, **statement due vs total outstanding (with EMI)**, **credit limit**, **rewards/cashback**, and **2-digit masked card numbers (SBI)**.
- Mixing credit cards into the same generic **Add account** form hides those card-specific fields and forces users to remember double-entry sign conventions.

**Options to discuss with reviewer:**
1. **Option A — Keep double-entry `credit_card` account internally (`D-052`), make the UI card-first (lowest risk):**
   - Separate **"Add card"** flow / **Cards** section in the UI.
   - Ask plain-English questions: *"Current bill / previous balance due (₹)"* (positive number, with optional *"Overpaid / credit"* toggle) and *"First statement start date"* (automatically deriving `openingDate = startDate - 1 day` and negating the sign internally).
   - Display *"You owe ₹3,729.52"* (or *"₹63.45 credit"*) instead of `-3729.52`.
   - Show billing-cycle reconciliation (*"Statement ending 10 Oct matches"*) even when `PeriodEnd` is mid-month.
   - Keep `D-052`, `D-056`, and all SQL triggers untouched.
2. **Option B — Split cards into a separate domain model / table:**
   - Dedicated card entity and card-specific statement tables. Higher migration and ledger-integrity cost (would also revisit `D-051`/`D-052`, `transfer_links`, and `statement_lines`).

---

### Concern 2: "Select the target (account / card / payslip / EPFO / etc.) *before* importing"
**Why the current drop-anything flow feels awkward:**
- Users already know what file they are holding (e.g., *"this is my Axis Flipkart card PDF"*, *"this is my October payslip"*, *"this is my EPF passbook"*).
- Guessing the document type from PDF prose after upload is fragile (fee schedules and T&C pages confuse keyword detectors).
- Matching by masked digits fails for cards like SBI Pulse (only 2 digits shown), forcing the user to pick the card *after* waiting for an AI extraction job instead of upfront.
- When there are multiple document types (bank PDF, card PDF, payslip, Form 16, EPF, PPF, CDSL CAS, INDmoney `.xlsx`), a single blind drop zone gives no clear checklist or feedback on what's expected.

**Proposed UX to discuss with reviewer:**
- Before uploading on **Import**, let the user choose:
  1. **Document category:** Bank statement · Credit card · Payslip · Form 16 · EPF passbook · PPF statement · CDSL CAS · INDmoney (LRS / Wallet / Holdings)
  2. **Target account / card** (when applicable — e.g., pick *Axis My Zone*, *Axis Flipkart*, *SBI Pulse*, *ICICI Amazon*, *SBI Savings*, *Axis Savings*)
- **Benefits:**
  - TrueTally immediately runs the right parser or AI prompt (zero misdetection from T&C pages).
  - No waiting for auto-match failures on 2-digit masked cards (SBI Pulse).
  - Can still keep optional *"Mismatch warning"* (e.g., if you picked *Axis My Zone* and the extracted last-4 digits match *Axis Flipkart*, warn before committing).
  - Allows instant validation if you drop the wrong file format (e.g., PDF into an INDmoney `.xlsx` slot).
- **Questions for reviewer:**
  - Should the upfront selector be **required** or **optional with "Auto-detect" default**?
  - For multi-section PDFs (like SBI Relationship Summary covering Savings + Loan in one file), selecting *"SBI (multi-account summary)"* or leaving Bank auto-match per section still keeps all sections working in one upload.

---

### Concern 3: Dedicated **Settings** page
- Add a proper **Settings** page in the main navigation instead of scattering settings or requiring PowerShell `PATCH /api/settings`.
- Candidates to live on Settings:
  - **AI / LLM:** `llmModel`, `llmSoftWarningUsd`, `llmMaxInputTokensPerDoc`
  - **Investments / CAS:** `casparserPythonPath`
  - **Budgeting:** `split503020` (50/30/20 target split)
  - **Security & backups:** `sessionIdleMinutes`, `externalBackupPath`

---

### Concern 4: **Accounts** page UX — Archive placement, warning alignment & FD/RD grouping
- **Archive option buried behind Edit:** Currently, archiving/unarchiving an account only appears after clicking **Edit** (except for deposits marked `Ready to archive`). Consider making Archive/Unarchive more discoverable or clearly placed inside a row menu / dedicated management area.
- **Misaligned warning badge:** The `Matured, balance left` warning renders inline inside the account name cell and looks off-placed (flagged for layout cleanup / Stage 6 polish).
- **FD & RD mixed into the main Accounts table:** Fixed Deposits (FD) and Recurring Deposits (RD) are currently grouped into the single flat Accounts table alongside Savings, Credit Card, and Cash — while [PortfolioSections.tsx](file:///f:/truetally/web/src/features/accounts/PortfolioSections.tsx) sits below as a separate section for FD details, Insurance policies, Loans, and Valuations. Consider restoring a dedicated **FD & RD** section (and keeping each account/instrument type cleanly grouped so there is no overlap or confusion between the table and `PortfolioSections`).

---

### Concern 5: OpenAI key status, local usage UI & OpenAI Org Usage/Costs API
- **Current state:**
  - Every LLM call is tracked locally in `tt.llm_calls` and exposed at `GET /api/llm/usage` (returns `openAiKeyConfigured`, `model`, `callCount`, `inputTokens`, `outputTokens`, estimated `totalCostUsd`, `softWarningUsd`, `softWarningTriggered`, and latest 50 `recentCalls`), with **no UI display yet**.
  - There is **no OpenAI startup pre-flight check** and **no `openai_key` component on Health** (Health only checks `data_key`). Pre-flight checks (token limit + key readable) run only right before an AI call.
- **OpenAI Organization Usage & Costs API:**
  - OpenAI provides `GET /v1/organization/usage` and `GET /v1/organization/costs` for token usage and actual USD spend (with project/key filtering).
  - **Important security trade-off (`D-040`):** Your regular restricted inference key **cannot** call those endpoints. They require a separate **OpenAI Admin API Key**, which carries broad org-level permissions (projects, API keys, users, audit logs, spend limits).
- **To discuss with reviewer:**
  - Surface `openAiKeyConfigured` + local `GET /api/llm/usage` stats on **Settings** or **Health**.
  - Decide whether to stay with local tracking only (keeps the narrow restricted key under `D-040`), or optionally support a separate DPAPI-protected Admin API Key for exact OpenAI billing sync.

---

### Concern 6: FD & RD section, fixed terms, linking visibility & FD rollover
- **What changed / feels wrong today:**
  - Previously, FDs/RDs could only be declared with basic interest/close-date details without account connectivity.
  - Now they were merged into the flat **Accounts** table (gaining account connectivity), but lost their dedicated section and have **no interest rate field**.
- **Requested fields & behavior to discuss with reviewer:**
  - **Recurring Deposit (RD):** keep account connectivity, and ask for the fixed opening terms known from the bank:
    - Monthly recurring amount
    - Maturity amount
    - Maturity date
    - Interest rate (%)
  - **Fixed Deposit (FD):**
    - Principal (fixed) amount
    - Maturity amount
    - Maturity date
    - Interest rate (%)
    - **Hide FDs from transaction linking** (don't clutter transaction-linking / transfer dropdowns with lump-sum FDs).
    - **Rollover / extend after maturity:** support renewing/extending an FD after maturity (with updated tenure/maturity date, rate, and maturity amount).

---

### Concern 7: In-app LLM helper for splitting & labelling transactions
- **Owner request:** Add an in-app AI helper grounded in TrueTally's design docs (`docs/decisions.md` §4 ledger rules, sign conventions, categories, accounts, and buckets) where the user can describe a tricky real-world scenario (e.g., *"I paid ₹3,000 for dinner with two friends who owe me ₹2,000 back"*) and get guidance on how to split/label the transaction.
- **Why this needs careful scoping with the reviewer:**
  - Today `LlmGateway` only exposes fixed task methods (no freeform chat), and the broader **Adviser** is scheduled for **Stage 8** after the Stage 5 checkpoint (`D-090`, `D-102`).
  - To stay safe and deterministic:
    - Return structured split/label suggestions (entry kind, category/account, bucket, amounts) — **never auto-apply or post** without owner confirmation.
    - Validate every suggested split in code (valid direction/category pairing, active account/category IDs, exact sum equal to the line amount).
    - Ground the prompt in TrueTally's actual ledger conventions (clearing accounts, `money_lent`, refunds, partial repayments) and only send the minimum needed context through `LlmGateway` (`store: false`, `llm_calls` tracking).

---

### Concern 8: Extraction Review UI & SBI Card `*Total Amount Due` rounding
- **Real-world finding on SBI Pulse (repeated across consecutive statements):** Confirmed on multiple live imports that SBI Card prints **`*Total Amount Due`** rounded to the nearest whole rupee while the transaction rows and `Total Debits` keep exact paise (e.g., an illustrative `0.41`–`0.42` upward rounding gap where `expected` ends in `.59` and `found` rounds up to `.00`). This repeatedly triggers `closing_balance` rejection in [ExtractedStatementVerifier.cs](file:///f:/truetally/src/TrueTally.Importers/ExtractedStatementVerifier.cs#L188-L223) and routes the statement to Extraction Review.
  - Note for reviewer: clarify whether SBI Card extraction should always use `Total Outstanding` (exact paise) and/or tolerate small round-to-rupee statement rounding (`<= ₹0.50` / `<= ₹1.00`) when `*Total Amount Due` is rounded.
- **Extraction Review JSON display:** The owner finds the JSON review useful, but currently [ExtractionReviewPanel.tsx](file:///f:/truetally/web/src/features/import/ExtractionReviewPanel.tsx#L86-L97) renders it as a raw JSON string inside a plain textbox. Request: show it **nicely formatted (pretty-printed) and collapsible/folded** (e.g., expandable sections for header/summary vs transaction rows) so it is easy to scan and inspect.

---

### Concern 9: Cannot retry a failed statement after dismissing/discarding it
- **What happens today:**
  - Dismissing an extraction review marks the document `rejected` (`extraction_discarded`) in [ExtractionReviewService.cs](file:///f:/truetally/src/TrueTally.Api/Documents/ExtractionReviewService.cs#L297-L306).
  - Re-uploading that same file hits the SHA-256 duplicate check in [DocumentImportService.cs](file:///f:/truetally/src/TrueTally.Api/Documents/DocumentImportService.cs#L85-L133), which only re-queues `undone` documents — so discarded/dismissed failed statements return `duplicate_file` and cannot be retried from the UI.
- **To discuss with reviewer:** Add a clear **Retry parse / Re-extract** action (and/or allow re-uploading a `rejected` / `extraction_discarded` file to re-queue parsing instead of getting stuck as `duplicate_file`).
