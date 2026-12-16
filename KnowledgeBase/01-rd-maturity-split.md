# How do I split an RD maturity credit (principal + interest)?

Category: Deposits (FD / RD)
Tags: rd, fd, maturity, interest, transfer, split

Label the maturity credit line on your bank statement as **Transfer**, then switch to **Split** and create two rows that add up to the full bank credit:

1. **Principal → RD account** (`Account` row): the principal amount returning from the RD (for example, `₹50,000.00`).
2. **Interest → Interest** (`Category` row): the interest earned (for example, `₹3,000.00`).

### How the money lands
For a `₹53,000.00` maturity credit into savings (`₹50,000.00` principal + `₹3,000.00` interest):
- **Parent bank account:** receives the full **`+₹53,000.00`**.
- **RD account:** drops by **`-₹50,000.00`** (principal only), bringing its balance down to `₹0.00` so it shows **Ready to archive**.
- **Interest (income category):** records **`₹3,000.00`** of income in Spending/Analytics (not subtracted from your parent account or RD).

### Rules to remember
- At least one split row must target an **account** (the deposit account).
- Income-category splits are allowed only on a **credit** line labelled **Transfer** (never on debits, investments, or card payments).
- Once the RD balance reaches `₹0.00` and the maturity date has arrived, you can turn on **Archived** on the **Accounts** page.
