# How do Months, statement coverage, exemptions, closing, and the session timer work?

Category: Months & Closing
Tags: months, close month, coverage, checklist, exemption, dormant card, changed after close, reopen, session timer, 30 minutes

TrueTally tracks statement coverage per account and lets you close each month intentionally once all spending accounts are covered and checked (**Everyday -> Months**, `/months`).

---

### 1. Monthly close routine (target: <= 30 minutes)
1. **Upload statements (`Everyday -> Import`, `/import`):**
   - Dropping your first file automatically starts an **Import session** timer if none is running.
   - Commit statements for your active **Savings** and **Credit card** accounts.
2. **Review & pair (`Everyday -> Review`, `/review`):**
   - Check **Unknown payees** (create rules or label), clear unlabelled outflows in **All lines**, and confirm or pair **Transfers & loans**.
3. **Select the month (`Everyday -> Months`, `/months`):**
   - Use the **Month picker** in the top bar (or click a month under **Tracked months**) to select the month you are closing.
4. **Check `Close checklist`:**
   - **Which accounts gate closing?** Only **Spending accounts** (`Savings` and `Credit card`) block closing. Investment, US broker, FD, RD, EPF, PPF, and Loan party accounts do not gate month close.
   - **Account statuses:**
     - `covered` (green): Committed statements cover through the last day of the month (`coveredTo >= month end`).
     - `exempt` (neutral): Marked exempt for this cycle.
     - `gap` (amber): Missing statement coverage through month-end (shows exact missing date range).
   - **Balance match column (`Ledger` vs `Statement`):**
     - If an account has a statement ending on the **exact last day of that month**, TrueTally compares **Ledger** balance vs. **Statement** closing balance to the exact paisa (`Matches` in green vs. `Mismatch` in red).
     - If a credit card ends mid-month (e.g. the 5th), this column shows `—`; import the next billing cycle ending on or after the last day of the month to mark it `covered`.
   - **Summary line:** Displays `Unlabelled ₹X (Y%, N lines)` and `Pending transfers: N` so you can verify completeness before closing.
5. **Handle dormant cards (`Exempt`):**
   - If a credit card had zero activity and the bank did not issue a statement for that cycle, type a reason in the **Exemption** box on that row (or leave the default `"No statement this cycle"`) and click **Exempt**.
6. **Click `Close month`:**
   - If any spending account still has `gap`, closing is blocked with `month_not_covered`.
   - Once all spending accounts are `covered` or `exempt`, click **Close month**. TrueTally marks the month `closed`, stops any open **Import session**, and records the session duration.

---

### 2. What happens if you import into an already-closed month?
- In **Import -> Preview**, TrueTally warns: `Overlaps closed month YYYY-MM. Committing will reopen that month.`
- If you proceed and click **Commit import**, the month automatically transitions from `closed` to **`changed_after_close`** (`Month changed after close` badge appears on **Months** and **Dashboard -> Review queue**).
- After reviewing the new rows, open **Everyday -> Months** and click **Close month** again to re-seal it.

---

### 3. Account coverage & Import session timer
- **Account coverage card (bottom left):** Shows every account's `Covered to` date and a `Next` hint (e.g. `Import from DD MMM YYYY` or `Cycle day N; no statement imported`).
- **Tracked months card (bottom right):** Lists every month with its state (`open`, `closed`, `changed_after_close`) and close timestamp; click any month name to jump to its checklist.
- **Monthly session duration trend:** Tracks how long each monthly close session took against the **30-minute** target (`<= 30 min` shown in primary color; `> 30 min` in amber). You can also control the timer manually using **Start session** / **End session** at top right of `/months`.
