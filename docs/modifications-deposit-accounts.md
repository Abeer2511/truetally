# Antigravity instructions: FD/RD as accounts, archive toggle, maturity interest split

This guide has two turns. Paste **Turn 1**, review the diff and commit. Then paste **Turn 2**, review the diff and commit.
Paste the owner approval block at the top of both turns.

All amounts in this guide are made up. Never use real statement figures in code, tests, docs or fixtures.

---

## Owner approval (paste at the top of both turns)

> Owner decision, 2026-12-11. This is my explicit approval. It overrides the current text of the files named below.
>
> 1. **Each FD or RD is its own account** (`kind` = `fd` or `rd`) with an opening date and a **maturity date**. The maturity date is required when I create an FD/RD account, and I can edit it later. A renewed or new deposit gets a **new** account.
> 2. **Remove the "Fixed & recurring deposits" section** (the "Add FD / RD" form and list) from the Accounts page. Keep the `fixed_deposits` table and the `/api/fixed-deposits` endpoints in place, unused. **Do not drop anything.**
> 3. **Ready to archive.** When an FD/RD account's maturity date is on or before today (Asia/Kolkata) and its balance is exactly ₹0.00, the Accounts page marks it "Ready to archive". The app never archives on its own.
> 4. **Archive toggle with confirmation.** I archive any non-clearing account with an "Archived" toggle, after a confirmation dialog. **Archiving is blocked unless the balance is exactly 0.00** (HTTP 409, code `account_balance_not_zero`). Turning the toggle off (unarchiving) is always allowed. Archived accounts are hidden unless I tick "Show archived".
> 5. **Maturity credit split.** One credit line labelled **Transfer** may split into account rows **and income-category rows**. Example: a ₹53,000.00 maturity credit becomes ₹50,000.00 to the RD account plus ₹3,000.00 to *Interest*. At least one row must be an account. Debit transfers, investments and card payments stay account-only.
> 6. **Old labels keep working after archiving.** A line whose saved label already points at an archived account can still be re-saved or re-derived. Only **new** choices of an archived account are refused.
> 7. **D-061 approval:** one new additive migration may add the nullable column `tt.accounts.maturity_date date` and two check constraints. No `DROP`, no column removal and no type change.

---

## Why both changes are needed

They fix different steps, so both are required:

| Step in real life | What fixes it |
|---|---|
| The RD pays out ₹53,000 into savings: ₹50,000 of my own money and ₹3,000 interest, in one bank line | **The split** (point 5) labels this as one line instead of a transfer plus a separate manual interest entry |
| The RD account now shows ₹0.00 and is finished | **The archive toggle** (points 3 and 4) hides it from the Accounts page and from label pickers |

---

## Turn 1: plan the docs only (no code)

> Read AGENTS.md. This is an owner instruction, not a plan task. Apply the approval above to the two docs below **exactly as written**. Do not change code, `openapi.yaml` or `schema.md` yet; task S4-05a does those. When you finish, stop and show me the diff.

### 1. `docs/decisions.md`

Add this row at the end of the §4 table (after D-064). D-115 is the next free ID; check first that nothing else uses it.

| ID | Decision | Status | Source |
|---|---|---|---|
| D-115 | **Deposits are accounts.** Each FD or RD is its own `fd`/`rd` account with an opening date and a maturity date (`accounts.maturity_date`). The maturity date is required at creation and editable afterwards. Instalments are transfers into the account. The maturity credit is **one** Transfer line split into an account row for the principal, coming back from the deposit account, and an *Interest* income row for the interest. A **credit** Transfer may carry income-category split rows for this, and at least one row must be an account. When the maturity date is on or before today (Asia/Kolkata) and the balance is exactly 0.00, the account shows "Ready to archive". He archives it with a toggle after a confirmation; nothing is archived automatically. Archiving **any** account needs a balance of exactly 0.00 (`account_balance_not_zero`), and unarchiving is always allowed. Archived accounts are hidden from lists and new label choices, but their history stays and existing labels that point at them keep working. A renewed deposit is a new account. The separate FD/RD form is removed from the Accounts page. The `fixed_deposits` table and `/api/fixed-deposits` stay in place but unused until a later task, with his approval, removes them. | Decided (2026-12-11) | owner 2026-12-11 |

### 2. `docs/implementation-plan.md`

Insert this task directly **after S4-05** and before S4-06. Use the existing format.

