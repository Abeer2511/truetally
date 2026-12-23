# How do I review, filter, label, bulk-edit, split, and pair lines?

Category: Review & Rules
Tags: review, all lines, filter, label, split, split helper, bulk label, decide later, unlabel, pair, source preview

Your transaction classification workspace lives at **Everyday -> Review** (`/review`) and **All lines** (`/lines`).

---

### 1. The 5 tabs on `Everyday -> Review` (`/review`)
1. **Unknown payees:** Automatically groups unlabelled lines (by VPA prefix -> name prefix -> mandate ref), sorted largest total first. Each card shows sample rows, totals (`Out` / `In`), a **Create rule** button, a **Decide later** button (parks the group's sample lines out of the queue), and a source file icon (`i`) on each sample row.
2. **Transfers & loans:** Embedded view of **Open loans & counterparty balances**, **Unsettled loan advances**, suggested/unmatched/confirmed transfer links, and **Pair by hand**.
3. **Decide later:** Shows lines you temporarily flagged as `Decide later` so you can revisit them once you have context.
4. **Rules & counterparties:** View, sort, create, or retire counterparty rules and browse active counterparties.
5. **All lines:** Opens the full line table defaulted to `Label state = Unlabelled` (you can switch it to `Any`, `Manual`, `Decide later`, or `Ruled`).

---

### 2. Using the shared filter bar (`LineFilterBar`)
Your filter settings stay synced as you switch between **Unknown payees** and **All lines**:
- **Accounts:** Multi-select checkbox dropdown (click **Show all accounts** inside the menu to reveal hidden deposits and loan parties).
- **Polarity:** `All directions`, `Debit (out)`, or `Credit (in)`.
- **Label state** (on **All lines**): `Any`, `Unlabelled`, `Manual`, `Decide later`, or `Ruled`.
- **From date / To date** and **Min amount / Max amount**.
- **Narration / VPA contains:** Type a search term and click **Add contains term** to chain multiple terms with `&& (AND)` or `|| (OR)` boolean logic (an Expression preview shows how clauses group).
- **Reset:** Clears filters back to defaults.
- **Sortable columns:** Click **Date**, **Account**, **Description**, **Amount**, or **Classification** column headers to sort ascending/descending.

---

### 3. Single-line labelling & splitting
1. Click **Label** (or **Edit label**) on any row to expand the inline editor.
2. Choose **Single label** or **Split line** at top right:
   - **Direction safety:** Debits (outflows) cannot be labelled **Income** or **Refund**; Credits (inflows) cannot be labelled **Spend**.
   - For **Spend / Income / Refund:** Pick **Category**, optional **Bucket** override (`Need` or `Want`), optional **Note**, and optional **Decide later**.
   - For **Transfer / Investment:** Pick optional **Target account** (leave as `Transfers in transit (default)` when you import statements for both accounts; pick the destination directly when you don't import it).
3. **Splitting a line (`Split line`):**
   - Click **Add split row** so you have rows targeting `Category` and/or `Account`.
   - Use **Split helper** to speed up math: click **Equal ÷ N** for equal shares, or enter ratios/percentages (like `2:1:1` or `60, 40`) and click **Apply shares**—TrueTally apportions exact paise automatically.
   - Check the bottom status until it turns green (`Remaining ₹0.00`), then click **Save splits**.
   - *Tip:* On a **Spend** split, `Account` rows pick from your **Loan parties** (`money_lent`) so shared bills split cleanly between your category and friends! On a **credit Transfer** split (like an RD maturity), `Category` rows allow `Income` categories (like **Interest**).
4. **Reverting a manual label:** Click **Unlabel** on the row (or **Clear manual label** inside the editor). This removes your manual override so the line reverts to any matching counterparty rule or `Unclassified`.

---

### 4. Bulk labelling and the Pairing Tray
1. Tick the checkboxes next to two or more rows (or tick the header checkbox to select all visible rows).
2. A **Bulk label** bar appears above the table with **Clear selection**, **Entry kind**, **Category** (or **Target account (optional)** for Transfers/Investments), **Bucket override**, and **Decide later**.
3. Click **Apply to selected** to classify all picked rows at once.
   - If you were viewing `Unlabelled` lines, click **Show in Any** in the green status banner to view them again, or click **Stage to pair**.
   - Alternatively, click **Apply & stage to pair** to classify and immediately pin them into the **Pair / settle staged lines** tray.
4. **Pairing from the table:** Click **Pair** on any classified outflow and any classified inflow (across different months or filters—your tray stays open while you search!). In the **Pair / settle staged lines** tray, confirm **Link kind** and optional **Matched amount**, then click **Confirm pairing**. *(Note: **Pair** is disabled on `Unclassified` rows and on already 1-to-1 confirmed rows; lines with `money_lent` splits show **Paired (+)** so you can attach additional partial repayments.)*

---

### 5. Inspecting the original statement row
Hover or click the info icon (**Source document info**) on any line in **All lines** or **Unknown payees** and click the filename pill to open the **Import Preview** popup with that exact statement line highlighted.
