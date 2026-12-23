# How is Net Worth calculated, and how do Valuation Snapshots and Unrealised Gain work?

Category: Net Worth & Valuations
Tags: net worth, assets, liabilities, valuation snapshot, unrealised gain, cost basis, stale, as of, manual valuation, epf, ppf

**Portfolio -> Net worth** (`/net-worth`) gives you a consolidated balance sheet as of today—or any historical date—combining your exact ledger accounts and your latest valuation snapshots.

---

### 1. Using the Net worth page (`Portfolio -> Net worth`)
1. Open **Portfolio -> Net worth** (`/net-worth`) from the left sidebar.
2. **Optional historical view:** Enter a past date in **As of date** and click **Apply** (click **Today** to return to today in `Asia/Kolkata`).
3. Inspect the 4 top KPI cards:
   - **Net worth:** `Total assets - Total liabilities` as of that date.
   - **Total assets:** Sum of all positive account/snapshot values.
   - **Total liabilities:** Sum of all negative account balances (credit cards, loans).
   - **Unrealised gain:** Sum of `(Value INR - Cost basis INR)` across snapshots that record cost (`Not counted as income`).
4. Below the KPI cards, check the portfolio summary strip showing counts of **Deposits**, **Insurance policies**, **Loan records**, and any amber **`N older than 45d`** staleness alert, followed by three tables: **Assets**, **Liabilities**, and **Latest valuation snapshots**.

---

### 2. How values are picked (precedence & anti-double-counting)
For each active account (excluding archived and clearing accounts) up to your chosen `As of date`:
- **Snapshot precedence (`statement > manual > estimate`):** If both a statement snapshot (like CDSL CAS or INDmoney holdings) and a manual valuation exist on the same date, the **Statement** value wins.
- **Itemized instruments vs. whole account:** If an account has itemized instrument snapshots (such as individual mutual funds or stocks inside CDSL or INDmoney), TrueTally totals those itemized snapshots and ignores any whole-account snapshot on that account so nothing is double-counted.
- **Ledger balance fallback:** Accounts without valuation snapshots (such as **Savings**, **Credit card**, **Loan**, **Cash**, **FD**, **RD**, and **Money lent**) use their exact **INR ledger balance** as of `As of date`.
- **Staleness indicator (`> 45d`):** Any account balance or snapshot older than **45 days** displays an amber age badge (`46d ago`, etc.) so you know which statements or manual valuations are due for an update.

---

### 3. Why Unrealised Gain may show `—` or lower than expected
- TrueTally computes **Unrealised gain** strictly from snapshots that carry a **Cost (INR)** value (such as CDSL Mutual Funds with `costInr`, INDmoney US Stocks converted with `usdInrRate`, or manual valuations where you entered **Cost basis**).
- Holdings without a reported cost basis in the statement (such as Indian demat equities in CDSL CAS when cost is omitted) are included in **Total assets** and **Net worth** at market value, while their **Unrealised gain** shows `—` so cost-less shares never inflate gain artificially.
- **Important rule (`D-083`):** Market value changes and unrealised gains are **never** counted as monthly **Income** on **Dashboard** or **Spending**.

---

### 4. Recording manual valuations (EPF, PPF, or offline assets)
For accounts that don't yet have automated statement importers (such as **EPF** and **PPF**):
1. Open **Portfolio -> Accounts** (`/accounts`) and make sure the account exists (create an `EPF` or `PPF` account if needed).
2. Scroll to **Manual valuations** at the bottom of **Accounts** and click **Record valuation**.
3. Pick **Account**, **As-of date**, **Current value (INR)**, optional **Cost basis**, and optional **Instrument name** (leave blank for whole account), then click **Save valuation**.
4. Your new valuation immediately updates **Portfolio -> Net worth**.
