# When transferring money from Account 1 to Account 2, how do I label the debit and credit, and what does Pair do?

Category: Transfers & Pairing
Tags: transfer, pair, transfers in transit, card payment, loan, staging tray

### How to label the debit and credit
The right label depends on whether you import statements for `Account 2`:

#### Case A: You import statements for **both** accounts (e.g. two bank savings accounts)
- **Debit on `Account 1`:** Open **Everyday -> Review -> All lines** (`/lines`), click **Label** on the debit row, set **Entry kind** to **Transfer**, and leave **Target account (optional)** as **`Transfers in transit (default)`**, then click **Save label**.
- **Credit on `Account 2`:** Click **Label** on the credit row, set **Entry kind** to **Transfer**, and leave **Target account (optional)** as **`Transfers in transit (default)`**, then click **Save label**.
- **Why:** Both statements bring their own half (`-₹X` on `Account 1` + `+₹X` on `Transfers in transit`, and `+₹X` on `Account 2` + `-₹X` on `Transfers in transit`), so `Transfers in transit` nets back to `₹0.00`. Do **not** pick `Account 2` directly if you also import `Account 2`'s statement, or you will count the move twice.
- **Credit card bill payments:** When you import both bank and credit card statements, label both sides with **Entry kind = Card payment** (they net through `Card payments in transit`). Note that CRED payments (`CRED` / `cred.`) are auto-ruled as **Card payment** on debits.

#### Case B: You do **not** import statements for `Account 2` (e.g. RD, FD, Cash, Investment, or a friend's Loan party account)
- **Debit on `Account 1`:** Open **Review -> All lines** (`/lines`), click **Label**, set **Entry kind** to **Transfer** (or **Investment** for MF/broker transfers), and choose **Target account (optional) = `Account 2`** (click **Show all accounts** if an FD/RD is outside its opening/maturity window). Click **Save label**.
- This posts `-₹X` on `Account 1` and `+₹X` on `Account 2` directly, with nothing left in transit.

---

### How to Pair in the UI (two ways)
1. **Confirm suggested pairs (`Everyday -> Review -> Transfers & loans`, or `/transfers`):**
   - Look under the **Suggested** filter tab for pairs TrueTally detected automatically.
   - Click **Confirm** to accept a pair, or **Reject** to dismiss a false match (rejected pairs are never suggested again).
   - You can also click **Pair by hand**, search outflows/inflows, choose **Link kind**, and click **Confirm link**.
2. **Pair directly from the lines table (`Review -> All lines`, `/lines`):**
   - Make sure both lines are already classified (the **Pair** button is disabled on `unclassified` rows).
   - Click **Pair** on the debit row and **Pair** on the credit row (across any dates or filter changes). Alternatively, select multiple rows with checkboxes and click **Apply & stage to pair** or **Stage to pair**.
   - Both lines appear in the **Pair / settle staged lines** tray at the top. Choose **Link kind** (`Own account`, `Card payment`, `Investment`, `LRS`, `Loan given`, or `Loan repaid`), optionally adjust **Matched amount** for partial loan settlements, and click **Confirm pairing**.

---

### What **Pair** does
1. **Links both halves in `transfer_links`:** Matches the outflow on `Account 1` to the inflow on `Account 2` (auto-confirmed on matching UPI reference within ±7 days, **Suggested** on equal amount within ±3 days or ±45 days for card payments, or **Manual** when paired by hand).
2. **Resolves month-close checks without double-posting:** Confirming a pair marks both lines **Paired** and clears pending-transfer counts on **Everyday -> Months** (`/months`) without creating duplicate postings.
3. **Tracks partial loan repayments:** Pairing a `money_lent` loan outflow with one or more partial repayment credits updates **Unsettled loan advances** and **Open loans** accurately.
