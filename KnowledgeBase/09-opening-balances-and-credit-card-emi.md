# How do I set opening balances, handle credit card EMIs, and troubleshoot month-end mismatches?

Category: Credit Cards & Opening Balances
Tags: opening balance, opening date, credit card, emi, previous balance, total outstanding, total amount due, mismatch, reconciliation, transfers in transit, billing cycle

Setting the right **Opening date** and **Opening balance** on your first statement keeps every future statement and month-end check matching to the paisa.

---

### 1. Savings and bank accounts (`Portfolio -> Accounts`)
- **Opening date:** Enter the day **before** your first imported statement starts (for example, `2026-10-31` if your first statement runs `2026-11-01` to `2026-11-30`).
- **Opening balance:** Enter the **Opening Balance** printed on that first statement — **not** the closing balance.

*Example:* Statement covers `1 Nov - 30 Nov`, Opening Balance `₹10,000.00`, Closing Balance `₹25,000.00`. In **Portfolio -> Accounts** (`/accounts`) -> **Add account**, set **Opening date = `2026-10-31`** and **Opening balance = `10000.00`**.

---

### 2. Credit cards (date, balance, and previous-cycle payments)
In **Portfolio -> Accounts** (`/accounts`) -> **Add account** (with **Kind = Credit card**), the form handles the liability sign and day-before math for you:

- **First statement starts on:** Enter the **start date** printed on the first card statement you import (e.g. `2026-10-06` for a `6 Oct - 5 Nov` cycle). TrueTally automatically stores the opening date as the day before (`2026-10-05`).
- **You owe (₹):** Enter the **Previous Balance** printed at the top of that first card statement:
  - **Normal (you owed money):** leave **Overpaid / credit balance instead** unchecked and enter a positive number (TrueTally stores it as negative internally).
  - **Overpaid (`Cr` balance):** tick **Overpaid / credit balance instead** and enter the positive credit amount.
  - **Zero previous balance:** enter `0.00`.
- **Previous-cycle payment credit line:** It is normal for your first card statement to contain a payment credit paying off the *previous* cycle's bill. It correctly reduces your `Previous Balance` and does **not** break the card balance.
  - If that payment happened **before** your bank statements start (for example, paid on the 9th of the prior month when bank imports start on the 1st of the next month), the bank debit is not in TrueTally, so that credit sits unmatched in **Transfers in transit**. It has zero effect on Spending/Income and does not block closing the month. *(Importing that earlier bank statement clears it automatically — card-payment matching uses a 45-day window.)*
- **Mid-month billing cycles:** If a card statement ends mid-month (e.g. the 5th rather than the 30th/31st), the **Close checklist** on **Everyday -> Months** (`/months`) shows `—` for that statement balance check. To satisfy coverage for month-end, import the next statement cycle whose end date is on or after the last day of the month.

---

### 3. Credit card EMIs: use `Previous Balance`, not the monthly bill
TrueTally tracks credit cards using **`Total Outstanding`** (total amount owed on the card, **including** remaining EMI principal) — **not** `*Total Amount Due` (only the current month's bill).

The SBI Card extractor is built specifically for this:
- It **skips** greyed-out `M` (`Monthly Installments`) principal rows, because that principal is already inside `Previous Balance`.
- It **skips** greyed-out `TRANSFER TO MERCHANT EMI` conversion rows.
- It **keeps** `INTEREST ON EMI` (`D`) and `IGST DB` (`D`) so monthly interest and GST hit your **Spending** dashboard accurately.

*Example:*
- Previous regular bill: `₹20,000` (paid in the new cycle)
- New appliance bought on EMI: `₹50,000` principal -> **`Previous Balance`** on the next statement is **`₹70,000`**
- New cycle purchases: `₹5,000`; EMI interest + GST: `₹700`
- **`Total Outstanding`** = `₹70,000 - ₹20,000 + ₹5,000 + ₹700` = **`₹55,700`**

Enter **`70000.00`** in **You owe (₹)** (not `20000.00`):
- TrueTally computes `-₹70,000 + ₹20,000 - ₹5,000 - ₹700 = -₹55,700`, matching **`Total Outstanding`**.
- The `₹50,000` principal stays in your opening balance and does **not** inflate your monthly Spending chart.
- Each future card payment gradually pays down the remaining EMI balance toward `₹0`, while only monthly interest and GST count as expenses.

---

### 4. How month-end `Matches` / `Mismatch` is calculated
On **Everyday -> Months** (`/months`) under **Close checklist**, for each spending account with a statement ending on the **exact last day of that month**:

- **Ledger** = `Opening balance` (if dated on or before month-end) `+` posted credits `-` posted debits through month-end (includes imported lines, rounding adjustments, and manual entries).
- **Statement** = printed closing balance on that month-end statement (shown negative for credit cards and loans).
- It checks exact equality to the paisa (`Ledger == Statement`).

If you ever see **`Mismatch`**, compute `Difference = Ledger - Statement` and check in order:
1. **Opening balance or opening date off:** Constant difference across months -> open **Portfolio -> Accounts** -> **Edit** and fix the opening balance/date.
2. **Missing statement / gap:** Open **Everyday -> Import** and import the missing statement dates covering the gap.
3. **Duplicate manual entry:** Click the account row on **Portfolio -> Accounts** to inspect **Ledger** (`/ledger`) for manual entries already on the statement, and click **Reverse** on duplicates (`reversesEntryId`).
4. **Sign flip or rounding:** `Ledger = +X` vs `Statement = -X` indicates an overpaid/sign mismatch; differences of `₹0.01-₹1.00` are typically bank/card rounding (e.g. whole-rupee rounded `Total Outstanding`).
5. **Parser discrepancy:** If none apply, open **Import -> Preview** or **Review -> All lines** (click the source document info icon) to check the exact statement row against the imported lines.
