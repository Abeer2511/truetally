# How do Axis, SBI Card, and ICICI credit card imports and reviews work?

Category: Credit Cards & Opening Balances
Tags: credit card, axis card, sbi card, icici card, openai, extraction review, total outstanding, cashback, emi, card payment

TrueTally supports three credit card statement issuers via text-only OpenAI extraction followed by strict local arithmetic checks: **Axis Bank** (`axis_card`), **SBI Card** (`sbi_card`), and **ICICI Bank** (`icici_card`).

---

### 1. One-time setup before importing cards
1. **Configure OpenAI API key on the host:** Your Windows service account must have an OpenAI API key saved via `--task set-openai-key` (check **System -> Health** -> **OpenAI API key**; it shows `OK` when configured).
2. **Choose your model in Settings:** Open **System -> Settings** (`/settings`), confirm **OpenAI model** (no spaces) and **Max input tokens per document** (default `40,000`), and click **Save settings**.
3. **Create the credit card account:**
   - Open **Portfolio -> Accounts** (`/accounts`) -> **Add account**.
   - Set **Kind = Credit card**, choose **Institution** (`Axis`, `SBI Card`, or `ICICI`), and enter the **Last 4 digits** (required).
   - Set **First statement starts on** to the start date of your first statement (TrueTally stores opening date as the day before) and **You owe (₹)** to the `Previous Balance` printed on that first statement (tick **Overpaid / credit balance instead** only if it is `Cr`).
   - Click **Save account**.

---

### 2. Importing a card statement
1. Unlock the PDF first (Guide 10 — Chrome/Edge **Print -> Save as PDF**).
2. Open **Everyday -> Import** (`/import`).
3. Leave **This is a…** as **Auto-detect** (or pick `Axis / SBI / ICICI credit card statement PDF`).
4. Pick your card in **Account / card** and upload the unlocked PDF.
5. Note: TrueTally sends **extracted text rows only** (never PDF images) with `store: false` and tracks token usage/cost locally on **Health** and **Import**. Failed LLM jobs are never retried automatically; click **Retry** manually if needed.

---

### 3. Issuer-specific rules & quirks handled automatically
- **Axis Bank (`axis_card` — My Zone, Flipkart, VISA/Mastercard):**
  - Uses `Total Payment Due` as closing balance (not `Minimum Payment Due`).
  - Ignores the Flipkart `CASHBACK EARNED` reward column so it never mixes cashback earned with transaction amounts, while still importing real `CASHBACK CREDIT` transaction rows.
  - `Dr` = debit (`D`), `Cr` = credit (`C`).
- **SBI Card (`sbi_card` — Pulse, SimplySave, Cashback):**
  - Uses **`Total Outstanding`** (not `*Total Amount Due`, which SBI Card rounds to whole rupees).
  - Tolerates SBI Card's whole-rupee `Total Outstanding` rounding up to `₹1.00` while preserving exact unrounded paise across cycles.
  - Skips greyed-out `M` (`Monthly Installments`) principal rows and `TRANSFER TO MERCHANT EMI` conversion rows, while keeping `#... (Pay in EMIs)` purchases, `INTEREST ON EMI`, and `IGST DB`/`IGST CR` rows (including netted `IGST` tax offsets within `₹0.02`).
  - Accepts cards whose PDF masks everything except the last 2 digits (such as `XXXX XXXX XXXX XX32`).
- **ICICI Bank (`icici_card` — Amazon Pay, VISA/Mastercard):**
  - Handles ICICI's visually wrapped `Total Amount due` summary layout.
  - Ignores the `Reward Points` integer column.
  - Extracts `SerNo.` as reference; rows ending with `CR` are credits (`C`), unmarked rows are debits (`D`).

---

### 4. Troubleshooting card rejections and Extraction Reviews
- **If a card goes to `Extraction reviews needing attention` on `/import`:**
  - The AI extraction failed deterministic math checks (e.g. `closing_balance`, `total_debits`, or `total_credits`). Nothing was posted.
  - Compare **Source document pages** (left) against **Extracted summary** and **Extracted JSON** (right).
  - Common fixes: ensure `openingBalance` (`Previous Balance`), `closingBalance` (`Total Payment Due` / `Total Outstanding` / `Total Amount due`), `summaryDebitParts`, and `summaryCreditParts` match the printed summary row without commas, and verify each line's `amount` and `direction` (`D` vs `C`). Click **Re-check & stage** once fixed.
- **If you picked the wrong issuer or card:** In a rejected card box, adjust **Statement type for retry** / **Account / card for retry** and click **Retry parse**.
- **Paying off the card bill:** Label both the bank payment debit (or CRED payment) and the card statement credit line as **Card payment**, then confirm the match on **Review -> Transfers & loans** (card payments use a **45-day** matching window).
