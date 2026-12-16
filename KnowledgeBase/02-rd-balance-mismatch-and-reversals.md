# Why does my RD balance not reach ₹0.00 after maturity, and how do I fix mistaken manual entries?

Category: Ledger & Fixes
Tags: rd, balance, reversal, manual entry, undo, unlabel

### Why an RD balance can stay above ₹0.00
Suppose you opened an RD in TrueTally with `₹1,20,000.00` opening balance, transferred `3 × ₹10,000.00` (`₹30,000.00`) from your savings account, and later split a `₹1,56,000.00` maturity credit into `₹1,50,000.00` (RD) + `₹6,000.00` (*Interest*):
- `1,20,000 + 30,000 − 1,50,000 = ₹0.00`.
- If the RD still shows a positive balance (for example, `₹76,000.00` or `₹6,000.00`), an extra entry is sitting on that RD—commonly:
  1. **A duplicate manual transfer** for money that was already included inside the RD's opening balance.
  2. **An older manual interest entry** posted directly into the RD before maturity splits were added.
  3. **Mismatched split amounts** on the maturity credit line.

### How to inspect and fix it safely
TrueTally never lets you delete or edit posted ledger entries directly (SQL triggers enforce an immutable audit trail). Instead:

1. **To inspect every posting on an account:** Click the account row on **Accounts**—this opens **Ledger** pre-filtered to that account.
2. **To fix a wrong manual entry:** Find the entry in **Ledger**, click **Reverse**, and submit the pre-filled reversal entry (`reversesEntryId`). This zeroes out the mistake on both accounts while keeping the audit trail intact.
3. **To fix a wrong bank statement label:** On **Lines** or **Review**, change the label (or click **Unlabel**). TrueTally automatically replaces the derived entry for that statement line.
4. **To remove a test statement upload:** On **Import**, click **Undo import** on that document.
