# Why does my RD balance not reach ₹0.00 after maturity, and how do I fix mistaken manual entries?

Category: Ledger & Fixes
Tags: rd, balance, reversal, manual entry, undo, unlabel

### Why an RD balance can stay above ₹0.00
Suppose you opened an RD in TrueTally with `₹1,20,000.00` opening balance, transferred `3 x ₹10,000.00` (`₹30,000.00`) from your savings account, and later split a `₹1,56,000.00` maturity credit into `₹1,50,000.00` (RD) + `₹6,000.00` (**Interest**):
- `1,20,000 + 30,000 - 1,50,000 = ₹0.00`.
- If the RD still shows a positive balance (for example, `₹76,000.00` or `₹6,000.00`), an extra entry is sitting on that RD—commonly:
  1. **A duplicate manual transfer** for money that was already included inside the RD's opening balance.
  2. **An older manual interest entry** posted directly into the RD before maturity splits were added.
  3. **Mismatched split amounts** on the maturity credit line.

---

### How to inspect and fix it safely in the UI
TrueTally never lets you delete or edit posted ledger entries directly (SQL triggers enforce an immutable audit trail). Instead:

1. **To inspect every posting on an account:**
   - Open **Portfolio -> Accounts** (`/accounts`) and click anywhere on the deposit or bank row.
   - This opens **Everyday -> Ledger** (`/ledger`) pre-filtered to that account (you can also click **Show all accounts** in the **Account** filter on **Ledger** to pick any RD/FD directly).
2. **To fix a wrong manual entry:**
   - In **Everyday -> Ledger** (`/ledger`), find the mistaken entry and click **Reverse** on the right side of that row.
   - TrueTally opens the **Manual entry** form pre-filled with negated posting amounts, `Kind = Adjustment`, and `Reverses entry ID` pointing to the original entry.
   - Review the amounts (make sure `Posting sum: ₹0.00`) and click **Post entry**. This zeroes out the mistake on both accounts while keeping the audit trail intact.
3. **To fix a wrong bank statement label:**
   - Open **Everyday -> Review -> All lines** (`/lines`), filter to the line, click **Edit label** (to update category, splits, or amounts) or **Unlabel** (to remove the manual override and revert to rule/unclassified). TrueTally automatically replaces the derived entry for that statement line.
4. **To remove a test statement upload:**
   - Open **Everyday -> Import** (`/import`), locate the file in **Uploaded documents**, and click **Undo** (or open **Preview** and click **Undo import**).
