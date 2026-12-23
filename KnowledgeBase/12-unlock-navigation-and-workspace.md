# How do I unlock TrueTally, navigate the sidebar and top bar, and lock my session?

Category: Navigation & Workspace
Tags: unlock, passphrase, lockout, sidebar, top bar, month picker, ask kb, lock, navigation, routes

TrueTally protects your financial data behind an unlock passphrase and organizes every feature into three quiet sidebar groups plus a sticky top bar.

---

### 1. Unlocking TrueTally
When TrueTally is locked, all ledger screens and data routes are blocked until you unlock:
1. Open TrueTally in your browser (`http://127.0.0.1:7410` for your live service; `http://localhost:5173` in local development).
2. Type your passphrase into the **Passphrase** box. Click the eye icon (**Show passphrase** / **Hide passphrase**) if you want to verify what you typed.
3. Click **Unlock**. Every unlock takes you directly to **Dashboard** (`/`).

#### Lockout and inactivity timeout rules
- **5-attempt lockout:** Entering 5 wrong passphrases locks unlocking for **5 minutes** (`too_many_attempts`). The screen shows the exact time you can try again.
- **Auto-lock on inactivity:** Your browser session automatically locks after **30 minutes** of inactivity by default (configurable between `5` and `240` minutes under **System -> Settings -> Auto-lock timeout (minutes)**).
- **Browser cookie:** Closing the browser ends the session (`HttpOnly`, `SameSite=Strict`, no persistent expiry).
- **Development vs. Production:** In local development mode against LocalDB, the passphrase is `dev`. In production on port `7410`, only your owner passphrase (set with `--task set-passphrase`) works.

---

### 2. Sidebar navigation (3 groups)
On desktop, the left sidebar groups every main screen:
- **Everyday:**
  - **Dashboard** (`/`): Monthly cashflow cockpit, 50-dot allocation grid, clickable metric drawers, 6-month chart studio, review queue, open loans, and recent ledger entries.
  - **Import** (`/import`): Drop zone, preview tabs, commit/undo, extraction review panel, and uploaded documents history.
  - **Review** (`/review`): Five-tab workspace (`Unknown payees`, `Transfers & loans`, `Decide later`, `Rules & counterparties`, `All lines`).
  - **Ledger** (`/ledger`): Filterable double-entry ledger, manual entry form, and one-click reversals.
  - **Months** (`/months`): Monthly close checklist, coverage exemptions, tracked months history, and session duration timer.
- **Portfolio:**
  - **Accounts** (`/accounts`): Bank accounts, credit cards, FD/RD deposits, insurance policies, loan metadata, and manual valuations.
  - **Investments** (`/investments`): Mutual funds, stocks & ETFs, bonds, US stocks, NPS holdings, snapshot history, and SIP tracking.
  - **Net worth** (`/net-worth`): Consolidated assets, liabilities, unrealised gains, and latest valuation snapshots as of any date.
  - **Loan parties** (`/loans`): Grouped people who owe you money (`Friend loan`, `Family loan`, custom groups) with individual passbook ledgers.
- **System:**
  - **Health** (`/health`): 8 system checks (shows an **Attention** badge in the sidebar whenever any check is warning or down), backups, external copy confirmation, diagnostic bundle, and reset.
  - **Knowledge base** (`/kb`): Searchable in-app guides and interactive PDF unlock command builder.
  - **Settings** (`/settings`): OpenAI model, Ask KB Vector Store ID, token limit, CAS Python path, 50/30/20 split targets, auto-lock timeout, and backup mirror folder.

On narrow screens or mobile widths, click the menu button (**Open navigation**) in the top-left corner of the top bar to slide open the navigation drawer.

*(Additional direct links open `/spending` for full multi-month spending breakdowns, `/transfers` for standalone Transfers & loans, and `/lines` for standalone All lines.)*

---

### 3. Sticky top bar (available on every page)
- **Month picker** (left): Click **Previous month** (`<`), **Next month** (`>`), or click the month button itself to open the calendar year/month grid. Changing the month updates **Dashboard** and **Months**.
- **Last import** (right, wide screens): Shows when your last statement was committed; click to jump to **Import**.
- **Last backup** (right, wide screens): Shows when your last backup completed (highlighted amber if none yet); click to jump to **Health**.
- **Ask KB** button: Opens the right-hand **Ask KB** AI chat drawer from any screen without leaving your current page. Click **New chat** inside the drawer to reset the conversation, or press `Escape` to close.
- **Lock** button: Immediately locks your session and returns to the **Unlock** screen.
