# How do I label stock dividends and dividend tax?

Category: Income & Taxes
Tags: dividend, dividend tax, tds, withholding tax, indmoney, wallet, us stock, income, spend

Label the dividend payout and any tax deducted on it separately on **Everyday -> Review -> All lines** (`/lines`):

1. **Dividend payout (credit / money coming in):**
   - Click **Label** on the credit row.
   - Set **Entry kind** to **Income**.
   - Set **Category** to **Dividends**.
   - Click **Save label**.
2. **Dividend tax / withholding tax (debit / money going out):**
   - Click **Label** on the debit row.
   - Set **Entry kind** to **Spend**.
   - Set **Category** to **Income tax (TDS)**.
   - Click **Save label**.

*(Tip: For recurring dividend payees, click **Create rule** in **Review -> Unknown payees** or **Rules & counterparties** so future credits auto-classify as **Income -> Dividends**.)*

---

### Why dividend tax uses Spend
In TrueTally, all tax outflows use the **Spend** entry kind paired with a tax category (**Income tax (TDS)**). Because **Income tax (TDS)** is a tax category (`bucket = none`) rather than a Need or Want, it keeps your taxes tracked separately without distorting your monthly Need/Want spending totals on **Dashboard** or **Spending**.

---

### Concrete example
Suppose you receive a **`$10.00`** US stock dividend and **`$2.50`** is withheld as dividend tax:
- **Dividend (`+$10.00` credit):** **Income -> Dividends** (adds the gross dividend to **Income base**).
- **Dividend tax (`-$2.50` debit):** **Spend -> Income tax (TDS)** (records the tax paid without inflating Need/Want spending).

*(Note: For **INDmoney `wallet.xlsx`** imports, TrueTally automatically classifies `DIVIDEND` as **Income -> Dividends** and `DIVIDEND TAX` as **Spend -> Income tax (TDS)**.)*
