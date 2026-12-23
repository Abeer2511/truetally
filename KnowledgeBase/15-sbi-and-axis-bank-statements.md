# How do SBI and Axis Bank PDF parsers, narrations, and multi-section statements work?

Category: Getting Started & Imports
Tags: sbi, axis, bank statement, pdf, narration, upi, ach, nach, line key, multi-section, dl, tl, rounding

SBI (`sbi_statement`) and Axis (`axis_statement`) bank statements are parsed 100% locally in deterministic C# code using word coordinates from `PdfPig`. No bank statement PDF data is ever sent to OpenAI.

---

### 1. Exporting a clean bank PDF
- Download the statement PDF from SBI or Axis netbanking.
- If it has a password, unlock it in Chrome or Edge using **Print -> Save as PDF** (never **Microsoft Print to PDF**, which rasterizes text into images and triggers `no_text_layer`).
- Upload the unlocked PDF on **Everyday -> Import** (`/import`).

---

### 2. SBI statement layout & multi-section PDFs
- **Columns read:** `Date` (`DD-MM-YY`), `Transaction Reference`, `Ref.No./Chq.No.`, `Credit`, `Debit`, `Balance`. Opening and closing balances are read outside the table, and multi-line narrations are joined automatically.
- **Multi-account SBI PDFs:** A single SBI statement PDF often contains multiple sections (for example `SAVING ACCOUNT` plus one or more `DL/TL ACCOUNT` loan/overdraft sections).
  - At upload, set **Account / card** to **Multiple accounts / not tied to one account** (or pick your primary savings account).
  - In the Import preview, use the **Statement section (`N` detected)** dropdown to switch between each section, verify its **Target account**, and click **Commit import** for each section that has lines.
  - Note: For `DL/TL ACCOUNT` sections, TrueTally recognizes liability polarity automatically.

---

### 3. Axis Bank statement layout
- **Columns read:** `Tran Date` (`DD-MM-YYYY`), `Chq No`, `Particulars`, `Debit`, `Credit`, `Balance`, `Init. Br.`.
- **Opening balance row:** TrueTally converts the printed `OPENING BALANCE` row into the statement's opening balance check rather than importing it as a transaction line. Wrapped `Particulars` lines are joined automatically.

---

### 4. Automatic narration splitting (channels, UPI refs, and truncated names)
TrueTally parses each bank narration to extract structured metadata used by **Unknown payees**, **Rules**, and **Transfer matching**:
- **UPI:**
  - Axis: `UPI/P2A/<ref>/<name>/<note>` and `UPI/P2M/<ref>/<merchant>/<note>`
  - SBI: `UPI/CR/<ref>/<name>/<bank>/<vpa>/<note>` and `UPI/DR/...`
  - SBI truncates printed names and VPAs, so TrueTally defaults unknown-payee rules to **VPA prefix** (`vpa_prefix`) or **Name prefix** (`name_prefix`).
- **Other channels recognized:** `IMPS`, `NEFT`, `RTGS`, `ACH` / `NACH` (captures mandate reference), `ATM` (auto-ruled to **Cash, not itemised**), `Card`, `RD`, `Cheque`, `Interest`, `Charges`. Unmatched text falls back safely to `Other` without crashing.

---

### 5. Overlapping statements, line keys, and ₹0.05 rounding
- **Safe overlap (`line_key`):** Each line's identity is hashed from `account + posting date + amount + direction + reference + occurrence index`. Descriptions and running balances are excluded, so importing overlapping monthly/quarterly PDFs in any order produces the exact same ledger without duplicates.
- **Tiny rounding tolerance (`<= ₹0.05`):** If a bank prints a running balance or closing balance off by up to `₹0.05` total across a section, Import shows a **Bank rounding notice** and posts a small adjustment (`Other income` or `Bank and card fees`) on commit so balances stay exact. Larger discrepancies reject cleanly with the exact page and row.
