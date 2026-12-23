# How do I label Mutual Fund SIPs, dividends, and redemptions?

Category: Investments & Mutual Funds
Tags: mutual fund, mf, sip, investment, target account, transfers in transit, dividend, redemption, cdsl, cas, investments

Mutual Fund SIPs are **investments** (moving cash into an asset at cost), not spending—so labelling them properly keeps your monthly **Spending** totals accurate.

### 1. Create an Investment account (once)
1. Open **Portfolio -> Accounts** (`/accounts`) and click **Add account**.
2. Choose **Kind = Investment** (for example, `Mutual Funds` or `CDSL Mutual Funds`) and pick **Institution** (e.g. **CDSL**).
3. Leave **Last 4 digits (optional)** blank unless you want to record a folio/demat reference (`investment` accounts do not require masked digits).
4. Click **Save account**.

---

### 2. Label your SIP debits on All lines (`/lines`)
1. Open **Everyday -> Review** (`/review`) -> **All lines** tab (or `/lines`).
2. Check one SIP debit—or check multiple SIP debits together (even with different amounts) to use the bulk bar at the top.
3. Set **Entry kind** to **Investment**.
4. Set **Target account (optional)** to your **Investment** account (for example, `Mutual Funds`).
5. Click **Apply to selected** (or **Save label** when editing a single row).

**Why picking Target account matters:** If you label a SIP as **Investment** without choosing a **Target account**, TrueTally sends the counter-posting to **`Transfers in transit`** (waiting for a matching deposit row that does not exist in your bank statements). Picking your **Investment** account posts `Bank (-₹X)` -> `Mutual Funds (+₹X)` directly at cost.

---

### 3. Link SIPs to your Mutual Funds and track market value
1. **Import market values via CDSL CAS:** Unlock your CDSL CAS PDF with `qpdf --decrypt` (see Guide 10) and import it on **Everyday -> Import** (`/import`). TrueTally parses holdings locally and updates **Portfolio -> Investments** (`/investments`) and **Portfolio -> Net worth** (`/net-worth`).
2. **Link SIPs inside `Portfolio -> Investments` (`/investments`):**
   - Click the **Mutual funds** tab and select a fund from the list.
   - Click **Add SIP** in the right-hand detail panel.
   - Enter **Statement text to match** (e.g. `ICCL`, `BSE StAR`, or the fund/AMC text), **SIP amount (₹)**, **Frequency**, optional **Debit day** / **Bank account** / **Start date**, keep **Match exact amount** checked (prevents multiple SIPs using the same ICCL/BSE narration from colliding), and click **Save SIP**.
   - TrueTally dynamically lists every matching bank debit under **Matched SIP statement lines** with source preview popups.
3. **Counterparty rules (`/review`):** You can create a rule for your SIP payee with **Default entry kind = Investment** so future SIPs do not sit in **Unlabelled**. Note that counterparty rules only auto-fill a target account for `cash` and `money_lent` accounts right now, so you will still want to bulk-set **Target account** to your **Investment** account on **All lines**.
4. **Dividends credited to your bank:** Label as **Income -> Dividends**.
5. **Redemptions credited to your bank:** Label as **Investment** with **Target account** = your **Investment** account to reduce its cost balance—or label as **Transfer** -> **Split line** between your **Investment** account (cost principal) and **Other income** (realised gain).

---

### Concrete example
Suppose your monthly **`₹10,000`** SIP leaves your **SBI Savings** account:
- **Bank debit (`-₹10,000`):** **Investment -> Target account = `Mutual Funds`**
- **Result:** `SBI Savings` drops by `₹10,000`, `Mutual Funds` increases by `₹10,000`, `Transfers in transit` stays `₹0.00`, and **Total spend** on **Dashboard** and **Spending** is unchanged.
