# TrueTally

> **Private Bank Ledger & Interpersonal Loan Netting System**  
> A bespoke financial tracker crafted with the tactile dignity of a private bank statement rather than a generic SaaS dashboard. Built for personal cash flows and clean peer loan reconciliation.

---

## 1. The Core Architectural Invariant

TrueTally enforces a strict distinction between **real personal cash flow** and **interpersonal loans/advances**:

$$\text{Net Position} = \sum \text{Income} - \sum \text{Expenses}$$

```
                   ┌───────────────────────────────────────┐
                   │          TRANSACTION TYPES            │
                   └──────────────────┬────────────────────┘
                                      │
           ┌──────────────────────────┴──────────────────────────┐
           ▼                                                     ▼
┌─────────────────────┐                               ┌─────────────────────┐
│  GENUINE CASH FLOW  │                               │ INTERPERSONAL LOANS │
├─────────────────────┤                               ├─────────────────────┤
│ • INCOME   (Moss)   │                               │ • TRANSFER_OUT      │
│ • EXPENSE  (Rust)   │                               │ • TRANSFER_IN       │
├─────────────────────┤                               ├─────────────────────┤
│ Included in totals, │                               │ Strictly EXCLUDED   │
│ monthly cash flow & │                               │ from Net Position & │
│ Net Position.       │                               │ Income / Expenses.  │
└─────────────────────┘                               └─────────────────────┘
```

