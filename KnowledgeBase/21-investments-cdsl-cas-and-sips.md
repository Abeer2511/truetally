# How do I import a CDSL CAS PDF, browse Investments, and link Mutual Fund SIPs?

Category: Investments & Mutual Funds
Tags: cdsl, cas, casparser, qpdf, investments, mutual funds, stocks, bonds, us stocks, nps, sip, iccl, bse

TrueTally parses **CDSL Consolidated Account Statements (CAS)** locally on your machine using Python `casparser`—never sending your PAN or CAS holdings to OpenAI—and tracks them alongside US stocks on **Portfolio -> Investments** (`/investments`).

---

### 1. One-time CDSL CAS setup
1. **Install Python + `casparser`** in a path accessible to the `truetally-svc` service account.
2. If Python is not on the default system `PATH`, open **System -> Settings** (`/settings`), enter the full path to `python.exe` in **Python path for CAS statements (casparser)**, and click **Save settings**.
3. Open **Portfolio -> Accounts** (`/accounts`) -> **Add account** and create an **Investment** account with **Institution = CDSL** (if not already created).

---

### 2. Unlocking and importing a CDSL CAS PDF
1. **Unlock with `qpdf --decrypt` (important):** Do **not** use Chrome/Edge Print -> Save as PDF for CDSL CAS files because re-rendering breaks CAS column layout. Always remove the password with `qpdf --decrypt` (see Guide 10).
2. Open **Everyday -> Import** (`/import`).
3. Leave **This is a…** on **Auto-detect** (or select **CDSL CAS PDF**).
4. Under **Account / card**, pick your CDSL investment account (or **Multiple accounts / not tied to one account**).
5. Upload the `-unblocked.pdf` file.
6. In the Preview tab, verify the period, holdings lines (mutual funds, equities, bonds, NPS), and `Checks` badges, then click **Commit import**.
   - Duplicate ISINs across multiple folios/demat accounts aggregate cleanly; zero-unit/zero-value holdings are skipped.
   - If you ever need to remove a CAS import, click **Undo import** (or **Undo** in **Uploaded documents**).

---

### 3. Browsing holdings on `Portfolio -> Investments` (`/investments`)
- **Top summary cards:** Show **Total holdings**, **Mutual funds** (with total gain/loss), **Stocks & ETFs**, and **Active SIPs** (`₹X/mo`).
- **Category tabs:** Switch between **Mutual funds**, **Stocks & ETFs**, **Bonds**, **US stocks** (from INDmoney `holdings.xlsx`), and **NPS / Other**.
- **Holding detail panel:** Click any holding on the left to inspect:
  - **Units**, **NAV** / **Price**, **Invested cost** (shows `Not in CAS` if CAS omitted cost), and **Change vs prev** snapshot.
  - **Snapshot history:** Every dated statement/manual snapshot with source badge (`statement` vs. `manual`).

---

### 4. Linking Mutual Fund SIPs (`Add SIP`)
Linking a SIP lets you view all matching bank statement debits right inside that mutual fund's page without modifying any posted ledger entries:

1. On **Portfolio -> Investments** (`/investments`), stay on the **Mutual funds** tab and click the mutual fund you want.
2. Under **SIPs & linked statement lines**, click **Add SIP**.
3. Fill in the form:
   - **Statement text to match:** Case-insensitive text found in the bank narration, counterparty name, or VPA (e.g. `ICCL`, `BSE StAR`, or the fund/AMC name).
   - **SIP amount (₹):** Exact installment amount (e.g. `5000.00`).
   - **Frequency:** `Monthly`, `Quarterly`, or `Weekly`.
   - **Debit day (optional, 1-31)**, **Bank account (optional)**, and **Start date (optional)**.
   - **Match exact amount:** Keep this **checked** whenever multiple SIPs share the same payment gateway text (like `ICCL` or `BSE`) so a `₹5,000` SIP and a `₹3,000` SIP never cross-match each other's debits.
4. Click **Save SIP**.
5. TrueTally immediately lists all matching bank debits under **Matched SIP statement lines** (click the source document icon `i` on any row to preview the original bank statement).
6. Use **Pause** / **Resume** or the trash icon on any SIP row to manage it.