```markdown
- [ ] **S4-05a Deposit accounts: maturity date, archive toggle, maturity interest split.** Owner: agent. Depends: S4-05. Follow `docs/modifications-deposit-accounts.md` Turn 2 and D-115.
  - Contract first: `Account.maturityDate`/`matured`/`readyToArchive`, `AccountInput.maturityDate`, `AccountPatch.maturityDate`, archive rule and 409 on `updateAccount`, `account_balance_not_zero` problem code, and transfer split description. Regenerate `web/src/api/schema.d.ts`.
  - Additive migration `AccountMaturityDate`: `tt.accounts.maturity_date date null`, check constraints (FD/RD only; after `opening_date`). Update `docs/schema.md`.
  - API: validate maturity date on create/patch; compute `matured` and `readyToArchive` with `TimeProvider` in Asia/Kolkata; block archiving unless balance is 0.00; audit and log archive/unarchive (IDs only).
  - Core/labels: a credit Transfer may split into account rows plus income-category rows; previously saved labels that point at an archived account keep working.
  - UI: maturity date field for FD/RD; "Ready to archive" and "Matured, balance left" badges; Archived toggle with confirmation; "Show archived"; remove the FD/RD section from `PortfolioSections`; Lines split editor offers income categories on credit transfers.

  Done when Core, LocalDB API (fake clock) and Vitest tests in Turn 2 §8 pass, together with the global definition of done.
```

Also change the `progress.md` "Next agent task" line to `S4-05a Deposit accounts (then S4-07 after S4-06)`. Change nothing else.

---

## Turn 2: implement S4-05a

> Read AGENTS.md, then D-115 and task S4-05a. Implement exactly what this section says, in the order given: contract → migration → API → Core and labels → UI → tests. If anything here conflicts with a decision or the code behaves differently from what is described, **stop and ask me**. Do not guess. Do not run anything against the real service. Do not commit.

### 1. Contract: `docs/api/openapi.yaml` (do this first)

**a. `Problem.code` description.** Add `account_balance_not_zero` to the list of known codes, after `splits_do_not_sum`.

**b. `Account` schema.** Add `maturityDate`, `matured` and `readyToArchive` to `required`, and add these properties after `openingBalance`:

```yaml
        maturityDate:
          type: [string, 'null']
          format: date
          description: FD/RD only; null for other kinds and for FD/RD accounts created before D-115.
        matured:
          type: boolean
          description: True when kind is fd or rd, maturityDate is on or before today (Asia/Kolkata), and the account is not archived.
        readyToArchive:
          type: boolean
          description: True when matured is true and balance is exactly 0.00.
```

**c. `AccountInput`.** Add:

```yaml
        maturityDate:
          type: string
          format: date
          description: Required when kind is fd or rd; not allowed for other kinds. Must be after openingDate.
```

**d. `AccountPatch`.** Add the `maturityDate` property below, and change the `archived` property to the version shown:

```yaml
        maturityDate:
          type: string
          format: date
          description: FD/RD only. Must be after the opening date. Cannot be cleared.
        archived:
          type: boolean
          description: true archives (balance must be exactly 0.00, else 409 account_balance_not_zero); false unarchives (always allowed). Cannot be combined with openingBalance in one request.
```

**e. `updateAccount` (`PATCH /api/accounts/{accountId}`).** Add `'409': { $ref: '#/components/responses/Problem' }`. Append this sentence to the operation description: "Archiving needs a balance of exactly 0.00 (409 account_balance_not_zero)."

**f. `Split`.** Add this description to the schema:

```yaml
      description: |
        Targets exactly one of categoryId or accountId. On a credit line labelled transfer,
        a split may target an income category (for example, an RD maturity: principal to the
        RD account, interest to Interest); at least one split must then target an account.
```

**g. Regenerate the API types.** Run `npm --prefix web run gen:api`. Never hand-edit `schema.d.ts`.

### 2. Migration and schema

- Add `MaturityDate` (`DateOnly?`) to the account entity. In the EF configuration, map it to `maturity_date` as `date` and make it nullable.
- Add two check constraints, named in the same style as the existing constraints:
  - `maturity_date IS NULL OR kind IN ('fd','rd')`
  - `maturity_date IS NULL OR maturity_date > opening_date`
- Create the migration with:

  `dotnet ef migrations add AccountMaturityDate --project src/TrueTally.Data --startup-project src/TrueTally.Api`

  It must only add the column and the two constraints. Existing FD/RD rows keep `NULL`. Never edit an existing migration.
