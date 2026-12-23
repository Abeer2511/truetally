# What categories, 50/30/20 buckets, and clearing accounts exist in TrueTally?

Category: Review & Rules
Tags: categories, need, want, savings, 50 30 20, clearing accounts, salary clearing, card payments in transit, transfers in transit, cash

TrueTally uses one unified classification scheme across lines, rules, ledger entries, and spending charts.

---

### 1. Entry kinds
Every ledger entry has one `kind`:
- **`spend`:** Money leaving toward expenses, taxes, or split with a friend (`money_lent`).
- **`income`:** Salary, interest, dividends, cashback, or other income.
- **`refund`:** Expense credit returning into an account (reduces spending in that expense category).
- **`transfer`:** Moving money between your own accounts (or maturity credits / friend loan advances & repayments).
- **`card_payment`:** Paying a credit card bill (routes through `Card payments in transit` when both bank and card statements are imported).
- **`investment`:** Moving money into an investment, mutual fund, or US broker account.
- **`opening_balance`:** Initial balance entry created automatically when adding/editing an account's opening balance.
- **`adjustment`:** Manual ledger entries and reversals.
- **`unclassified`:** Temporary state for unlabelled lines (`Unlabelled ₹X (Y%)` — always shown explicitly, never hidden inside "Other").

---

### 2. Seeded categories (exact names)

#### System categories (cannot be deleted or renamed)
- **Suspense:** `Unclassified`
- **Equity:** `Opening balance`
- **Income:** `Salary`
- **Tax (`bucket = none`):** `Income tax (TDS)`, `Professional tax`
- **Expense (`Want`):** `Cash, not itemised` (used automatically for ATM withdrawals)

#### Income categories (`bucket = none`)
- `Salary`, `Interest`, `Dividends`, `Cashback and rewards`, `Other income`

#### Expense categories — Default bucket: `Need`
- `Rent`, `Groceries`, `Utilities`, `Mobile and internet`, `Fuel`, `Local transport`, `Health and medicines`, `Insurance premiums`, `Education`, `Loan interest`, `Bank and card fees`, `Family support`

#### Expense categories — Default bucket: `Want`
- `Dining out`, `Food delivery`, `Shopping`, `Entertainment`, `Subscriptions`, `Travel`, `Personal care`, `Gifts`, `Cash, not itemised`

---

### 3. Overriding Need vs. Want & the 50/30/20 split
- Every expense category has a default bucket (`Need` or `Want`), which you can override per counterparty rule (`Bucket override`) or per individual line/split (`Bucket`).
- Taxes (`Income tax (TDS)`, `Professional tax`) use `Spend` with `bucket = none`, so they appear in total tax tracking without distorting your Need/Want percentages.
- To customize your target percentages (default `50% Need / 30% Want / 20% Savings`), go to **System -> Settings** (`/settings`) under **Budget targets, security & backups**.

---

### 4. The 3 Clearing accounts (and why they exist)
Clearing accounts temporarily hold money in transit so classifying never has to wait for both sides of a transaction to arrive:
1. **`Salary clearing`:** When a bank credit matches an `Employer` counterparty rule, it lands in `Salary clearing` (and counts as net income in analytics until a payslip reconciles gross & deductions).
2. **`Card payments in transit`:** Holds bank-to-card / CRED payments (`Card payment`) until the matching credit appears on your card statement.
3. **`Transfers in transit`:** Holds own-account transfers (`Transfer`), or LRS/Investment outflows without a chosen target account, until the other statement arrives and pairs.

*Rule:* Clearing account balances are **never** counted as Spending or Income.

---

### 5. Cash rule (`Cash, not itemised`)
- TrueTally treats an ATM cash withdrawal as **spending immediately** under **Cash, not itemised** (`Want` by default; editable per line).
- There is no cash wallet to reconcile, and **Dashboard** / **Spending** always show your **Cash share %**.
