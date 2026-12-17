# How do I label Mutual Fund SIPs, dividends, and redemptions?

Category: Investments & Mutual Funds
Tags: mutual fund, mf, sip, investment, target account, transfers in transit, dividend, redemption, cdsl, cas

Mutual Fund SIPs are **investments** (moving cash into an asset at cost), not spending—so labelling them properly keeps your monthly **Spending** totals accurate.

### 1. Create an Investment account (once)
1. Open **Accounts** (`/accounts`) and click **Add account**.
2. Choose **Kind = Investment** (for example, `Mutual Funds` or `CDSL Mutual Funds`).
3. Leave the last 4 digits blank unless you want to record a folio/demat reference (`investment` accounts do not require masked digits).

---

### 2. Label your SIP debits on All lines (`/lines`)
1. Open **Review → All lines** (`/lines`).
2. Select one SIP debit—or check multiple SIP debits together (even with different amounts) to use the **bulk bar**.
3. Set **Entry kind** to **Investment**.
4. Set **Target account** to your **Investment** account (for example, `Mutual Funds`).
5. Click **Apply**.

**Why picking Target account matters:** If you label a SIP as **Investment** without choosing a **Target account**, TrueTally sends the counter-posting to **`Transfers in transit`** (waiting for a matching deposit row that does not exist in your bank statements). Picking your **Investment** account posts `Bank (-₹X)` → `Mutual Funds (+₹X)` directly at cost.

---

### 3. Auto-rules, dividends, redemptions, and market value
- **Counterparty rules (`/review`):** You can create a rule for your SIP payee (e.g. an AMC or platform name) with **Default entry kind = Investment** so future SIPs do not sit in **Unlabelled**. Note that counterparty rules only auto-fill a target account for `cash` and `money_lent` accounts right now, so you will still want to bulk-set **Target account** to your **Investment** account on **All lines**.
- **Dividends credited to your bank:** Label as **Income → Dividends**.
- **Redemptions credited to your bank:** Label as **Investment** with **Target account** = your **Investment** account to reduce its cost balance—or label as **Transfer** and **Split** between your **Investment** account (cost principal) and **Other income** (realised gain).
- **Market value:** Labelling SIPs tracks your **invested cost** in the ledger; live mutual fund market values will be imported through the CDSL CAS importer (`S4-15`).

---

### Concrete example
Suppose your monthly **`₹10,000`** SIP leaves your **SBI Savings** account:
- **Bank debit (`-₹10,000`):** **Investment → Target account = `Mutual Funds`**
- **Result:** `SBI Savings` drops by `₹10,000`, `Mutual Funds` increases by `₹10,000`, `Transfers in transit` stays `₹0.00`, and **Total spend** on the **Spending** dashboard is unchanged.