- Update `docs/schema.md` §`accounts`:
  - add the row `| maturity_date | date null | `fd`/`rd` only; must be after `opening_date`; required by the API when creating an FD/RD account (D-115) |`;
  - add the two constraints in the same style used elsewhere in the file;
  - under §`fixed_deposits`, add one line: "Unused since D-115 (deposits are accounts with `maturity_date`); kept until a later approved task removes it."

### 3. API: `src/TrueTally.Api/Endpoints/AccountEndpoints.cs`

**Create (`POST`)**

| Case | Result |
|---|---|
| `kind` is `fd`/`rd` and `maturityDate` is missing | 400 `validation_failed`: "Maturity date is required for FD and RD accounts." |
| `maturityDate` sent for another kind | 400: "Maturity date can only be set for FD and RD accounts." |
| `maturityDate` is not `yyyy-MM-dd` | 400 (same style as the opening date check) |
| `maturityDate` ≤ `openingDate` | 400: "Maturity date must be after the opening date." |

**Patch (`PATCH`)**

- `maturityDate`: use the same kind, format and date-after-opening checks as create. `null` → 400 "Maturity date cannot be cleared." For an audit, write `account.maturity_changed` with before/after `{ maturityDate }`. Dates are not private.
- `archived` + `openingBalance` in the same request → 400: "Change the opening balance and archive in two separate steps."
- `archived: true` when the account is **not** already archived:
  - Compute the balance in exactly the same way as `Account.balance` in `BuildAccountDtosAsync`. Reuse that code; do not write a second formula.
  - If it is not exactly zero, return **409** `account_balance_not_zero`, title "Balance is not zero", and detail: "This account still has money in it. Label the transactions that empty it (for a matured deposit, split the maturity credit between this account and Interest), then archive it." **Do not put the amount in the detail or logs.** Leave the account unchanged.
  - If it is zero, set `ArchivedAt = now`.
- `archived: true` when the account is already archived: make no change and return 200.
- `archived: false`: set `ArchivedAt = null` and do not check the balance.
- When the archived state actually changes, write `audit_log` with action `account.archived` or `account.unarchived` and before/after `{ archived: bool }` only.
- Log `Event {EventCode} account {AccountId}` with new `LogEvents` codes `AccountArchived` and `AccountUnarchived`. Add them in `src/TrueTally.Core/LogEvents.cs`. Log no names or amounts.

**DTO**

- Inject `TimeProvider` and use it to compute `todayIst`, following the pattern in `PortfolioManualEndpoints.cs` around line 959 (`timeProvider.GetUtcNow().ToOffset(IndiaOffset)`).
  - You may add one small shared helper for this. If you do, do not change other callers in this task.
- `matured = kind in (fd, rd) && maturityDate != null && maturityDate <= todayIst && ArchivedAt == null`.
- `readyToArchive = matured && balance == 0.00`.
- Clearing accounts stay non-editable, so they cannot be archived through `PATCH`. Leave that rule unchanged.

### 4. Core: allow income rows inside a credit Transfer

**`src/TrueTally.Core/EntryBuilder.cs`**, in the `Transfer` case only. `CardPayment` and `Investment` stay account-only.

- Allow category postings only if **every** category posting is an `Income` category and **negative**, meaning money in.
- Keep the rule that there must be at least two account postings: the line's own account plus at least one split account.
- Use the same message style as the existing errors.

Worked example. The credit line is ₹53,000.00 into savings.

| Posting | Amount |
|---|---|
| Savings account | +53,000.00 |
| RD account | −50,000.00 |
| Interest (income) | −3,000.00 |
| **Sum** | **0.00** |

**`src/TrueTally.Core/StatementLineDeriver.cs`**

- In `AddAccountOnlyCounterPostings`, or a new helper used by the `Transfer` case:
  - For a **credit** line in a **Transfer**, a split whose `Category.Kind == Income` adds `AddCategoryPosting(category…, -split.Amount)`.
  - Every other category split in a Transfer, and every category split in an Investment, still throws.
- In `ResolveEntryKind`, before the `firstCategory` logic, add:
  - If the direction is credit, the splits include at least one account row and at least one category row, and every category row is `Income`, return `Transfer`.
  - Existing results must not change. In particular, a debit with an expense row plus a `money_lent` account row is still **Spend**.

### 5. Labels: `src/TrueTally.Api/Ledger/LineLabelService.cs`

- **Inferred kind** (around lines 1317–1336, when `parsed.EntryKind` is null and splits exist):
  - Apply the same mixed-credit rule as `ResolveEntryKind`.
  - If the line is a credit, the splits include account rows plus only income-category rows, return `Transfer`.
  - Run this check before the `firstCategory` switch. The label service and deriver must always agree.
