# How do I label stock dividends and dividend tax?

Category: Income & Taxes
Tags: dividend, dividend tax, tds, withholding tax, indmoney, wallet, us stock, income, spend

Label the dividend payout and any tax deducted on it separately:

1. **Dividend payout (credit / money coming in):**
   - **Entry kind:** **Income**
   - **Category:** **Dividends**
2. **Dividend tax / withholding tax (debit / money going out):**
   - **Entry kind:** **Spend**
   - **Category:** **Income tax (TDS)**

---

### Why dividend tax uses Spend
In TrueTally, all tax outflows use the **Spend** entry kind paired with a tax category (**Income tax (TDS)**). Because **Income tax (TDS)** is a tax category rather than a Need or Want, it keeps your taxes tracked separately without distorting your monthly Need/Want spending totals.

---

### Concrete example
Suppose you receive a **`$10.00`** US stock dividend and **`$2.50`** is withheld as dividend tax:
- **Dividend (`+$10.00` credit):** **Income → Dividends** (adds the gross dividend to **Income base**).
- **Dividend tax (`-$2.50` debit):** **Spend → Income tax (TDS)** (records the tax paid without inflating Need/Want spending).

*(Note: For **INDmoney `wallet.xlsx`** imports, TrueTally automatically classifies `DIVIDEND` as **Income → Dividends** and `DIVIDEND TAX` as **Spend → Income tax (TDS)**.)*
