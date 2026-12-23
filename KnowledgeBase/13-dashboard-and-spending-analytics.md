# How do I use the Dashboard and Spending analytics pages?

Category: Dashboard & Spending
Tags: dashboard, spending, allocation grid, dot matrix, cashflow, trend, breakdown, multi-month, cash share, unlabelled

TrueTally separates your quick monthly cockpit (**Everyday -> Dashboard**, `/`) from your deep multi-month spending analysis (**Spending**, `/spending`).

---

### 1. Dashboard (`Everyday -> Dashboard`, `/`)
Use the **Month picker** in the top bar to switch months.

#### Header status pills
- **Coverage badge:** **Full month covered** (green) or **Partial month** (amber) depending on whether your active spending accounts are covered through month-end.
- **As-of date badge:** Shows `As of <date>` (latest imported activity in the month), `Calculated from ledger` (when manual entries exist without statements), or `No statements imported`.
- **Unlabelled ₹X (Y%) pill:** Always visible whenever unlabelled money exists. Clicking it jumps straight to **Review -> All lines** pre-filtered to that month's date range and `Unlabelled` state.

#### Cashflow position & Allocation grid
- **Net cashflow position:** Displays `Income - Spending` for the selected month (transfers, card payments, and loans are excluded so moving money between your own accounts never inflates cashflow). Also shows **Cash share** (`ATM / Cash, not itemised` as a percentage of total spend) and the **Need / Want / Savings** proportion strip.
- **Allocation grid (50 dots, 1 dot = 2%):** Visualizes how your month's income base (or total allocated outflow if larger) splits across **Need**, **Want**, **Savings**, **Unlabelled**, and **Unspent** buffer. Hover or focus any legend row to highlight its dots, or click it to open the corresponding breakdown drawer.

#### 4 clickable metric tiles
Click any of the 4 cards (**Income**, **Spending**, **Savings**, **Open loans**) to open a slide-out **Breakdown drawer** without leaving the Dashboard:
- **Income:** Lists every income entry contributing to `Income base`; click an entry to inspect its balanced postings, or click **Open Ledger**.
- **Spending:** Shows Need, Want, Unlabelled, and ranked categories with proportional bars; click **Full spending page** to jump to `/spending`, or click the **Unclassified** box to label rows in Review.
- **Savings:** Lists investment entries posted in that month and links to **Open Investments**.
- **Open loans:** Lists unsettled personal loan parties (`money_lent`) and links to **Open Loan parties**.

#### 6-month spending studio (chart + table)
Switch between 3 views using the tabs in the card header:
- **Allocation:** Stacked Need / Want / Savings / Unclassified columns for 6 months with a dashed 6-month average line. Click any month column to switch the Dashboard to that month.
- **Trend:** Smooth curve comparing **Spending outflow** vs. **Savings**.
- **Compare:** Segmented radial gauge showing **Savings share %** for the active month alongside ranked monthly bullet rows.
- Click **Table** to expand or collapse an exact numerical table below the chart, or **Breakdown** to open `/spending`.

#### Action rail & Recent ledger entries
- **Review queue:** Shows live counts for **Unlabelled outflows**, **Pending transfers**, **Extraction reviews**, and **Month open** / **Month changed after close**, each linking directly to the screen that resolves it. When everything is clear, it shows the calm mascot **All caught up** state.
- **Open loans:** Quick summary of active friend/personal loans and **Total outstanding**.
- **Recent ledger entries:** Filter with tabs (**All**, **Spend**, **Income**, **Transfers**, **Unlabelled**) and click any row to open the **Entry details** drawer showing balanced postings (`net ₹0.00`), FX metadata (for USD lines), **View statement** preview, and **Open in Ledger**.

---

### 2. Detailed Spending page (`/spending`)
Reach `/spending` by clicking **Breakdown** on the Dashboard chart card (or **Full spending page** inside the Spending breakdown drawer).

1. **Compare multiple months:** Click the **Compare months** picker at the top right of the Spending page. Pick quick presets (**This month**, **Last 3 months**, **Last 6 months**, **Last year**) or click multiple months in the grid and click **Done**.
2. **Summary cards:** Review **Total spend**, **Income base**, **Need · Want**, **Savings & investments** (plus **Cash share**), and the **Unlabelled** alert card (with a **Review lines** link).
3. **Bucket distribution:** Displays a proportional horizontal bar and a complete category table (**Category**, **Bucket**, **Postings**, **Amount**), keeping **Unclassified (Unlabelled)** explicitly visible.
4. **6-month (or multi-month) trend:** Stacked bars (dashed amber border marks partial months) plus a month-by-month table underneath.

---

### Rules behind the numbers
- **Taxes:** `Income tax (TDS)` and `Professional tax` use `Spend` with `bucket = none`, so they appear in tax tracking without inflating Need or Want percentages.
- **Cash:** ATM withdrawals automatically count as `Cash, not itemised` (`Want` by default) immediately upon withdrawal—there is no cash wallet tracking.
- **Salary:** Bank salary credits from an `Employer` counterparty count as `Income base` immediately via `Salary clearing`.
