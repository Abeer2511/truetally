# How do I add, edit, archive, delete, or roll over accounts, deposits, and portfolio records?

Category: Accounts & Portfolio
Tags: accounts, fd, rd, deposit, maturity, archive, unarchive, delete, rollover, masked identifier, insurance, loans, manual valuation

All balance-sheet accounts and manual portfolio metadata live under **Portfolio -> Accounts** (`/accounts`) (except friend/personal loans owed to you, which live under **Portfolio -> Loan parties** `/loans`).

---

### 1. Creating an account (`Portfolio -> Accounts -> Add account`)
Click **Add account** and fill in:
- **Account name:** Descriptive name (e.g. `SBI Savings`, `Axis Flipkart`, `House Downpayment RD`). Must be unique.
- **Kind:**
  - **Savings** (`savings`): Bank savings accounts. *Gates monthly close.*
  - **Credit card** (`credit_card`): Liability card accounts. *Gates monthly close.*
  - **Loan** (`loan`): Loans **you owe** (car loan, home loan, personal loan). Enter negative opening balance if you owe money.
  - **Fixed deposit (FD)** (`fd`) and **Recurring deposit (RD)** (`rd`): Require **Maturity date** (must be after opening date); optional **Annual interest rate %**, **Principal / Monthly instalment**, and **Expected maturity amount**.
  - **Cash** (`cash`), **EPF** (`epf`), **PPF** (`ppf`), **Investment** (`investment`), **US broker** (`us_broker` — sets currency to `USD`; opening balance must be `0.00`), **Money lent** (`money_lent` — also manageable in **Loan parties**).
- **Institution:** `SBI`, `Axis`, `SBI Card`, `ICICI`, `INDmoney`, `CDSL`, `EPFO`, `PPF Bank`, or `Self / Cash`.
- **Last 4 digits (`maskedIdentifier`):**
  - **Required** (exactly 4 digits) for **Savings**, **Credit card**, **Fixed deposit (FD)**, **Recurring deposit (RD)**, and **Loan**.
  - **Optional** for Cash, EPF, PPF, Investment, US broker, and Money lent.
  - Must be **unique per institution** across both active and archived accounts (`409 conflict` otherwise). Helps TrueTally auto-match uploaded statements to the right account.
- **Opening date & Opening balance:**
  - For regular accounts: date before your first imported statement and the opening balance printed on that statement.
  - For **Credit card**: enter **First statement starts on** and **You owe (₹)** (tick **Overpaid / credit balance instead** if positive credit); TrueTally automatically stores `openingDate - 1` and negates the debt.
- Click **Save account**.

---

### 2. Editing, deleting, and archiving accounts
- **Click row -> Ledger:** Clicking any account row (outside its action buttons) jumps directly to **Everyday -> Ledger** (`/ledger`) filtered to that account.
- **Edit:** Click **Edit** on any row:
  - If the account has **no statements or transactions yet**, all fields (including **Kind**, **Institution**, **Currency**, and **Delete account**) are editable.
  - Once activity exists, **Kind**, **Institution**, and **Currency** lock, while **Name**, **Last 4 digits**, **Opening date** (must stay on or before first activity), **Opening balance**, and card/deposit details stay editable.
- **Delete:** Only unused accounts (zero statements and zero non-opening transactions) can be permanently deleted via **Edit -> Delete account** or the row **⋮ -> Delete** menu.
- **Archive / Unarchive:**
  - TrueTally requires an account balance of **exact `₹0.00`** before archiving (`account_balance_not_zero` otherwise).
  - Open **⋮ -> Archive** (or toggle **Archived** inside **Edit**) and confirm.
  - Archived accounts are hidden from everyday lists and new label dropdowns, while historical transactions and existing labels referencing them continue working.
  - Tick **Show archived** at the top right of the accounts card to view archived accounts or click **⋮ -> Unarchive**.

---

### 3. Deposits section (FD & RD maturity & rollover)
FD and RD accounts appear in the **Deposits** table on **Accounts**:
- **Status badges:**
  - `Active`: Before maturity date.
  - `Matured, balance left`: Maturity date arrived, balance is not yet `₹0.00` — label the maturity credit on **Review -> All lines** as a **Transfer** split into the deposit account (principal) + **Interest** (see Guide 01).
  - `Ready to archive`: Maturity date has arrived and balance is `₹0.00`. Click the badge (or **⋮ -> Archive**) to archive it.
- **Roll over:** When renewing a matured FD/RD, click **⋮ -> Roll over**. TrueTally opens **New account** pre-filled with the same institution/kind, `(renewed)` name, old maturity date as the new opening date, and the previous maturity/principal amount ready to customize.

---

### 4. Bottom portfolio sections on `/accounts`
Below the account tables, **Accounts** includes three manual tracking sections that feed **Net worth** (`/net-worth`):
- **Insurance policies (`Add policy`):** Record policy name, insurer, type (`Term`, `Health`, `Vehicle`, `Other`), sum assured, premium, frequency, and optional renewal date.
- **Loan details (`Add loan record`):** Record metadata (principal, interest rate `% p.a.`, start date, EMI, tenure in months, purpose) linked to a `Loan` or `Money lent` account.
- **Manual valuations (`Record valuation`):** Record dated `Current value (INR)` and optional `Cost basis` for accounts without automated statements (such as **EPF**, **PPF**, or manual assets).