- **Split loop** (around lines 1364–1410):
  - Category split with effective kind `Transfer`:
    - Allow it only when `line.Direction == Credit` and the category kind is `Income`.
    - Otherwise return 400: "In a Transfer, only money coming in can be split to an income category such as Interest."
    - Do **not** change `ValidateCategoryForEntryKindAndDirection`, so a whole-line Transfer still cannot have a single category.
  - After the loop:
    - If the effective kind is `Transfer` and there is no account split, return 400: "A Transfer split needs at least one account row."
- **Archived accounts in splits:**
  - Today an archived split account is always refused.
  - Change this so an archived account is accepted **only if the line's current saved label already has a split to that same account**.
  - Every other archived account is still refused with the existing message.
  - Apply the same rule wherever a line is re-derived without a label change, such as rule re-application, transfer matching or rebuild. Find every place that loads split accounts with `ArchivedAt` filtering and check it.
  - If any path would fail for an archived split account, fix it with the same rule and add a test.

### 6. UI

**`web/src/features/accounts/AccountsPage.tsx`**

- **Add account:**
  - When kind is `fd` or `rd`, show a required **Maturity date** date input under Opening date.
  - Use the help text: "The day the deposit pays out. A renewed deposit is a new account."
  - Hide the field for other kinds and do not send it.
- **Edit account:**
  - For `fd`/`rd`, show **Maturity date**. It is editable but cannot be cleared.
  - Show an **Archived** toggle for every non-clearing account.
  - **On:** open a confirmation dialog with:
    - title: "Archive {name}?"
    - body: "It will be hidden from your account list and can't be chosen for new labels. Its past transactions stay. You can turn this off later."
    - buttons: **Archive** and **Cancel**.
  - After **Archive** is confirmed, send `PATCH { archived: true }`.
  - On 409 `account_balance_not_zero`:
    - show the problem detail inline;
    - leave the toggle off.
  - **Off:** send `PATCH { archived: false }` with no dialog.
- **Account list:**
  - For FD/RD accounts, show "Matures {date}" under the name using `formatDateOnly`.
  - Show a **Ready to archive** badge when `readyToArchive` is true.
    - Clicking it opens the same confirmation dialog.
  - Show a **Matured, balance left** badge when `matured && !readyToArchive`, with the text "Label the maturity credit first".
  - Archived rows, which appear only with "Show archived", show an **Archived** badge.
- Add a **Show archived** checkbox above the table that lists accounts with `includeArchived=true`. Include the flag in the query key.
- Use only tokens from `tokens.css`. Do not use raw colours or pixel values. Build functional screens, not polished ones (D-092).

**`web/src/features/accounts/PortfolioSections.tsx`**

- Delete the "Fixed & recurring deposits" `<section>` (around lines 175–340), together with its state, query and mutations.
- Remove imports that are no longer used.
- Keep the insurance, loans and manual valuations sections unchanged.
- Leave the FD functions in `web/src/api/client.ts` and the server endpoints in place. A later task can remove them together.

**`web/src/features/lines/LinesPage.tsx`**

- In `compatibleCategories` (around lines 57–69), when the entry kind is **Transfer** and the line is a **credit**, return income categories. Debit transfers still return none.
- In the split editor, every row may target either a category or an account. On a credit Transfer, the category picker lists income categories.
- In `transferTargetAccounts`, keep excluding archived accounts. **Also** include an archived account if it is already selected on this line, labelled "{name} (archived)", so re-saving an old instalment line does not drop its target.
- Money stays as decimal strings. Use the existing money helpers for split sums; never use `number` arithmetic.

### 7. Things not to change

- Do not drop or alter `fixed_deposits`, `/api/fixed-deposits` or `ContractPending.cs`. The pending list can only shrink.
- Do not change the analytics formulas.
  - The Interest row counts as income automatically because `SpendingAnalyticsService` counts income-category postings regardless of entry kind.
  - In the maturity month, the RD account's negative posting reduces "Savings". That is correct, because the money left the deposit. Leave it as it is.
- Do not archive anything automatically.

### 8. Tests

Write each test once. Use made-up amounts. Use LocalDB for data tests and a fake `TimeProvider`.

**Core (`TrueTally.Core.Tests`)**

