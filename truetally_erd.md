# truetally — entity relationship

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
    string password_hash
    string name
  }
  CATEGORIES {
    uuid id PK
    uuid user_id FK
    string name
    string kind
  }
  TRANSACTIONS {
    uuid id PK
    uuid user_id FK
    uuid category_id FK
    uuid import_batch_id FK
    string type
    decimal amount
    date date
    string counterparty
  }
  IMPORT_BATCHES {
    uuid id PK
    uuid user_id FK
    string filename
    timestamp imported_at
  }
  TRANSFER_LINKS {
    uuid id PK
    uuid out_transaction_id FK
    uuid in_transaction_id FK
    decimal matched_amount
  }
```

## Entities

### users
One row per person using the shared instance.

| Field | Type | Notes |
|---|---|---|
| id | uuid PK | |
| email | string | unique, used for login |
| password_hash | string | bcrypt hash |
| name | string | display name |

### categories
User-defined labels (groceries, rent, salary, etc.), separate from the income/expense/transfer distinction.

| Field | Type | Notes |
|---|---|---|
| id | uuid PK | |
| user_id | uuid FK → users.id | |
| name | string | e.g. "groceries" |
| kind | string | `income` \| `expense` — for grouping in reports |

### transactions
The core ledger. `type` is what makes the netting work.

| Field | Type | Notes |
|---|---|---|
| id | uuid PK | |
| user_id | uuid FK → users.id | |
| category_id | uuid FK → categories.id | nullable |
| import_batch_id | uuid FK → import_batches.id | nullable, set only for imported rows |
| type | string | `INCOME` \| `EXPENSE` \| `TRANSFER_OUT` \| `TRANSFER_IN` |
| amount | decimal | always positive; sign is implied by `type` |
| date | date | |
| counterparty | string | who paid you / who you paid |

Reports sum only `INCOME` and `EXPENSE` rows. `TRANSFER_OUT` / `TRANSFER_IN` are excluded from totals by definition.

### import_batches
Groups every row created by one CSV upload, so a bad import can be found and deleted as a unit.

| Field | Type | Notes |
|---|---|---|
| id | uuid PK | |
| user_id | uuid FK → users.id | |
| filename | string | original uploaded file name |
| imported_at | timestamp | |

### transfer_links
Closes the loop on a loan: links the `TRANSFER_OUT` row to the `TRANSFER_IN` row that settled it. v1: created manually by the user picking both rows. A transfer_out with no linking row is an open (outstanding) loan.

| Field | Type | Notes |
|---|---|---|
| id | uuid PK | |
| out_transaction_id | uuid FK → transactions.id | must be `TRANSFER_OUT` |
| in_transaction_id | uuid FK → transactions.id | must be `TRANSFER_IN` |
| matched_amount | decimal | supports partial repayments |