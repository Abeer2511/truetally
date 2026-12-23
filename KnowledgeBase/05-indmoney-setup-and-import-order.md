# How do INDmoney LRS, Wallet, and Holdings work together, and in what order should I import them?

Category: INDmoney & Remittances
Tags: indmoney, us_broker, lrs, wallet, holdings, usdInrRate, opening balance, extraction review

### 1. Setting up your `us_broker` account
1. Open **Portfolio -> Accounts** (`/accounts`) and click **Add account**.
2. Set **Kind** to **US broker** (`Currency` automatically sets to `USD`), **Institution** to **INDmoney**, and give it a clear name (e.g. `INDmoney US`).
3. Set **Opening balance** to **`0.00`** (TrueTally requires all USD/foreign-currency accounts to start at `0.00`).
4. Set **Opening date** **on or before the earliest row** in the INDmoney exports you import (e.g. `2026-08-01` for Aug+ exports, or `2025-01-01` for full history).
5. Click **Save account**.

---

### 2. Upload & commit order
Go to **Everyday -> Import** (`/import`), select your `us_broker` account in **Account / card** (or **Multiple accounts / not tied to one account** for `holdings.xlsx`), and upload and **Commit import** one file at a time in this exact order:

1. **`lrs.xlsx`** (**INDmoney LRS export**)
   - Records USD deposits/withdrawals, INR cost, FX rates, and GST fees (**Bank and card fees**), and pairs with your bank's LRS debits through `Transfers in transit`.
2. **`wallet.xlsx`** (**INDmoney wallet export**)
   - Uses the FX rates already saved from `lrs.xlsx` for `COMMISSION` (**Bank and card fees**), `DIVIDEND` (**Dividends**), and `DIVIDEND TAX` (**Income tax (TDS)**), skips `DEPOSIT SETTLEMENT` duplicates, and registers trades for the holdings check. *(If no LRS rate exists yet, the preview shows an optional `USD -> INR rate` box.)*
3. **`holdings.xlsx`** (**INDmoney holdings export**)
   - Cross-checks share quantities against committed wallet trades within **`$0.10` per ticker**.
   - In Preview, enter the **`USD -> INR rate (required)`** box (e.g. `86.50`) matching `As Of Date` and click **Commit import** to save USD + INR **Valuation Snapshots** (no cash/ledger entries are created).

---

### 3. Practical tips
- **Do I need all 3 every month?** No. INDmoney does not block month close. Import `lrs.xlsx` when you remit/withdraw, `wallet.xlsx` when you trade or receive dividends, and `holdings.xlsx` (a single-date snapshot, e.g. month-end) whenever you want updated values on **Portfolio -> Investments** (`/investments` -> **US stocks** tab) and **Portfolio -> Net worth** (`/net-worth`).
- **If your bank statements start mid-year (e.g. August):** Import `lrs.xlsx` from August onwards so older LRS rows don't sit unmatched in `Transfers in transit`. (`wallet.xlsx` never touches `Transfers in transit`.)
- **If INDmoney's wallet export doesn't go back far enough for older buys:** `holdings.xlsx` will pause in **Extraction reviews needing attention** on **Import** (`holdings_wallet_reconciliation`). Verify the numbers match your INDmoney report and click **Confirm holdings & stage**—row math is still checked to 4 decimals, and your INR ledger tally is completely unaffected. Then click **Commit import** in Preview with your `USD -> INR rate`.
