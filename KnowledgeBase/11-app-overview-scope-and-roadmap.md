# What is TrueTally, what does it support today, and what is out of scope?

Category: Navigation & Workspace
Tags: overview, scope, features, roadmap, non-goals, out of scope, privacy

TrueTally is a **single-owner, local-first personal finance ledger** that runs on your Windows computer. It turns imported financial statements into a double-entry ledger, lets you classify and reconcile every transaction in plain English, and computes spending, investments, and net worth without ever hiding unlabelled money.

---

### Core principles
- **Single-owner and private:** There are no multi-user logins or family tenancy. Your database, logs, keys, and encrypted backups live locally inside a restricted Windows service account (`truetally-svc`) on your machine.
- **Nothing is live:** TrueTally never connects to bank APIs, Account Aggregator, SMS, email, or live stock price feeds. Numbers change only when you import a statement or enter something yourself.
- **Light theme only:** TrueTally uses a light frosted-glass interface with high contrast and exact Indian rupee grouping (`₹1,23,456.00`).
- **Exact money math:** Every posted ledger entry sums to `₹0.00` (enforced by SQL triggers), statement lines are immutable once imported, and posted entries are never silently edited (corrections use reversing entries or whole-entry re-derivation).

---

### What TrueTally supports today
- **Bank statements (deterministic local PDF parsing):** SBI Savings/Loan (`sbi_statement`) and Axis Bank Savings (`axis_statement`).
- **Credit card statements (AI text-only extraction via your private OpenAI org key + local math verification):** Axis Bank (`axis_card`), SBI Card (`sbi_card`), and ICICI Bank (`icici_card`).
- **Investments & Net worth:** CDSL CAS PDF (`cdsl_cas` via local Python `casparser`), INDmoney `.xlsx` exports (`indmoney_lrs`, `indmoney_wallet`, `indmoney_holdings`), Mutual Fund SIP linking on **Investments** (`/investments`), manual valuations, and consolidated **Net worth** (`/net-worth`).
- **Ledger & monthly workflow:** Interactive **Dashboard** (`/`), **Spending** (`/spending`), **Review** (`/review`) with unknown payee grouping, reusable counterparty rules (including fixed ₹ and percentage `%` split rules), **All lines** (`/lines`) bulk labelling & pairing tray, **Transfers & loans** (`/transfers`), **Loan parties** (`/loans`) for money owed to you, **Accounts** (`/accounts`) including FD/RD deposits and maturity tracking, **Ledger** (`/ledger`) with manual entries & reversals, **Months** (`/months`) closing checklist & session timer, **Health** (`/health`) backups & diagnostics, **Settings** (`/settings`), **Knowledge base** (`/kb`), and **Ask KB**.

---

### Planned features (not built yet)
If you ask about these, note that they are planned roadmap items rather than live screens today:
- **Payslip, Form 16 (Form No. 130), EPF passbook, and PPF statement PDF extractors (Stage 4 pending):** Even though these types appear in the **Import** type dropdown, automated parsing for them is not enabled yet and will reject with `unknown_layout`. Today, you can track EPF/PPF values using **Portfolio -> Accounts -> Manual valuations -> Record valuation**.
- **Generic bank PDF onboarding wizard & layout-diff helper (Stage 5B):** Adding new bank PDFs beyond SBI and Axis through a UI layout recipe wizard.
- **Automated Monitors (Stage 7):** Closed-month checks for 50/30/20 split, savings rate, category spikes, recurring subscriptions, card utilisation, and emergency fund.
- **Financial Adviser (Stage 8):** Versioned rule-book recommendations checked by deterministic code.
- **Deferred items (Stage 9):** OCR for scanned image PDFs, local Ollama models, reminders / `.ics` calendar exports, and mobile/phone access.

---

### Explicitly out of scope (what TrueTally will not answer or do)
TrueTally and the **Ask KB** assistant are strictly limited to using TrueTally. The following are outside scope and will be politely declined:
- Dark mode, multi-user logins, live bank/UPI connections, live stock/MF ticker feeds, or tracking depreciating gadgets as assets.
- General financial, stock-picking, mutual fund selection, or personal tax-filing advice unrelated to how TrueTally records or labels entries.
- General programming help, other finance apps, news, weather, trivia, or questions unrelated to TrueTally.
