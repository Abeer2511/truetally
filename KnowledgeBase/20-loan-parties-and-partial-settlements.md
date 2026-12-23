# How do I manage Loan parties, shared expenses, and partial loan repayments?

Category: Loans & EMIs
Tags: loan parties, money_lent, friend loan, family loan, partial settlement, pairing tray, matched amount, write off, cash repayment

**Portfolio -> Loan parties** (`/loans`) tracks money **others owe you** (`money_lent` accounts). Keeping these on dedicated loan-party accounts guarantees that lending money, splitting group bills, and getting repaid never inflate your personal **Spending** or **Income**.

*(Difference check: Money **you owe**—like a car loan or home loan—uses a **`Loan`** `loan` account on **Portfolio -> Accounts**, covered in Guide 07.)*

---

### 1. Organizing groups and people (`Portfolio -> Loan parties`, `/loans`)
- **Groups:** TrueTally starts with **Friend loan** and **Family loan** (plus **Ungrouped** for legacy `money_lent` accounts).
  - Click **Add group** to create a custom group (e.g. `Colleagues`).
  - Click **Rename group** on any populated group header to move everyone in that group to a new group name.
- **Adding a person:**
  1. Click **Add person** (at top right or inside any group header).
  2. Pick **Group** (or `+ New group...`), enter **Person name**, **Tracking start date**, and **Already owed to you (₹)** (usually `0.00` if tracking fresh).
  3. Click **Save person**.
- **Editing, archiving, and deleting:**
  - Click **Edit** on a person row to rename them, change their group, or adjust opening balance/date.
  - Once a person's balance reaches **`₹0.00`** (`Settled · Ready to archive`), click **Archive** (toggle **Show archived** to view or **Unarchive** later). Archiving is blocked if the balance is non-zero.
  - Unused people with zero transactions can be deleted via **⋮ -> Delete** or **Edit -> Delete person**.

---

### 2. Inspecting a person's ledger & recording cash/write-offs
1. On **Loan parties** (`/loans`), click any person's row or click **Ledger**.
2. Their passbook ledger opens below showing chronological entries, counter-accounts/categories, change (`+` lent / `-` repaid), and running balance.
3. Click **Record cash / manual entry** to post an off-statement event directly:
   - **Repayment received (cash/bank):** Reduces the person's owed balance (`-₹X`) and adds `+₹X` to your chosen Cash or Bank account.
   - **Loan given (cash/bank):** Increases the person's owed balance (`+₹X`) from your Cash or Bank account.
   - **Write off / forgive balance:** Clears unrecoverable debt (`-₹X` on the person, `+₹X` to an expense category like `Gifts` or `Other`).
4. Click **Open in full Ledger ->** to view the same account in **Everyday -> Ledger** (`/ledger`).

---

### 3. Splitting a group bill and settling partial repayments across months
Suppose you paid a **`₹1,500.00`** dinner bill (`₹500.00` yours, `₹1,000.00` owed by **Friend A**), and Friend A pays you back in two parts (`₹600.00` in November, `₹400.00` in December):

1. **Label the dinner debit (`Review -> All lines`, `/lines`):**
   - Click **Label** -> **Split line** -> **Entry kind = Spend**.
   - Split 1: **Category = Dining out**, `500.00`.
   - Split 2: **Account = Friend A**, `1000.00`.
   - Click **Save splits**. Only `₹500.00` enters your **Spending**; `Friend A` rises by `+₹1,000.00`.
2. **Label the repayment credits (`Review -> All lines`):**
   - On each incoming UPI/bank credit (`₹600.00` and `₹400.00`), click **Label** -> **Entry kind = Transfer** -> **Target account = `Friend A`** -> **Save label**. (`Friend A` drops to `₹400.00`, then `₹0.00`.)
   - *(Note: If you didn't pick `Friend A` when labelling and left it in `Transfers in transit`, pairing in Step 3 automatically re-derives the repayment against `Friend A`.)*
3. **Link partial settlements with the Pairing Tray:**
   - Click **Pair** on the original `₹1,500.00` split dinner row (note: once paired once, its button reads **Paired (+)** so you can attach additional partial repayments!).
   - Filter across November and December and click **Pair** on both `₹600.00` and `₹400.00` credit rows.
   - In the **Pair / settle staged lines** tray at top, verify **Link kind = Loan given**, verify **Matched amount** (`600.00` and `400.00`), and click **Confirm pairing**.
4. You can also inspect remaining unsettled split advances anytime under **Everyday -> Review -> Transfers & loans -> Unsettled loan advances** and click **Settle**.
