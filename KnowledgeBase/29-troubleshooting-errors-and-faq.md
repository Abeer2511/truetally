# Troubleshooting FAQ: Why am I seeing this error or unexpected behavior in TrueTally?

Category: Health, Backups & Security
Tags: troubleshooting, faq, error, disabled, hidden, archive, pair, spend, schema_behind, mismatch, locked

Quick symptom-to-fix answers for common questions across the UI:

---

### Unlock & Access
- **"Too many failed attempts" (`429 too_many_attempts`):** Wait 5 minutes after 5 wrong passphrases, then unlock again. If you forgot your passphrase, reset it on the host with `--task set-passphrase`.
- **Every page shows `503 schema_behind` or Health says `Database schema behind`:** A newer build was deployed before its SQL migration was applied. Run `.\scripts\migrate.ps1`, review the SQL script, apply it via `sqlcmd` as `tt_admin`, and update `artifacts\last-applied-migration.txt` (Guide 28).

---

### Importing & Extraction Reviews
- **Upload says `password_protected`:** Remove the PDF/XLSX password first via Chrome/Edge **Print -> Save as PDF** (or `qpdf --decrypt` for CDSL CAS) and upload the unlocked copy (Guide 10).
- **Upload says `duplicate_file` and didn't re-parse:** That exact file hash is already `Committed` or `Parsed`. To re-import it, click **Undo** on it in **Everyday -> Import -> Uploaded documents** first, then drop it again.
- **Upload says `unknown_layout` for a Payslip, Form 16, EPF passbook, or PPF statement:** Automated PDF extractors for those four document types are planned (Stage 4 pending) and not enabled yet. Track EPF/PPF today using **Portfolio -> Accounts -> Manual valuations -> Record valuation**.
- **An account is missing from the dropdown on Import, Review filters, Lines, or Ledger:** Deposit (`fd`/`rd`) and loan party (`money_lent`) accounts are hidden in everyday dropdowns to keep pickers clean. Click **Show all accounts** next to the dropdown (or **Hide inactive FDs**).

---

### Labelling, Splits & Rules
- **"Money coming in (+) cannot be labelled as Spend" (or Spend is missing from Entry kind):** TrueTally blocks invalid directions. Credits (money in) must use **Income**, **Refund**, **Transfer**, or **Investment**; Debits (money out) must use **Spend**, **Transfer**, **Card payment**, or **Investment**.
- **`Exact amounts (₹)` is disabled when creating a split rule:** A rule without an **Exact amount (optional)** lock can **only** use **By percentage (%)** splits. Enter an exact rupee amount in **Exact amount (optional)** above to unlock fixed ₹ splits.
- **Why did my rule not overwrite a transaction's label?** Manual labels and manual splits always take priority over counterparty rules (`Manual > Rule > Confirmed transfer > Parser auto > Unclassified`). Click **Unlabel** on that row in **All lines** if you want the rule to take over.
- **Why did my bulk-labelled rows disappear when I clicked Apply?** If **All lines** is filtered to `Label state = Unlabelled`, newly labelled rows leave that filter. Click **Show in Any** (or **Stage to pair**) in the green confirmation banner, or switch **Label state** to **Any**.

---

### Pairing & Loans
- **The `Pair` button is disabled on a row in `All lines`:**
  - If the row is `Unclassified`, label it first (**Transfer**, **Card payment**, **Investment**, or **Spend** split to a loan party)—unclassified rows cannot be paired.
  - If the row already shows **Paired**, it is already in a confirmed 1-to-1 link (only rows with `money_lent` splits show **Paired (+)** to allow multiple partial repayments).
- **Transfers in transit has a leftover balance:** You either (a) haven't imported the matching statement for the other account yet, (b) labelled both sides but haven't confirmed the pair in **Review -> Transfers & loans**, or (c) used `Transfers in transit` for a transfer/SIP/parent-paid EMI where the other account isn't imported (fix by picking the target account or **Income -> Other income** directly).

---

### Accounts, Deposits & Net Worth
- **Cannot archive an account (`account_balance_not_zero`):** Every account—including deposits and loan parties—must have an exact **`₹0.00`** balance before archiving. Inspect its postings by clicking its row on **Accounts** (opens **Ledger**), fix missing maturity splits or manual entries, then archive.
- **Cannot delete an account (`Delete` is missing):** Only accounts with zero statements and zero non-opening transactions can be deleted. Accounts with history can be **Archived** at `₹0.00` instead.
- **Cannot create an account (`conflict` on Last 4 digits):** `(Institution, Last 4 digits)` must be unique—even if an older account with those digits is archived. Toggle **Show archived** on **Accounts** to check or unarchive/delete the old one.
- **Net Worth shows `—` for Unrealised gain on stocks:** Statements without cost basis (e.g. CDSL demat shares) cannot compute gain; add manual snapshots with **Cost basis** if desired.

---

### Ask KB Drawer
- **Ask KB says `Vector Store ID not set yet`:** Open **System -> Settings** (`/settings`), paste your `vs_...` ID into **OpenAI Vector Store ID (Ask KB)**, and click **Save settings**.
- **Ask KB returns an error about API key or permissions:** Make sure `--task set-openai-key` was run under `truetally-svc` and your restricted OpenAI key has **Vector stores** (read/search) permission enabled.
