# How do I label EMI credits and interest debits in a loan account?

Category: Loans & EMIs
Tags: loan, car loan, emi, interest, loan interest, transfer, family support, dashboard, spending

When you import statements for a **`loan`** liability account (such as a car loan created on **Portfolio -> Accounts**), you will see monthly **EMI credits** (reducing what you owe) and **interest debits** (increasing what you owe).

*(Note: A **`Loan`** (`loan`) account on **Accounts** tracks money **you owe** to a bank or person. Money **others owe you** is tracked separately on **Portfolio -> Loan parties** `/loans`.)*

### 1. Interest debit (charged by the bank)
1. Open **Everyday -> Review -> All lines** (`/lines`) and click **Label** on the interest debit line.
2. Set **Entry kind** to **Spend**.
3. Set **Category** to **Loan interest** (a **Need** expense category).
4. Click **Save label**.

### 2. EMI credit (money coming into the loan)
How you label the EMI credit on **Review -> All lines** (`/lines`) depends on whose bank account paid it and whether you import that account:

- **Paid from your own imported bank account:**
  - Label **both** the bank debit and the loan credit as **Transfer** with **Target account = `Transfers in transit (default)`**, then **Pair** them on **Review -> Transfers & loans** (or with the **Pair** buttons) as **Own account**.
- **Paid from your own unimported bank account:**
  - Label the loan credit as **Transfer** and pick **Target account = that bank account**.
- **Paid by someone else (for example, a parent's account that is not imported):**
  - **Do not** leave it in `Transfers in transit (default)`, or an unmatched balance will stay stuck in transit forever.
  - **If you do not owe them back (family support / gift):** Label as **Income -> Other income**.
  - **If you will repay them later:** Open **Portfolio -> Accounts** (`/accounts`), click **Add account**, create a separate **Loan** account (e.g. `Loan from Father`, opening balance `0.00`), label the loan EMI credit as **Transfer -> Target account = `Loan from Father`**, and later label your repayment from savings as **Transfer -> Target account = `Loan from Father`**.

---

### Concrete example (including Spending dashboard impact)
Suppose your car loan is in your name at **`-₹5,00,000`**, your own salary is **`₹1,00,000`**, your father pays a **`₹15,000`** EMI (no repayment expected), and the bank charges **`₹3,500`** interest:

1. **EMI credit (`+₹15,000`):** **Income -> Other income**
   - Car loan balance moves from `-₹5,00,000` to `-₹4,85,000`.
   - **Income base** on **Dashboard** (`/`) and **Spending** (`/spending`) becomes **`₹1,15,000`** (`₹1,00,000` salary + `₹15,000` Other income).
2. **Interest debit (`-₹3,500`):** **Spend -> Loan interest**
   - Car loan balance moves from `-₹4,85,000` to `-₹4,88,500`, matching your statement.
   - **Need** and **Total spend** include **`₹3,500`** under **Loan interest** (while principal repayment is never counted as spending).