- `EntryBuilder` accepts a Transfer with savings +53,000.00, RD −50,000.00 and Interest −3,000.00.
- It rejects a Transfer with an expense category.
- It rejects a Transfer with a positive income posting.
- It rejects a Transfer with an income row but only one account posting.
- It rejects an Investment or CardPayment with any category.
- `StatementLineDeriver` builds exactly the three postings above from a credit line with splits [RD 50,000.00, Interest 3,000.00], with no explicit entry kind.
- `ResolveEntryKind` returns `Transfer` for that line.
- An existing debit split [expense, `money_lent` account] still returns `Spend`.

**API (LocalDB)**

- **Create:**
  - an RD without `maturityDate` returns 400;
  - a savings account with `maturityDate` returns 400;
  - a maturity date on or before the opening date returns 400;
  - a valid RD returns 201 with `maturityDate` echoed.
- **Patch:**
  - a maturity date for a savings account returns 400;
  - `maturityDate: null` returns 400;
  - a valid change writes the audit row.
- **Ready-to-archive timing with a fake clock:**
  - RD opened 2025-10-01 and maturing 2026-10-01.
  - At `2026-09-30T18:00:00Z` (IST 23:30 on 09-30): `matured = false`.
  - At `2026-09-30T19:00:00Z` (IST 00:30 on 10-01): `matured = true`.
  - Before the maturity credit is labelled, `readyToArchive = false`.
- **Full flow:**
  - Create an RD with opening balance 20,000.00.
  - Label six 5,000.00 debit lines from savings as Transfers to the RD.
  - Try to archive. The response is 409 `account_balance_not_zero`, and the account is still not archived.
  - Label the 53,000.00 credit with splits [RD 50,000.00, Interest 3,000.00]. The RD balance becomes 0.00 and `readyToArchive = true`.
  - Archive. The response is 200, the audit row is `account.archived`, and the account is missing from `GET /api/accounts` but present with `includeArchived=true`.
  - Unarchive. The response is 200 with no balance check.
- **After archiving:**
  - Changing only the note on an old instalment line that splits to the archived RD succeeds.
  - Labelling a **new** line with that RD returns 400.
  - Re-deriving the old lines through rule re-application or rebuild, or the paths found in §5, succeeds.
- **Split validation:**
  - a debit Transfer with a category row returns 400;
  - a credit Transfer with an expense row returns 400;
  - a credit Transfer with only an income row and no account row returns 400;
  - splits that do not add up still return `splits_do_not_sum`.
- **Analytics:** the month with the maturity credit shows income that includes 3,000.00 from Interest.
- **Combined patch:** `archived` and `openingBalance` in one request returns 400.
- **Migration:** extend `LocalDbMigrationRoundTripTests` to cover `0 → latest`.
  - A constraint test rejects `maturity_date` on a `savings` row.
  - It also rejects `maturity_date <= opening_date`.

**Web (Vitest)**

- `AccountsPage.test.tsx`:
  - Remove the FD/RD form tests from around lines 245–347.
  - Add a test that the "Fixed & recurring deposits" section is not rendered.
  - Selecting kind RD shows a required Maturity date field, and selecting savings hides it.
  - The Ready to archive and Matured, balance left badges render from the flags.
  - Turning the toggle on opens the dialog. **Cancel** sends no request; **Archive** sends `PATCH {archived:true}`.
  - A 409 shows the detail and leaves the toggle off.
  - Show archived re-queries with `includeArchived=true`.
- `LinesPage` test:
  - On a credit Transfer, the split row lists income categories.
  - On a debit Transfer, the split row lists none.
  - An archived account that is already selected appears as "(archived)".

### 9. Finish

- Run the global definition of done in `docs/implementation-plan.md`, including:
  - `dotnet build`, `dotnet test` and the contract, egress guard and log scan tests;
  - `npm --prefix web run typecheck`, `npm --prefix web test` and `npm --prefix web run build`.
- Tick S4-05a.
- Add a `progress.md` log entry with:
  - the files changed;
  - the tests added;
  - the "Next for him" steps below.

**Next for him** (copy into `progress.md`):

1. Back up the database. Generate the idempotent migration script, review it, and apply it by hand (D-061).
2. On each existing FD/RD account, open **Edit** and set its maturity date.
3. For a matured RD whose maturity credit was labelled as a plain transfer, and whose interest was added as a separate manual income entry:
   - reverse that manual interest entry by creating a manual entry with `reversesEntryId`;
   - relabel the maturity credit as a Transfer split into the RD account and the *Interest* row.

   The RD balance should then be ₹0.00 and show **Ready to archive**.
4. Turn on **Archived** for that RD and confirm.
5. A new RD gets its own new `rd` account with its own opening and maturity dates. Label its monthly debits as Transfers into it.