# When transferring money from Account 1 to Account 2, how do I label the debit and credit, and what does Pair do?

Category: Transfers & Pairing
Tags: transfer, pair, transfers in transit, card payment, loan

### How to label the debit and credit
The right label depends on whether you import statements for `Account 2`:

#### Case A: You import statements for **both** accounts (e.g. two bank savings accounts)
- **Debit on `Account 1`:** Label as **Transfer**, and leave **Target account** as **`Transfers in transit (default)`**.
- **Credit on `Account 2`:** Label as **Transfer**, and leave **Target account** as **`Transfers in transit (default)`**.
- **Why:** Both statements bring their own half (`-₹X` on `Account 1` + `+₹X` on `Transfers in transit`, and `+₹X` on `Account 2` + `-₹X` on `Transfers in transit`), so `Transfers in transit` nets back to `₹0.00`. Do **not** pick `Account 2` directly if you also import `Account 2`'s statement, or you will count the move twice.
- *(For credit card bill payments when you import both bank and card statements, label both sides as **Card payment**—they net through `Card payments in transit`.)*

#### Case B: You do **not** import statements for `Account 2` (e.g. RD, FD, Cash, or a `money_lent` account)
- **Debit on `Account 1`:** Label as **Transfer** and pick **Target account = `Account 2`** (posts `-₹X` on `Account 1` and `+₹X` on `Account 2` directly).

---

### What **Pair** does
1. **Links both halves in `transfer_links`:** Matches the outflow on `Account 1` to the inflow on `Account 2` (auto-confirmed on matching UPI reference within ±7 days, **Suggested** on equal amount within ±3 days or ±45 days for card payments, or **Manual** when paired by hand).
2. **Resolves month-close checks without double-posting:** Confirming a pair marks both lines **Paired** and clears pending-transfer items for **Months** without creating duplicate postings.
3. **Derives unclassified lines & tracks partial loan repayments:** Unlabelled lines matched automatically get their transfer/card/investment kind, and pairing a `money_lent` loan outflow with partial repayments keeps **Open Loans** accurate.
