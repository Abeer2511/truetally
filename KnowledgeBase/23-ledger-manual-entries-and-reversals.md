# How do I inspect the Ledger, read signs, add manual entries, and reverse mistakes?

Category: Ledger & Fixes
Tags: ledger, postings, double entry, signs, manual entry, reverse, audit trail, adjustment, filters

**Everyday -> Ledger** (`/ledger`) shows every posted double-entry transaction in TrueTally—both entries automatically derived from imported bank/card statements and entries you created manually.

---

### 1. Ledger immutability (why there is no Edit or Delete)
TrueTally enforces accounting integrity directly in SQL Server triggers:
- **Every posted entry must sum to `₹0.00`** across its postings (and have at least 2 postings).
- **Statement lines and posted entries cannot be edited or deleted directly.**
- **To change a statement transaction's classification:** Never add a manual adjustment—go to **Everyday -> Review -> All lines** (`/lines`) and click **Edit label** or **Unlabel**. TrueTally atomically replaces the derived entry.
- **To fix a wrong manual entry:** Use the **Reverse** button on **Ledger** (see Section 4 below).

---

### 2. Filtering the Ledger
Filters on **Ledger** persist even as you switch to other pages:
- **Account:** Pick an everyday account, or click **Show all accounts** above the dropdown to include FD/RD deposits and Loan parties (`money_lent`). *(Tip: Clicking any account row on **Portfolio -> Accounts** jumps straight here pre-filtered to that account.)*
- **Category:** Filter by any income, expense, tax, equity, or suspense category.
- **Kind:** `All kinds`, `Spend`, `Income`, `Transfer`, `Card payment`, `Investment`, `Refund`, `Opening balance`, `Adjustment`, or `Unclassified`.
- **From / To:** Inclusive date range.
- Click **Reset filters** to clear all active filters.

---

### 3. Understanding signs on postings (`D-052`)
Each row in **Ledger** displays its date, origin (`Statement` or `Manual`), description, kind badge, and its individual posting chips:
- **Positive (`+`):** Increases an **Asset** (bank balance, investment, money lent) or an **Expense** (spending category).
- **Negative (`-`):** Decreases an asset, or increases a **Liability** (credit card debt, loan owed), **Income**, or **Equity** (`Opening balance`).
- Together, all postings inside any single entry always add up to **`₹0.00`**.

---

### 4. Creating a manual entry (`New manual entry`)
Use manual entries for cash/off-statement events, manual opening adjustments, or breaking out bundled fees:
1. Open **Everyday -> Ledger** (`/ledger`) and click **New manual entry** at top right.
2. Fill in **Entry date**, **Kind** (`Adjustment`, `Spend`, `Income`, `Transfer`, or `Opening balance`), and **Description**.
3. Edit the posting rows (click **Add posting** if you need more than 2 rows):
   - Choose **Target type** (`Account` or `Category`). Click **Show all accounts** above the dropdown if picking a deposit or loan party.
   - Select the **Account** or **Category**.
   - Enter the **Signed amount** (for example `-500.00` on `SBI Savings` and `500.00` on `Bank and card fees`).
   - Add an optional **Memo**.
4. Watch the **Posting sum** indicator at the top right of the form—it turns green when the sum equals **`₹0.00`**.
5. Click **Post entry**.

#### Kind rules for manual entries
- **Spend:** Requires at least one negative (money-out) account posting and positive expense/tax category posting(s) (or positive `money_lent` account postings).
- **Income:** Requires positive account posting(s) and negative income category posting(s) (or `Salary clearing`).
- **Transfer:** Requires at least 2 account postings (only negative income category postings are permitted for deposit maturity interest splits).
- **Adjustment:** Allows any balanced combination of accounts and categories (always audited).

---

### 5. Reversing a mistaken manual entry
1. Open **Everyday -> Ledger** (`/ledger`) and locate the entry you want to undo.
2. Click **Reverse** on the right side of that row.
3. TrueTally opens the **Manual entry** form pre-filled with:
   - `Kind = Adjustment`
   - `Description = Reversal of #<id>: ...`
   - `Reverses entry ID` set to the original entry's ID
   - Every posting amount negated so `Posting sum: ₹0.00`
4. Review the pre-filled values and click **Post entry**. Both the original entry and the reversal stay in the audit trail, netting their effect to zero.
