# How do counterparty rules, classification precedence, and automatic split rules work?

Category: Review & Rules
Tags: counterparty, rules, precedence, auto-label, split rules, percentage, exact amount, priority, effective date, retire

Counterparty rules let TrueTally automatically classify recurring merchants, employers, transfers, and shared bills without touching your manual overrides.

---

### 1. Classification precedence (who wins?)
For every statement line, TrueTally resolves classification in this strict order:
1. **Manual label or manual split** — always wins over everything else.
2. **Active counterparty rule** — lowest **Priority** number wins (`10` beats `100`); if two rules tie on priority, the newer rule wins.
3. **Confirmed transfer link** — automatically classifies unlabelled lines that were paired as `transfer`, `card_payment`, `investment`, or a loan advance/repayment.
4. **Built-in parser classification** — INDmoney Wallet cashflows (`COMMISSION`, `DIVIDEND`, `DIVIDEND TAX`, `WALLET ADJUSTMENT`) and INDmoney LRS (`LRS-DEP`/`LRS-WDR`) auto-classify cleanly.
5. **Unclassified** (`Unlabelled`).

#### Built-in system rules (created automatically)
- **ATM:** `channel = atm` -> `Spend` -> **Cash, not itemised** (`Want`).
- **CRED:** `name_prefix = CRED` (Debits only) and `vpa_prefix = cred.` -> `Card payment`.

---

### 2. Step-by-step: Creating a counterparty rule
You can create a rule either from **Everyday -> Review -> Unknown payees** (click **Create rule** on any group, which pre-fills the guess) or from **Review -> Rules & counterparties -> Create rule** (standalone).

#### Step 1: Counterparty & default classification
- Choose **New counterparty** (or **Existing counterparty** to attach another match pattern to an existing payee).
- For a new counterparty, enter:
  - **Display name** (e.g. `Netflix`, `Employer Co`, `Grocer`).
  - **Counterparty kind:** `Merchant`, `Person`, `Own account`, `Employer`, `Government`, `Institution`, or `Other`. *(Important: Setting **Employer** with **Income** routes salary credits through `Salary clearing`!)*
  - **Default entry kind:** `Spend`, `Income`, `Refund`, `Transfer`, `Card payment`, or `Investment`.
  - **Default category** and optional **Bucket override** (`Category default`, `Need`, `Want`).
  - **Own account:** Available when `Counterparty kind = Own account` (auto-targets `cash` or `money_lent` accounts).

#### Step 2: Match condition
- **Match field:** `VPA prefix`, `VPA exact`, `Name prefix`, `Name contains`, `Description contains`, `Reference exact`, or `Channel`. (Comparisons are case-insensitive.)
- **Pattern:** The substring, prefix, or exact value to match.
- **Account scope:** `Any account` or restrict to one account.
- **Direction:** `Any`, `Debit (out)`, or `Credit (in)`.
- **Exact amount (optional):** Lock the rule to one exact rupee amount (e.g. `499.00`), or leave blank for any amount.
- **Priority (lower wins):** Default `100`. Use a smaller number like `50` when one specific rule (like an exact amount) should override a broader rule for the same merchant.
- **Applies from:** Tick **All past data** to re-derive matching historical lines, or uncheck and pick a start date so earlier history stays untouched.

#### Step 3: Optional automatic split rules
Tick **Split matching lines across multiple categories / loan accounts** to automatically split recurring shared expenses or multi-part bills:
- **Strict rule on split modes:**
  - If **Exact amount (optional)** is **blank**, you can **only** choose **By percentage (%)** (`Exact amounts (₹)` is disabled). Percentages must sum to `100.00%`. TrueTally computes exact paise on every matched line using largest-remainder rounding.
  - Enter an **Exact amount (optional)** lock (e.g. `500.00`) to unlock **Exact amounts (₹)** splits. Fixed amounts must sum to that exact locked amount.
- Use **Split helper** (**Equal ÷ N** or **Apply shares**) to calculate percentages or ₹ amounts, add rows with **Add split line**, and pick `Category` or `Account / Loan party` targets.
- *Example 1 (Fixed lock):* `₹500.00` streaming plan with `Exact amount = 500.00` -> `₹100.00` **Subscriptions** + `4 x ₹100.00` **Friend loan** accounts.
- *Example 2 (Variable bill):* Shared electricity bill with no amount lock -> `50.00%` **Utilities** + `50.00%` **Friend A**.

#### Step 4: Preview impact and Save
1. Click **Preview impact** to inspect **every matching line** in an embedded editable table before saving. It also shows how many lines have manual labels that will still win (`overriddenByManual`). You can bulk-label any exceptions right inside the preview!
2. Click **Save rule**. TrueTally saves the rule and immediately re-derives affected lines.

---

### 3. Retiring a rule
In **Review -> Rules & counterparties**, click **Retire** on any active rule. Retiring stops future matching and immediately re-derives affected lines (reverting non-manually-labelled lines to lower-priority rules or `Unclassified`). Expand **Retired rules** below the table to inspect historical retired rules.
