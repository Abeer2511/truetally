# How do I split an RD maturity credit (principal + interest)?

Category: Deposits (FD / RD)
Tags: rd, fd, maturity, interest, transfer, split, archive, rollover

Label the maturity credit line on your bank statement as **Transfer**, then switch to **Split line** and create two rows that add up to the full bank credit:

1. **Principal -> RD account** (`Account` row): the principal amount returning from the RD (for example, `₹50,000.00`).
2. **Interest -> Interest** (`Category` row): the interest earned (for example, `₹3,000.00`).

---

### Step-by-step in the UI
1. In the left sidebar under **Everyday**, open **Review** (`/review`) and click the **All lines** tab (or go directly to `/lines`).
2. Filter to your bank account (or search for the maturity credit) and click **Label** (or **Edit label**) on the maturity credit row.
3. In the inline editor, click **Split line** at the top right.
4. Set **Entry kind** to **Transfer**.
5. For Split 1, set the target type to **Account**, pick your RD account (if the deposit does not appear, click **Show all accounts** next to the dropdown), and enter the principal amount (for example `50000.00`).
6. For Split 2, set the target type to **Category**, select **Interest**, and enter the interest amount (for example `3000.00`).
7. Confirm the status line reads `Remaining ₹0.00`, then click **Save splits**.
8. Next, open **Portfolio -> Accounts** (`/accounts`) and scroll to the **Deposits** table. Once the RD balance is `₹0.00` and the maturity date has passed, the status badge changes to **Ready to archive**. Click **Ready to archive** (or open the row **⋮** menu -> **Archive**) and confirm.
9. If you renewed the deposit into a new FD/RD, open the row **⋮** menu -> **Roll over** to create a fresh account for the new deposit.

---

### How the money lands
For a `₹53,000.00` maturity credit into savings (`₹50,000.00` principal + `₹3,000.00` interest):
- **Parent bank account:** receives the full **`+₹53,000.00`**.
- **RD account:** drops by **`-₹50,000.00`** (principal only), bringing its balance down to `₹0.00` so it shows **Ready to archive**.
- **Interest (income category):** records **`₹3,000.00`** of income in **Dashboard** / **Spending** (not subtracted from your parent account or RD).

### Rules to remember
- At least one split row must target an **account** (the deposit account).
- Income-category splits are allowed only on a **credit** line labelled **Transfer** (never on debits, investments, or card payments).
- Once the RD balance reaches `₹0.00` and the maturity date has arrived, you can turn on **Archived** on the **Accounts** page.
