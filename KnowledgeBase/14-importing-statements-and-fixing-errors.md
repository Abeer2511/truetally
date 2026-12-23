# How do I import statements, review duplicates, fix extraction reviews, and handle rejections?

Category: Getting Started & Imports
Tags: import, upload, preview, commit, undo, duplicate, rounding, extraction review, rejected, retry, error codes

Everything enters TrueTally through **Everyday -> Import** (`/import`). Importing is always a two-step flow: **Upload & parse** -> **Preview & Commit** (nothing touches your ledger until you click **Commit import**).

---

### 1. Supported file types
- **Deterministic bank PDFs (local parsing, no AI):**
  - `sbi_statement`: **SBI bank statement PDF** (supports multi-section PDFs with Savings + `DL/TL` Loan sections).
  - `axis_statement`: **Axis bank statement PDF**.
- **Credit card PDFs (text-only OpenAI extraction + local math checks):**
  - `sbi_card`: **SBI credit card statement PDF**
  - `axis_card`: **Axis credit card statement PDF**
  - `icici_card`: **ICICI credit card statement PDF**
- **Investments & remittances (local parsing, no AI):**
  - `cdsl_cas`: **CDSL CAS PDF** (via local `casparser`)
  - `indmoney_lrs`: **INDmoney LRS export** (`.xlsx`)
  - `indmoney_wallet`: **INDmoney wallet export** (`.xlsx`)
  - `indmoney_holdings`: **INDmoney holdings export** (`.xlsx`)

*(Note: Payslip, Form 16, EPF passbook, and PPF statement appear in the type selector for upcoming Stage 4 support, but their PDF extractors are not enabled yet and reject with `unknown_layout`.)*

---

### 2. Step-by-step: Uploading and committing a statement
1. **Remove any password first:** TrueTally immediately rejects encrypted PDFs or `.xlsx` files with `password_protected` and stores nothing. See Guide 10 to unlock via Chrome/Edge **Save as PDF** or `qpdf --decrypt`.
2. Open **Everyday -> Import** (`/import`).
3. **Optional type hint (`This is a…`):** Leave as **Auto-detect** (default) or choose the exact statement type if auto-detection ever misidentifies a file.
4. **Pick `Account / card`:** Required before dropping or choosing files.
   - Select the specific account or card for single-account statements.
   - Choose **Multiple accounts / not tied to one account** for multi-section SBI PDFs, CDSL CAS, or INDmoney holdings.
   - If an FD/RD or loan party is hidden, click **Show all accounts**.
5. Drag and drop one or more `.pdf` / `.xlsx` files onto the drop zone, or click **Choose files**.
6. Wait for the background worker (`queued` -> `parsing` -> `parsed`, usually 1-2 seconds for local parsers or a few seconds for AI card extraction).
7. **Inspect the Preview tab:**
   - **Multi-section PDFs:** If TrueTally detects multiple account sections inside one SBI PDF, use **Statement section** to switch between sections and commit each one to its matching account.
   - **Selection check warnings:** Amber alerts warn you if the account you picked (for example `savings` vs. `credit_card`) disagrees with the detected statement type.
   - **Checks badges:** Verify green `ok` badges (`running_balance`, `opening_closing`, etc.).
   - **Bank rounding notice:** If the bank's printed balance jumped by `<= ₹0.05` due to sub-paisa rounding, TrueTally shows an amber notice and will auto-post a small balancing rounding adjustment (`Other income` or `Bank and card fees`) on commit so your ledger matches the closing balance.
   - **Overlaps closed month:** Warns if committing touches an already-closed month (doing so marks that month `changed_after_close`).
   - **Possible duplicate rows:** Lists lines on the same account and amount within `±1 day` that have a different line key. Pick **Skip** (default) or **Keep** per row.
   - **USD -> INR rate:** Required when committing `indmoney_holdings` (optional for `indmoney_wallet` if no LRS deposit rate exists yet).
8. Verify **Target account** at the bottom and click **Commit import**. TrueTally automatically creates an encrypted `pre_import` backup before saving lines into your ledger!

---

### 3. Re-uploading, duplicates, and Undo
- **Exact duplicate file (`duplicate_file`):** Uploading the exact same committed file again (matching SHA-256 hash) returns the existing document without double-importing or calling OpenAI again.
- **Undoing an import:** In the Preview tab click **Undo import**, or in the **Uploaded documents** table click **Undo** on a `Committed` row. Undo removes that file's provenance links and deletes lines left with no other source document (and their derived entries). Any manual labels and transfer links you created survive by `line_key` if you re-import later.
- **Re-importing an undone or rejected file:** Dropping the same file again re-queues it for parsing.

---

### 4. Fixing Extraction Reviews (`Extraction reviews needing attention`)
If an AI credit card extraction fails deterministic math verification—or an INDmoney Holdings file differs from Wallet history by more than `$0.10` per ticker (`holdings_wallet_reconciliation`)—nothing is posted to the ledger, and the **Extraction reviews needing attention** panel appears on **Import**:
1. Compare **Source document pages** (left) with **Extracted summary** and click **Extracted JSON (click to expand & edit)** (right).
2. Fix any misread figure (such as `openingBalance`, `closingBalance`, `summaryDebitParts`, `summaryCreditParts`, or a line's `amount`/`direction`).
3. Click **Re-check & stage** to re-run deterministic code checks and promote the document to **Ready to commit**.
4. For `indmoney_holdings` with `holdings_wallet_reconciliation` when older trades fall outside INDmoney's wallet export window, verify the numbers against your INDmoney report and click **Confirm holdings & stage**.
5. Click **Discard** if you want to drop that extraction review instead.

---

### 5. Troubleshooting rejections and error codes
Rejected documents show a red alert card with **Check**, **Location** (`page X, row Y`), **Expected**, **Found**, plus **Statement type for retry**, **Account / card for retry**, and **Retry parse** (or **Retry** in **Uploaded documents**):
- **`password_protected`:** File still has an opening password. Unlock with Browser Print -> **Save as PDF** or `qpdf --decrypt` (Guide 10) and re-upload.
- **`no_text_layer`:** Page has no selectable text (scanned PDF or printed with "Microsoft Print to PDF"). Re-save using Chrome/Edge **Save as PDF**.
- **`unknown_layout`:** TrueTally did not recognize the PDF format (or the type is not yet implemented, like Payslip/Form 16/EPF/PPF). Override **Statement type for retry** if it is a supported SBI/Axis/Card/CAS format and click **Retry parse**.
- **`no_statement_table` / `missing_opening_balance` / `missing_closing_balance`:** The statement table headers or balances could not be read; check that you saved the original PDF properly without cropping or Microsoft Print to PDF.
- **`running_balance` / `closing_balance` / `transaction_total`:** Arithmetic mismatch at the displayed page and row. Check whether **Statement type for retry** matched the issuer, or verify the printed PDF row.
- **`refused_size`:** Document exceeded **Max input tokens per document** (default `40,000`, adjustable up to `500,000` in **System -> Settings**).
- **`openai_key_missing` / `llm_quota_exceeded` / `llm_http_error`:** Configure your OpenAI key with `--task set-openai-key`, check your OpenAI billing balance / model name in **Settings**, then click **Retry**.
- **`cas_parse_failed`:** Check **System -> Settings -> Python path for CAS statements (casparser)** and ensure the CAS PDF was unlocked with `qpdf --decrypt` (not Chrome Print).
- **`unsupported` / `invalid_pdf`:** Only unlocked `.pdf` statements and INDmoney `.xlsx` workbooks are supported.