- **`INCOME`**: Genuine earnings (salary, consulting fees, investments).
- **`EXPENSE`**: Personal outlays (rent, dining, provisions, subscriptions).
- **`TRANSFER_OUT`**: Funds loaned or fronted to a peer (e.g. paying for someone's dinner or booking a shared trip).
- **`TRANSFER_IN`**: Funds received back from a peer as repayment.
- **Rule**: Transfers are tracked separately in the **Loans & Netting** ledger and **never distort** your actual income, expenses, or net savings.

---

## 2. Key Features

### 🏛️ Private Bank Statement Aesthetic
- **Curated Palette**: Deep Ink (`#15130F`), Warm Parchment (`#ECE4D3`), Antique Brass (`#C2A468`), Moss Green (`#5E7A5E`), Rust Crimson (`#9C5B44`), and Slate (`#6E7A86`).
- **Editorial Typography**: High-contrast serif numbers (**Fraunces**) with strict tabular numerals (`tabular-nums`), paired with clean UI sans typography.
- **Zero Generic Shadows**: Hairline borders (`border-[rgba(236,228,211,0.08)]`), subtle grain, and understated micro-interactions.

### 📋 General Ledger (`/transactions`)
- **Full-Spectrum Filtering**: Search by merchant/memo, filter by transaction classification, and segment by category.
- **Date Range Filtering**: In-bar `From` and `To` date pickers with reactive filtering and one-click reset.
- **Amount & Date Sorting**:
  - Sort selector for *Date (Newest/Oldest)* and *Amount (Highest/Lowest)*.
  - Interactive **"Amount"** table column header with toggleable sort direction (`↓` / `↑`).
- **Multi-Row Checkbox Selection & Mass Delete**:
  - Left-aligned checkboxes on both desktop table and mobile cards.
  - Master tri-state header checkbox (*All*, *Indeterminate*, *None*).
  - Floating pill bar displaying selected count, aggregate sum, and a solid-fill **Delete ({count})** button.
- **In-UI Confirmation Modals**: Native `window.confirm` browser alerts are replaced with styled in-UI modals for both single-item and mass deletion with automatic loan unlinking notices.

### ⚡ Batch Expense Ingestion & Per-Expense Recurrence
- **Multi-Expense Modal (`BatchExpenseModal`)**:
  - Insert multiple expense rows simultaneously with dynamic row addition, duplication, and row removal.
  - Live summary ticker showing total row count, running sum in active currency, and recurring item count.
- **Per-Expense Recurrence Controls**:
  - Independent `↻ Make Recurring` toggle for each individual row.
  - Granular cadence frequencies: `DAILY`, `WEEKLY`, `BIWEEKLY`, `MONTHLY`, `QUARTERLY`, `YEARLY` (default: `MONTHLY`).
  - Subtle brass recurrence badges (`↻ MONTHLY`) rendered across ledger views.

### 🤝 Interpersonal Loans & Netting Engine (`/loans`)
- **Open Advances Ledger**: Grouped by counterparty with aging, showing who owes you and how much.
- **Unlinked Repayments Pool**: Inbound transfers awaiting reconciliation.
- **1-to-1 Matching**: Link an outbound loan to an inbound repayment (with support for partial repayments).
- **Settled Pairs Audit**: Visual ledger of reconciled loan-repayment pairs with one-tap instant unlinking.

### 💱 Multi-Currency System (Default: INR `₹`)
- Dedicated currency configuration card housed directly in **Settings**.
- Seamless conversion across:
  - **INR** (`₹`) — *Default for demo*
  - **USD** (`$`), **EUR** (`€`), **GBP** (`£`), **JPY** (`¥`), **CAD** (`CA$`), **AUD** (`AU$`), **CHF** (`CHF`)
- Persistent preference saved in `localStorage`.

### 📱 Responsive Mobile Cards (Zero Horizontal Scroll)
- On smaller viewports (`< md`), tables automatically convert into touch-friendly stacked ledger cards.
- Preserves tabular numerals, category tags, counterparty details, and quick edit/delete actions without horizontal overflow.

### 🧭 In-App Guided Onboarding Tour
- 4-step interactive modal walkthrough explaining the private bank ledger, the loan netting invariant, peer loan matching, and multi-currency settings.
- Automatically launches on first signup/login and can be replayed on demand anytime via the **"Tour"** button in the header and Settings.

### 📥 Statement CSV Ingestion (`/import`)
- 3-step import wizard: Upload CSV ➔ Map Columns (Date, Counterparty, Amount, Type, Category) ➔ Preview & Commit.
- Stores import batches to allow bulk review or rollback.

---

## 3. Data Model & Architecture

TrueTally's domain model mirrors production double-entry ledger design:

```mermaid
erDiagram
  USERS ||--o{ TRANSACTIONS : owns
  USERS ||--o{ CATEGORIES : defines
  CATEGORIES ||--o{ TRANSACTIONS : categorizes
  USERS ||--o{ IMPORT_BATCHES : uploads
  IMPORT_BATCHES ||--o{ TRANSACTIONS : creates
  TRANSACTIONS ||--o{ TRANSFER_LINKS : out_side
  TRANSACTIONS ||--o{ TRANSFER_LINKS : in_side

  USERS {
    uuid id PK
    string email
    string name
  }
  CATEGORIES {
    uuid id PK
    uuid user_id FK
    string name
    string kind "income | expense"
  }
  TRANSACTIONS {
    uuid id PK
    uuid user_id FK
    uuid category_id FK
    uuid import_batch_id FK
    string type "INCOME | EXPENSE | TRANSFER_OUT | TRANSFER_IN"
    decimal amount "always positive"
    date date
    string counterparty
    boolean isRecurring
    string recurringFrequency
    string note
  }
  IMPORT_BATCHES {
    uuid id PK
    uuid user_id FK
    string filename
    timestamp imported_at
  }
  TRANSFER_LINKS {
    uuid id PK
    uuid out_transaction_id FK "TRANSFER_OUT"
    uuid in_transaction_id FK "TRANSFER_IN"
    decimal matched_amount
  }
```

### Mock Layer Ready for Backend Integration
All mock state and business logic reside in [`apps/web/src/context/MockDataContext.tsx`](apps/web/src/context/MockDataContext.tsx) and are abstracted behind clean React hooks:
- [`useTransactions()`](apps/web/src/hooks/useTransactions.ts): Filtering, amount/date sorting, batch inserts, and batch deletions.
- [`useLoans()`](apps/web/src/hooks/useLoans.ts): Open loan tracking, unlinked repayments, link & unlink operations.
- [`useCurrency()`](apps/web/src/hooks/useCurrency.ts): Formatted tabular currency output and active currency switching.
- [`useCategories()`](apps/web/src/hooks/useCategories.ts): Taxonomies split by income vs. expense.
- [`useAuth()`](apps/web/src/hooks/useAuth.ts): User profile and session state.

Swapping to a real REST or GraphQL backend only requires updating this single context provider.

---

## 4. Project Structure

```
truetally/
├── Readme.md                    # Project documentation
├── truetally_erd.md             # Entity Relationship Specification
└── apps/
    └── web/                     # Frontend Application
        ├── index.html           # HTML5 Entry with typography preconnects
        ├── vite.config.ts       # Vite configuration (Cloudflare tunnel support)
        ├── package.json         # React 19, Tailwind v4, Lucide dependencies
        └── src/
            ├── index.css        # Custom theme tokens & font declarations
            ├── main.tsx         # React bootstrap
            ├── App.tsx          # Client routing & layout wrapper
            ├── types/           # Domain models, currency configs
            ├── context/         # MockDataContext state provider
            ├── hooks/           # useTransactions, useLoans, useCurrency, etc.
            ├── data/            # Seed ledger fixtures (including recurring entries)
            ├── components/
            │   ├── layout/      # AppLayout, Navigation, Header, Sidebar
            │   ├── ui/          # Modal, Card, Input, Select, DeleteConfirmModal, TypeDot
            │   ├── dashboard/   # HeroNetPosition, CashFlowChart, OpenLoansCard
            │   ├── transactions/# TransactionFilterBar, TransactionFormModal, BatchExpenseModal
            │   ├── loans/       # LoanSummaryCard, LinkTransferModal, SettledPairsAudit
            │   ├── import/      # CsvDropzone, ColumnMapperModal, BatchListCard
            │   └── onboarding/  # WalkthroughModal (Interactive tour)
            └── pages/
                ├── DashboardPage.tsx     # Executive financial position overview
                ├── TransactionsPage.tsx  # General ledger with filters, sort, mass delete
                ├── LoansPage.tsx         # Loan netting, matching, and settled audit
                ├── CsvImportPage.tsx     # 3-step statement upload pipeline
                ├── SettingsPage.tsx      # Currency preference, profile, walkthrough replay
                └── LoginPage.tsx         # Private sign in / sign up portal
```

---

## 5. Getting Started

### Prerequisites
- **Node.js** v18.0.0 or higher
- **npm** v9.0.0 or higher

### Installation

1. Navigate to the web application directory:
   ```bash
   cd apps/web
   ```

2. Install dependencies:
   ```bash
   npm install
   ```

3. Launch the development server:
   ```bash
   npm run dev
   ```
   The application will be running at `http://127.0.0.1:5173/`.

### Cloudflare Tunnel Support
If hosting or sharing via Cloudflare Tunnels (e.g. `*.trycloudflare.com`), Vite is configured with `server: { allowedHosts: true }` in [`vite.config.ts`](apps/web/vite.config.ts) to permit tunnel routing without blocked host errors.

### Production Build
```bash
npm run build
```
Generates an optimized bundle in `apps/web/dist` with type verification (`tsc -b`).

---

## 6. Design Tokens Reference

| Token | Hex | Role |
|---|---|---|
| **Ink** | `#15130F` | Primary deep background |
| **Surface Dark** | `#1C1914` | Card & modal surfaces |
| **Parchment** | `#ECE4D3` | Primary typography & hairline highlights |
| **Antique Brass** | `#C2A468` | Subtle accents, recurrence badges, selected items |
| **Moss Green** | `#5E7A5E` | Genuine income (`+₹`) |
| **Rust Crimson** | `#9C5B44` | Genuine expenses (`-₹`) & delete actions |
| **Slate** | `#6E7A86` | Interpersonal transfers & loan tracking |

---

## License
Private project. All rights reserved.