# How do INDmoney LRS, Wallet, and Holdings work together, and in what order should I import them?

Category: INDmoney & Remittances
Tags: indmoney, us_broker, lrs, wallet, holdings, usdInrRate, opening balance

### 1. Setting up your `us_broker` account
- **Opening balance:** **`0.00`** (TrueTally requires all USD/foreign-currency accounts to start at `0.00`).
- **Opening date:** Set it **on or before the earliest row** in the INDmoney exports you import (e.g. `2026-08-01` for Aug+ exports, or `2025-01-01` for full history).

---

### 2. Upload & commit order
Upload and **Commit** one at a time in this order:

1. **`lrs.xlsx`**
   - Records USD deposits/withdrawals, INR cost, FX rates, and GST fees (`Bank and card fees`), and pairs with your bank's LRS debits through `Transfers in transit`.
2. **`wallet.xlsx`**
   - Uses the FX rates already saved from `lrs.xlsx` for `COMMISSION` (`Bank and card fees`), `DIVIDEND` (`Dividends`), and `DIVIDEND TAX` (`Income tax (TDS)`), skips `DEPOSIT SETTLEMENT` duplicates, and registers trades for the holdings check.
3. **`holdings.xlsx`**
   - Cross-checks share quantities against committed wallet trades within **`$0.10` per ticker**, then asks for the **`USD → INR rate`** on `As Of Date` to save USD + INR **Valuation Snapshots** (no cash/ledger entries are created).

---

### 3. Practical tips
- **Do I need all 3 every month?** No. INDmoney does not block month close. Import `lrs.xlsx` when you remit/withdraw, `wallet.xlsx` when you trade or receive dividends, and `holdings.xlsx` (a single-date snapshot, e.g. month-end) whenever you want updated Net Worth values.
- **If your bank statements start mid-year (e.g. August):** Import `lrs.xlsx` from August onwards so older LRS rows don't sit unmatched in `Transfers in transit`. (`wallet.xlsx` never touches `Transfers in transit`.)
- **If INDmoney's wallet export doesn't go back far enough for older buys:** `holdings.xlsx` will pause in **Extraction Review** (`holdings_wallet_reconciliation`). Verify the numbers match your INDmoney report and click **Confirm holdings & stage**—row math is still checked to 4 decimals, and your INR ledger tally is completely unaffected.
