# TrueTally: personal finance ledger and adviser

* **Author:** Abeer Roy (IN)
* **Date:** 2026-12-04

## Overview

TrueTally is a personal finance app for one Indian salaried employee. He is building it from scratch, and it runs only on his personal machine.

**What it does:**

1. Imports his statements:
   - bank statements (SBI, Axis);
   - credit card statements (Axis MyZone, Axis Flipkart, SBI Pulse, ICICI Amazon Pay);
   - the CDSL CAS (his consolidated holdings statement for Indian stocks and mutual funds);
   - his US broker statement (INDmoney spreadsheet export);
   - payslips, Form 16, the EPF passbook and the PPF statement.
2. Turns them into one categorised ledger.
3. Shows spending analytics and an estimated net worth.

On top of the ledger, code checks money rules (for example 50/30/20) and the app explains where he broke them and gives advice. Nothing is live: the app changes only when he imports a file.

**Success at six months:** spending analytics he finds clear, a net worth he trusts, and advice that names where he broke his rules.

**Failure:** the app is buggy or gives little value.

**How this brief was made:**
- Seven reviewers ("Goldfish") each read the concept independently, with no access to the conversation that produced it. Their only input was `feature_concept.md` in this session's files and this repo.
- This brief merges their findings and removes duplicates.
- Where reviewers disagree, the point is listed as an open decision.
- Facts the reviewers cited were checked afterwards; see "Facts checked".
- **Resolution (2026-12-06):** the author worked through every blocker, open decision and consensus item. Each is marked "Decision (author, 2026-12-06)" where it was raised, and summarised under "Decided by the author". Items he must check on his own statements are listed at the end.

## Reviewer status

| Reviewer lens | Status |
| --- | --- |
| Skeptical Architect (`egm-design`) | completed |
| Codebase Details / Observability (`egm-codebase-details`) | completed |
| Zoom-Out / YAGNI (`egm-zoom-out`) | completed |
| UX & Ergonomics (`egm-comprehension`) | completed |
| Implementation Readiness / Migration (`egm-implementation-readiness`) | completed |
| Structural / Tech Debt (`egm-structural`) | completed |
| Inventive Catalyst (`egm-inventive-catalyst`) | completed |

## Analysis

### Where all seven reviewers agree

1. The draft data model in `truetally_erd.md` cannot hold the design.
2. Checking duplicates per file does not keep the promise that nothing is counted twice.
3. Net worth needs dated valuations, not just money movements.
4. The build order repeats the pattern that stalled earlier attempts: polish before real data.
5. The stack has more moving parts than one user on one laptop needs.

None of them disputed the core idea. Their objections are about order, scope and data integrity.

---

### Blockers: resolve before any ledger code is written

#### B1. The draft ERD cannot represent the design
*Raised by all seven.*

**Problems:**
- No `accounts` table, and transactions have no `account_id`. Without accounts there is no running-balance check, transfer matching, credit utilisation or net worth.
- No record of where a row came from (document, page, line, parser version, label source). A wrong number cannot be traced back.
- `transfer_links` has two meanings. In the ERD it settles loans: an unlinked transfer counts as an open loan. The concept also uses it for own-account moves, card bill payments and ATM withdrawals. Under the ERD's rule, every ATM withdrawal or SIP becomes an "open loan" and fires the money-lent monitor.
- Nowhere to store holdings, valuations, FDs/RDs, insurance, subscriptions, loans/EMIs, statement periods, payee memory or LLM calls.
- It has a multi-user login (email plus bcrypt password) for a single-user app.
- Column types are loose:
  - `type` is free text.
  - `decimal` has no scale.
  - There is no currency column.
  - It uses `timestamp`, not `timestamptz`.

**Direction:** mark `truetally_erd.md` as superseded. Settle the v1 schema before Phase 2. It should include:
- **accounts:** kind, institution, masked identifier, currency, and opening balance with its date;
- **statement periods:** for each account and statement, the start date, end date, opening balance and closing balance;
- **source documents and immutable statement lines:** see B2;
- **ledger entries:** see the open decision on ledger shape;
- **counterparty rules:** see Major B;
- **transfer links:** with a kind and a state;
- **loans and receivables:** in a table of their own;
- **valuation snapshots:** see Major C;
- **audit and history:** `llm_calls`, `monitor_evaluations`, recommendations, and an audit log of manual edits;
- **column types (SQL Server, see open decision 2):**
  - INR as `decimal(18,2)`;
  - units and NAV as `decimal(20,6)`;
  - original amount, currency and FX rate on foreign rows;
  - `date` for posting dates;
  - `datetimeoffset`, stored in UTC, for events;
  - financial year computed in Asia/Kolkata.

**Decision (author, 2026-12-06):**
- `truetally_erd.md` is marked superseded. The v1 schema is written as `docs/schema.md` in Foundations, drafted by the planning model and reviewed by him.
- No users table and no email/password login. There is one owner. Phone login, if ever needed, is decided under open decision 9.
- **Core tables, designed in Foundations before any ledger code:**
  - accounts;
  - statement periods;
  - source documents;
  - statement lines;
  - entries and postings;
  - labels;
  - counterparty rules;
  - transfer links;
  - the audit log of manual edits.

  These are expensive to change once real data sits in them.
- **Later tables, each added by its own phase as a new table:**
  - valuation snapshots;
  - loans and receivables;
  - `llm_calls`;
  - monitor evaluations;
  - recommendations.

  Adding a table is the safe kind of migration.
- `accounts.kind` covers every kind from day one, so later tables attach to accounts without reshaping them: savings, credit card, cash, EPF, PPF, FD, RD, investment, US broker, loan, money lent.

#### B2. Duplicates are caught per file, but the promise is per transaction
*Raised by all seven.*

**Problem:** SHA-256 of the whole file only skips identical files. These all slip through:
- weekly downloads whose dates overlap;
- the CSV and the PDF for the same period;
- a re-downloaded PDF whose bytes differ;
- a regenerated CAS.

Deleting an import batch, the ERD's way to recover, also deletes the labels, notes and links he added to its rows.

**Direction:** keep four layers.
1. **Original documents**, kept encrypted and indexed by hash. Never changed.
2. **Statement lines.** Each line gets a natural key: account, posting date, amount, direction, UPI or bank reference, running balance, and occurrence index. Lines are never edited.
3. **His labels, notes and links,** attached to that key so they survive a re-import. Each label records its source (manual, rule, LLM). Manual labels always win.
4. **Derived data** (ledger summaries, net-worth history, monitor results), always rebuildable from layers 2 and 3.

Before saving an import, show a preview: date range, new rows, rows already present, overlaps. Offer one-step undo for the whole import.

**Ideal result:** importing any document, any number of times, in any order, produces the same ledger.

**Decision (author, 2026-12-06):** adopt the four layers, with a refined key.
- **The key:** account + posting date + amount + direction + UPI or bank reference (when present) + occurrence index (the 1st, 2nd… identical line on that day).
- **The running balance is a check, not part of the key.** Card statements have no running balance and some bank CSV exports omit it, so a key that includes it would give the same transaction different keys in different file formats. Descriptions are left out of the key for the same reason: banks truncate them differently in CSV and PDF.
- **One date field per bank.** Each bank's importer uses the same date field (transaction or value date) for every file format of that bank.
- **Duplicate flag.** The import preview flags "possible duplicate: same account and amount, ±1 day, different file type" for him to confirm. When there are no conflicts, the preview is one click.

#### B3. Real data can reach the coding agent, and migrations written by the agent can destroy it
*Raised by Codebase Details and Implementation Readiness.*

**How data leaks without "logging document text":**
- Parser exceptions include the input text in their messages.
- Hangfire stores job arguments and exception details in its database tables and keeps failed jobs.
- EF Core `EnableSensitiveDataLogging` exposes row values in logs.
- Microsoft.Extensions.AI OpenTelemetry can capture prompt content.
- `dotnet user-secrets` is plain JSON under `%APPDATA%`.

Triage in practice means pasting a stack trace into the agent.

**How data gets destroyed:**
- EF Core can turn a rename or type change into "drop column, add column".
- `Database.Migrate()` at startup applies that to real data.
- A package update by the agent can change the database's major version under the data. With SQL Server as a native service (open decision 2), this happens only when he installs an upgrade himself.

**Direction:**
- Keep the real database on its own SQL Server Express instance, reachable only by the service account (see the decision below). Development and tests use LocalDB only, so a test can never connect to real data. LocalDB's major version should match the Express version, so migrations behave the same on both.
- Keep real files, logs and the database files outside the repo and outside anything the agent can open.
- Logs carry IDs, counts and hashes only. Exceptions never embed input text. Job arguments are IDs only.
- The only thing ever shared with the agent is a redacted "diagnostic bundle" export.
- A test scans log output from fixture runs for PAN, account, phone and VPA patterns.
- **Migrations:**
  - forward-only;
  - applied by hand from a reviewed `--idempotent` script;
  - a full `BACKUP DATABASE` taken first;
  - any unreviewed DROP or column type change is refused;
  - tests load synthetic data into the old schema, migrate, and check that row counts and totals are unchanged;
  - no automatic migration against the real database.
- Upgrade SQL Server only after a full backup and a restore test.

**Decision (author, 2026-12-06): a separate Windows account is the wall between the agent and real data.**
- **Why the wall is needed:** Antigravity's agent runs terminal commands as his Windows user, so it can read anything he can, including config files, Credential Manager and DPAPI-protected secrets. A rule in `AGENTS.md` is a request, not a barrier.
- **The service account:** the real app runs as a Windows service under a dedicated local account (for example `truetally-svc`). Only that account can reach the real SQL Server Express instance, the data folder, the original-document store and the backups. Its secrets are protected with DPAPI under that account.
- **His everyday login,** where Antigravity runs, can reach LocalDB and nothing else. His Windows login is not granted on the real instance.
- **Deploying:** he runs a publish script that copies a release build into the service's folder and restarts the service. The agent builds the app; he deploys it.
- **Real data in SSMS:** he types the SQL password each time and never saves it.
- **Getting files out of Downloads:** statements are downloaded to his Downloads folder, which the agent can read. The importer moves each file into the service's own store straight away, so files do not stay in Downloads.
- **Setup:** about an hour, done in Foundations.

#### B4. Monitors and advice will run on incomplete months
*Raised by UX, Structural, Implementation Readiness and Codebase Details.*

**Problem:** sources arrive at different times:
- bank statements weekly;
- card statements by billing cycle (for example the 15th to the 14th);
- the CAS monthly;
- EPF quarterly or less often.

On most days the current month, and often the previous one, is missing card spending. "Savings rate falling three months in a row", category spikes and the 50/30/20 check will fire, or stay silent, depending on which files happen to be imported. The unmatched side of a transfer will look like spending.

**Direction:**
- Track coverage for each account (the date it has been imported up to).
- Mark each month open or closed.
- Monitors and the adviser run only on closed periods, or state which sources are missing.
- Charts mark partial months.
- Every figure carries an as-of date.

**Decision (author, 2026-12-06): he closes each month by hand.**
- The reviewers' automatic rule (close when every spending account is covered) was weighed and rejected by him.
- **What the app still tracks:** coverage for every account (the last date imported). It builds the closing checklist from that, listing each spending account, the date it has been imported up to, and any gap.
- **What gates closing:** spending accounts (SBI, Axis, each card). Cash is not one: ATM withdrawals post as spending at once (Major A, open decision 5). Valuation sources (CAS, EPF, PPF, broker) do not gate closing; they show their age on the net-worth screen.
- **Dormant cards:** a card with no activity can be marked "no statement this cycle".
- **The nudge:** when coverage passes a month's end on every spending account, the app shows "November is ready to close". This deals with the risk that a forgotten close silently stops all monitors.
- **Late rows:** a row that arrives for a closed month (for example a reversal) reopens it. Its monitors re-run, and the month is marked "changed after close".
- **Timing:** monitors and the adviser run only on closed months. Card cycles mean a month's verdict typically comes about three weeks after the month ends. Deadline reminders are deferred (open decision 6).
- **The risk he accepted:** closing is one more manual step in the monthly routine (see B6).

#### B5. The build order repeats the stall, and the scope goes beyond the success definition
*Raised by Zoom-Out (blocker), UX, Structural, Inventive and Skeptical Architect.*

**Problem:**
- Phase 1 polishes a dashboard on mock data, and Phase 5 rebuilds it on real data. The work is done twice, and polish comes before proof. Earlier attempts stalled at exactly this point.
- The success definition needs three things: imports, analytics with a 50/30/20 view, and net worth. The plan adds about 17 monitors, an adviser, a critic, a rule book with an update job, three delivery tiers, a mascot with moods, phone push and OCR.
- Phases 4 and 8 are each too big for one agent conversation.
- The mock data shapes become the contract with the frontend.

**Direction:**
- Build one thin working path first: SBI CSV → statement lines → ledger → one real spending chart with a need/want split. He should be using it within the first week.
- Define the API request and response types and the OpenAPI spec before any UI. Generate the TypeScript client and any mock data from that spec.
- Do the design-system polish on real data, which is partial, stale and partly unlabelled.
- Split Phase 4 into one conversation per document type, each with its own acceptance fixture. Split Phase 8.
- Keep the agreed checkpoint: ledger plus analytics in daily use before adviser work starts. The phase order must actually follow it. (Now measured in closed months, not days of use; see staging step 5.)

**Decision (author, 2026-12-06):** adopt the reviewers' order, with one change. Foundations also fixes the design tokens (accent colour, type scale, 4px spacing) and the app shell (layout and navigation). This stops the agent inventing its own colours and spacing. No screen is polished until real data exists.

#### B6. The monthly import routine is not designed
*Raised by UX (blocker).*

**Problem:** each month he must log in to two bank portals, CDSL, EPFO, his broker and the payroll portal, each with OTPs. He must also collect card statements from email and unlock PDFs whose passwords follow a different pattern for each issuer. The "5-minute weekly review" counts none of this. A heavy routine is the most likely way the app dies after launch.

**Direction:**
- One drop zone, or a watched folder, that detects the document type.
- Each issuer's PDF password stored once, locally and encrypted.
- A freshness panel listing every source, the last period imported, and what is due next.
- A time target for the whole monthly routine, measured.

**Decision (author, 2026-12-06): a monthly session.**
- **Why monthly:** the real cost is portal logins with OTPs. Weekly CSVs from two banks mean about 8–10 logins a month. Months are closed by hand (B4), so monitors run monthly anyway. Weekly imports would only buy a fresher dashboard in mid-month.
- **Monthly:**
  - SBI and Axis CSVs downloaded from the portals (2 logins);
  - the INDmoney spreadsheet export (current fiscal year), downloaded from the app;
  - card statements and the CDSL CAS taken from email. **Cards (4 cards, 3 issuers):** Axis MyZone and Axis Flipkart (Axis Bank), SBI Pulse (SBI Card, a separate company from SBI the bank), and ICICI Amazon Pay (ICICI Bank);
  - the payslip.
- **Quarterly:** the EPF passbook.
- **Yearly:** Form 16 (Form No. 130 from tax year 2026-27) and the PPF statement.
- **Once, at the start:** a history backfill from the bank portals' CSV downloads (at least three months; see Major A).
- **Extra imports are allowed:** he can import at any time, for example weekly. The dedupe design (B2) handles the overlaps.
- **One session covers everything:** drop the files, review unknown payees and pending transfers, then close the month.
- **Time target:** 30 minutes from the first file dropped to the month closed. The app times each session and shows the trend.
- **The drop zone:** takes many files at once and detects each type. Each issuer's PDF password is stored once, encrypted with DPAPI under the service account (B3).
- **Deferred:** fetching statements from his mailbox automatically. It needs OAuth or app-password setup, and a component with access to his inbox.

---

### Major findings

#### A. Ledger rules

- **Transfer matching on "equal amount within about a day" will fail.**
  - **Why:**
    - A card bill paid through CRED leaves the bank today, but the card side appears only on next month's card statement.
    - CRED's VPA does not say which card was paid.
    - Investment purchases have no matching "in" row, because the CAS reports holdings, not transactions.
    - Equal amounts are common, so wrong pairs will be made.
  - **Direction:**
    - Classify a row as a transfer, card payment or investment, and leave it out of spending totals whether or not its other side is ever found.
    - Treat pairing as a separate step, for checking only, with states: unmatched, suggested, confirmed, rejected.
    - "Waiting for the other side" is a state, not a to-do.
    - Set the window for each account pair.
    - Match on the UPI reference number (RRN) when both statements show it.
    - Ambiguous candidates go to review. A rejected pair stays rejected.
- **One row per transaction cannot represent compound events.**
  - **Examples:**
    - a salary (gross, EPF, TDS, professional tax, net credit);
    - a card EMI conversion (purchase, reversal, principal, interest, GST);
    - a partial refund;
    - a split bill.
  - **Options:** the Structural reviewer proposes a light double-entry journal, where each entry's signed postings must sum to zero. The Zoom-Out reviewer prefers single rows plus classification.
  - **Decision (author, 2026-12-06): light double-entry.**
    - Each event is one entry with signed postings to accounts. The postings must sum to zero, and the database enforces this.
    - Account balances and net worth are sums of postings.
    - The screens show plain transactions, never debits and credits.
    - Tests for sign conventions and the sum-to-zero rule are in place from the first commit.
    - Statement lines (B2) stay a separate, immutable layer below the ledger.
    - **Enforcement in SQL Server:** SQL Server cannot defer a check to commit time.
      - Postings are written first, then the entry is flipped to `posted = 1` in the same transaction.
      - A trigger on that flip rejects the entry unless its postings sum to zero.
      - A posted entry's postings cannot be changed. A correction is a new entry.
- **Post the payslip as one compound entry:**
  - gross pay → income;
  - his EPF share → transfer to the EPF account;
  - TDS → tax;
  - net pay → transfer to the bank.

  This settles the 50/30/20 base question, because gross pay becomes visible. It must be decided before Phase 2; changing it later rewrites history.
- **Cash only ever grows.** ATM withdrawals go into a Cash account, but cash spending is never recorded, so the balance inflates net worth. → Open decision 5.
  - **Decision (author, 2026-12-06): an ATM withdrawal counts as spending at once.**
    - It posts bank → the expense category "Cash, not itemised", which counts as a want by default and can be changed per entry.
    - No Cash wallet account and no counts, so net worth never includes cash in hand. The error is the cash in his wallet on any given day, which is small.
    - Analytics show the cash share of spending each month, so a rising unitemised share is visible.
    - Cash is not a spending account for closing (B4), because there is no statement to cover.
    - **Revisit if:** cash goes above about 5% of monthly spending, or he wants to log cash spends. The `cash` kind stays in `accounts.kind`, so a wallet account can be added later without a schema change.
- **EMIs:** write an explicit rule so that the purchase and its instalments are not both counted as spending.
- **Starting point:**
  - Set a start date and an opening balance for each account.
  - Import at least three months of history before monitors run.
- **Classification conflicts.** Four labels can contradict each other: transaction type, category kind, payee kind and need/want.
  - Use one scheme, with the allowed combinations enforced.
  - Need/want/savings defaults per category, with overrides per transaction.
  - An "unclassified" bucket is shown, never forced into one side.
  - The 50/30/20 mapping is a setting.
- **History changes without a trace.** Relabelling a payee, merging categories, changing tags or switching the FX method all silently change past analytics and past advice. For each change, state whether it applies to past data or only from a date forward.

#### B. UPI and payee memory

- **Keying on the VPA breaks:**
  - Aggregator VPAs (for example paytmqr or bharatpe) are shared by many merchants.
  - One merchant can use several VPAs.
  - Card descriptors such as `PAYU*SWIGGY` have no VPA at all.
- **Direction:** use counterparty rules with patterns on VPA, payee name or merchant descriptor, and priorities. Allow overrides per transaction, because payments to one person can be a shared dinner, a loan or rent.
- **The first import will put 100+ unknown payees in front of him.**
  - Bulk labelling with suggestions.
  - "Decide later" that does not block analytics.
  - Analytics show "Unlabelled ₹X (Y%)" instead of hiding it in "Other".

#### C. Net worth

- **Mixed sources.** Net worth adds bank balances from last week, a CAS from last month, EPF from months ago, and computed FD/RD values. Shown as one number, it looks live.
- **Cost vs value.** Booking investments as transfers makes an investment account equal what he paid in. The CAS reports market value instead.
- **Direction:**
  - Keep a separate valuation-snapshot table: account, instrument, units, price, value, currency, FX rate and its source, as-of date, origin (statement, estimate or manual).
  - Record the gap between market value and money paid in as an unrealised gain or loss, never as income.
  - A statement value replaces an estimate.
  - Net worth uses the latest snapshot per account, and each part shows its age and source.
  - For US holdings, use the FX rate printed on the broker statement, or one reference rate he enters each month, stored with the snapshot.
  - **Decision (author, 2026-12-06): INDmoney, with the broker's own FX rate.**
    - **Import route:** INDmoney exports a spreadsheet (since inception, by fiscal year, or by quarter of the current fiscal year). It is parsed in code, with no LLM.
    - **Snapshot date:** the export's own generation date, not the month end. The net-worth screen shows its age like any other source.
    - **Transactions vs holdings:** buys, sells and dividends in the export go through the B2 dedupe keys, so a since-inception export overlapping earlier ones adds nothing twice. Holdings become valuation snapshots.
    - **FX rate:** INDmoney's rate, stored with each snapshot and never recomputed. If the export has only USD and INR values and no rate column, the rate stored is INR value ÷ USD value, marked "derived".
    - **Known gap:** INDmoney's rate includes its markup, so net worth in INR is slightly understated. Schedule FA, when it is built, uses the SBI TT buying rate and calendar-year (January–December) values. That is a separate calculation, not this snapshot.
    - **To check before building:** the export's sheet and column names (headers only, no values). In particular, whether it has a holdings sheet and a rate column.

#### D. Reading documents

- **Use the LLM much less.** Five reviewers challenged sending every page to it:
  - **Bank statements:** download CSV/XLSX and parse in code. No LLM.
  - **CDSL CAS:** the open-source `casparser` library (Python, MIT) parses CDSL, NSDL, CAMS and KFintech CAS PDFs locally. This takes the document with the most personal data (PAN, name, address) off the LLM path. It runs in the optional Python helper.
  - **Payslip, Form 16, EPF and PPF:** a few numbers, monthly or yearly. A hand-entry form may cost less than building extractors plus cross-document checks.
  - **Credit card PDFs:** the remaining LLM use. First check which issuers offer an XLS/CSV download.
- **Inventive alternative:** use the LLM to *write the parser*, not to parse each statement.
  - When a new layout appears, the LLM produces a template for that issuer: column boundaries from PdfPig word positions, plus row patterns.
  - The template then runs locally.
  - A failed balance check triggers regenerating the template instead of sending pages out.
  - **Ideal result:** once every layout has a template, routine imports make no LLM calls.
- **Technical fragility in the current pipeline:**
  - Extracting a page at a time loses the page-1 header and breaks rows and balances that continue onto the next page.
  - Plain text loses columns, so debits and credits get swapped. Use word coordinates.
  - "Every amount appears in the source text" is weak, because common amounts repeat. Check each amount against its own line.
  - Send text only. Never send page images, because pixels cannot be pseudonymised.
- **Tests on synthetic PDFs prove little.** QuestPDF fixtures look like the agent's idea of a bank statement, not SBI's real one, so tests will pass and the first real import will fail.
  - Build a local scrubber he runs himself. It turns a real statement into a fixture with the same layout (positions, line and page breaks), with fake values, and balances recomputed so they still add up.
  - He checks each fixture by eye before committing it.
  - Stamp the parser name and version on every row. Re-run old files after a parser fix and compare the results.
- **Cross-document checks** (payslip net pay vs salary credit, for example) become reconciliation warnings, not import gates. Many mismatches are real: reimbursements, or a statement not yet imported.

**Decision (author, 2026-12-06): the LLM extracts PDFs, code checks the result.** The author wants documents read the way a real product would read them, not typed in.
- **Routes by source:**
  - **Bank CSVs:** parsed in code. No LLM.
  - **UPI narrations** (`UPI/DR/ref/name/bank/vpa/note`): split into fields in code. No LLM.
  - **CDSL CAS:** `casparser` in the Python helper. It is exact, and it keeps the document with the most PAN data off the API.
  - **Card statements, payslips, Form 16 (Form No. 130 from tax year 2026-27), the EPF passbook and the PPF statement:** the LLM extracts them into a JSON schema defined for each document type.
- **What is sent:** text only, extracted with PdfPig. Words are kept on their own lines in reading order, so debit and credit columns survive. The whole document goes in one call, so the page-1 header and rows that continue onto the next page are not lost. Page images are never sent, and image-only PDFs go to the manual queue.
- **Before any call:**
  - The file's hash is checked first, and a file that was already imported makes no call.
  - **Pre-check:** page count and an estimated token count. A document over the limit is refused with a message, not truncated. The per-document limit is set in `docs/`, and the monthly cap is $2 (Major F).
  - **Pseudonymising (author's refinement):** his own identifiers never change, so a local identity list (name, PAN, card and account numbers, address, phone, email, employer, dependants' names) is replaced by exact string search. Each entry lists its printed variants (for example "ABEER L ROY" or "XXXX XXXX XXXX 1234"), and matching ignores case and extra spaces. The pre-send scanner (Major E) still blocks any request that matches PAN, phone, account or email patterns, which catches variants missing from the list and other people's numbers.
- **After the call, in code:**
  - **Card statement:** opening balance + charges − payments and credits = closing balance, and the total due matches.
  - **Payslip:** gross pay − deductions = net pay.
  - **EPF and PPF:** opening balance + contributions + interest = closing balance.
  - **Every statement:** each row's amount appears on that row's own line of the source text.
  - A failed check sends the document to the manual queue with the extracted rows and the failing check shown. Nothing is posted automatically.
- **Retries:** at most one, only for invalid JSON, and on the same model. Then the manual queue. No escalation to a stronger model (Major F).
- **Traceability:** every row is stamped with the model, the prompt version and the schema version. After a prompt change, old files can be re-run and compared.
- **Tests:** scrubbed fixtures are still needed. They test text extraction, pseudonymising and the code checks. LLM responses are recorded once and replayed, so tests make no API calls and the agent never sees real data.
- **Cost:** a 5-page card statement is roughly 15k input and 3k output tokens. At gpt-6-luna's $0.10 / $0.50 per million that is about ₹0.25. About 80 documents a year comes to well under ₹100.
- **Consequence for staging:** the LLM gateway is built in stage 4, before the checkpoint, not in the adviser stage. That covers the pseudonymiser, the pre-send scanner, the `store:false` test, the `llm_calls` log and the caps.

#### E. Privacy at the API

- **Gaps:**
  - VPAs often are phone numbers (`98…@ybl`).
  - Descriptions name friends, family and the employer.
  - The profile holds dependants' names.
  - The Microsoft.Extensions.AI layer may not pass `store:false` through to the API.
  - Blocking endpoints in code only protects calls that go through the gateway.
- **Direction:**
  - Replace VPAs, phone numbers and personal names with placeholders that stay consistent across calls. The placeholder map stays on the machine. His own identifiers come from a fixed identity list and are replaced by exact match (decision under Major D).
  - A pre-send scanner blocks any request that still matches PAN, phone, account or email patterns.
  - An HTTP-level test captures the actual request body and checks `"store":false`.
  - Use a restricted API key with Files, Assistants, Vector stores and Batch set to None.
  - The gateway exposes task-level operations (extract a page of a given type, parse a narration, advise), not raw chat.

#### F. LLM cost

- **Spend multiplies, it does not just add up:**
  - Hangfire retries a failed job 10 times by default.
  - Extraction failures escalate to a stronger model.
  - The adviser may run once per file.
  - The critic doubles every adviser run.
  - The spend-limit error (HTTP 429) gets retried by generic retry logic.
- **Direction:**
  - Keep an `llm_calls` table: purpose, model requested and returned, prompt version, tokens, cost, latency, outcome, attempt, redaction counts.
  - Check a local monthly cap before every call.
  - 0–1 retries for LLM jobs.
  - Escalate at most once, and only for failures that look like extraction errors.
  - Run the adviser once per import session, or only when the set of monitor flags changes.
  - Show cost per import and per month.
  - When the cap is reached, fall back to the manual queue with a clear message.
- **Rough estimate** from the Skeptical Architect (not measured): extraction costs cents a month; adviser plus critic cost low single-digit USD a month at frontier prices.
- **Decision (author, 2026-12-06): a hard cap of $2 a month.**
  - Expected use on gpt-6-luna is under $0.30 a month, so $2 leaves about six times headroom.
  - Every call is checked against the `llm_calls` log for the current calendar month.
  - At 80% the app shows a warning. At 100% every call is refused until the next month: extraction goes to the manual queue, and advice waits.
  - There is no override button. Raising the cap is a config change.
  - OpenAI auto-recharge stays off, so prepaid credits are a second, hard stop.
  - The spend-limit error (HTTP 429 `insufficient_quota`) is never retried.
  - No escalation to a stronger model for extraction (Major D). If a stronger model is ever used for advice, its cost counts against the same cap.

#### G. Adviser

- **The first advice he asked for (50/30/20) is arithmetic.** Ship it as a deterministic monitor before any LLM work. It is a rule of thumb with no official source, so the rule book needs a "heuristic" entry type.
- **A prompt cannot enforce "cite only the rule book".**
  - Code recomputes every number in a recommendation from the monitor output it references.
  - Code rejects any citation that is missing, unverified, or not in effect for that date.
- **The critic.** A critic from the same model family shares the adviser's blind spots and doubles the cost. Replace the numeric part of the critic with the code checks above. → Open decision 7.
  - **Decision (author, 2026-12-06): code checks only at first.**
    - No language critic when the adviser ships. Code recomputes the numbers and validates the citations.
    - Disputing a recommendation asks for a reason: wrong number, wrong rule, unsuitable for me, or already done.
    - **When to add a critic:** if, after about three months of advice, "unsuitable" or "wrong rule" disputes are common. It would then be a checklist critic (liquidity, lock-ins, debt order, tax regime) whose cost counts against the $2 cap (Major F).
    - Until then, "what the critic removed" means what the code checks removed.
- **Profile.** Split it into:
  - structured, versioned settings with stable IDs (thresholds, goals with amount and date, dependants);
  - a free-text narrative.

  Prompt a review on events such as a salary change or a new loan.
- **Rule book.**
  - Key rules by the financial year they apply to.
  - Approved entries are read-only; changes create new versions.
  - When a rule is withdrawn, flag past advice that cited it.
  - Replace the monthly LLM update job with "review by" dates. The job would draw on model memory, which goes against the rule-book principle.
  - **Decision (author, 2026-12-06): Markdown files in the repo, loaded into a versioned table.**
    - One file per rule under `rules/`. Frontmatter holds: id, version, the financial years it applies to (from and to), type (statute, circular or heuristic), source URL, review-by date and status (draft, approved or withdrawn). The body holds the plain-English rule.
    - At startup the files load into an immutable `rules` table keyed by id + version, with a content hash. If an approved rule's content changes without a version bump, startup fails.
    - Citations point to id + version, and code checks them against this table.
    - Rules are public information, so the coding agent may draft them. He approves a rule by committing it, and git keeps the history.
    - Rules past their review-by date show on the health page.
    - Both act names are recorded where they differ (for example, Form 16 and Form No. 130).
- **Recommendation lifecycle.**
  - Each recommendation gets a fingerprint and a state: new, seen, snoozed until a date, done, disputed.
  - It repeats only when its numbers change materially.
  - Display: one headline with one number and one action; evidence opens on expand.
  - "Confidence" uses a small fixed scale tied to how complete the data is, not the LLM's own number.
  - A view lists what the critic removed and why.
  - Each recommendation stores a copy of its inputs and the versions of model, prompt, rules and profile.
- **Measure whether the adviser is worth it.**
  - Record whether he acted on each recommendation and what happened.
  - Report cost per accepted recommendation, critic rejection rate and monitor false positives.

  This is the only way to answer the open question "does the adviser add enough over the monitors".
- **Start with five or six monitors:**
  - the 50/30/20 split;
  - savings rate;
  - category spikes (this overlaps "lifestyle creep");
  - new recurring charges;
  - card dues and utilisation;
  - emergency fund.
- **Tax regime choice** is a once-a-year decision with slabs that change every budget. The Zoom-Out reviewer suggests the Income Tax Department's calculator instead of a monitor.

#### H. Running on a laptop

- **Things that fail silently:**
  - Jobs and alerts do not run while the machine sleeps.
  - The nightly backup goes to the same disk.
  - ~~Docker Desktop's "Clean / Purge data" deletes volumes.~~ No longer applies: there is no Docker (open decision 2).
  - Aspire is a development tool, so there is no defined way to run the app day to day.
- **Direction:**
  - One ASP.NET Core process that serves the built React bundle. It runs as a Windows service under the dedicated account from B3, so it starts with the machine.
  - Backups to an encrypted external drive, before every migration and every import.
  - A restore test each month.
  - Keep the original files, encrypted, so the ledger can be rebuilt.
  - Full-disk encryption.
  - A heartbeat for each job.
  - "Last import" and "last backup" on the dashboard.
  - A health page that names what is down and how to fix it.
- **Alerts.** Data changes only at import, so dated reminders can be worked out then: card due dates, the PPF minimum deposit, ITR, insurance renewals. Export them as an `.ics` calendar file with vague titles and stable IDs, and his phone reminds him with the laptop off. → Open decision 6.
  - **Decision (author, 2026-12-06): deferred.** No phone alerts, due-date notifications, `.ics` export or push in v1. The Windows app comes first.
  - **Recorded for later:**
    - With a monthly session, a due date read from a statement can arrive after it has passed. For example, a statement generated on the 5th is due on the 25th, but the session is on the 3rd of the next month.
    - So when this is revisited, start from recurring events: the due day stored on each card account, plus yearly deadlines (ITR on 31 July, the PPF minimum by 31 March, insurance renewals). Export them once as a recurring `.ics`, with vague titles and no amounts.
    - Until then, auto-debit of the full card balance, set up with each issuer, guards against late fees. That is outside the app.
- **Network.**
  - Listen only on localhost and the Tailscale interface. Never enable Tailscale Funnel.
  - API responses send `Cache-Control: no-store`. The service worker never caches `/api` and forces an update on deploy.
  - Decide what, if anything, may be cached on the phone.
  - A Tailscale HTTPS certificate publishes the machine's name in public certificate logs (minor).
  - Phone access needs login. Replace the ERD's multi-user email/password model with single-owner authentication, or defer phone access. → Open decision 9.
  - **Decision (author, 2026-12-06): phone access is deferred**, along with alerts ("first focus on the Windows app"). v1 listens on localhost only. There is no login, no Tailscale, no PWA and no service worker. The items above apply only when phone access is revisited.

#### I. Stack size

- **About ten moving parts:**
  - Docker Desktop and Aspire (Docker removed by open decision 2);
  - Hangfire with its database storage;
  - Tailscale and PWA push;
  - a Python helper and Ollama;
  - Motion, GSAP, and Rive/Lottie.

  Each one is another place for the "buggy" failure the success definition rules out.
- **Proposed default for v1:** one ASP.NET Core process plus a database.
  - An in-process background queue instead of Hangfire, unless a real schedule needs one. If Hangfire stays: its own schema, thin jobs taking only IDs, fixed recurring-job IDs.
  - **Decision (author, 2026-12-06): no Hangfire.**
    - Each dropped file or LLM task is a database row with a status (pending, running, done, failed).
    - A `BackgroundService` processes pending rows, and on startup resumes anything left pending.
    - LLM tasks are never retried automatically; he clicks Retry.
    - Failures appear on the health page.
    - Because SQL Server Express has no SQL Server Agent, the app's own timer runs `BACKUP DATABASE`, with a Windows Task Scheduler entry as the fallback.
  - One animation library (Motion).
  - A static mascot until the adviser exists. The mascot is never the only signal of severity.
  - Defer OCR, Ollama, push and Tailscale until needed.
  - Pin versions.
  - Give each component a one-line justification in `decisions.md`.
- **Database.** The Zoom-Out reviewer proposed SQLite as a single file, where backup is a file copy. The others assumed PostgreSQL.
  - **Decision (author, 2026-12-06): SQL Server Express** as a Windows service that starts with the machine.
  - LocalDB is used for development and tests.
  - There is no Docker anywhere.

#### J. Running the coding agent

- `AGENTS.md`, `progress.md` and `decisions.md` will drift apart. Name one of them as the source of truth for current decisions.
  - **Decision (author, 2026-12-06):** `docs/decisions.md` is the source of truth. `AGENTS.md` holds standing rules and links to it. `progress.md` records status only and never restates a decision.
- Each phase ends with something he uses on his real data, not just with passing tests.

### Nits

- Detect subscriptions from recurring charges and ask him to confirm them, instead of typing them in.
- Show USD holdings with the FX rate used and its date.
- A mascot that stays sad about something he cannot fix soon, such as an insurance gap, will be ignored.
- Error messages name the check, the place and both values. For example: "Running balance breaks at page 3, row 14: expected ₹41,250.00, found ₹41,520.00."
- The manual-review queue shows the source page next to the extracted rows, which he can edit, and re-validates after each fix.

### Contradictions and how to resolve them (Inventive Catalyst)

| Contradiction | Way to resolve it | Ideal result |
| --- | --- | --- |
| Importing often from overlapping sources vs never counting twice | Immutable statement lines with natural keys; matching that gives the same result on every run; labels attached by key | Any document, any number of times, in any order → the same ledger |
| A trusted net worth vs no live data | Valuations kept separate from money movements; every value dated and sourced; estimates labelled | Every net-worth figure says how old it is and where it came from |
| Accurate extraction vs privacy and cost | CSV for banks; `casparser` for the CAS; the LLM extracts the remaining PDFs from pseudonymised text only, and code checks the totals (author's choice over LLM-written templates) | No real identifier leaves the machine, and no wrong row is posted without passing the checks |
| Keeping real data from the agent vs parsers that work | A local scrubber that keeps the layout and fakes the values | Tests use his banks' real layouts but none of his data |
| Proactive alerts vs a laptop that is often off | Deferred by the author. When revisited: recurring `.ics` events from each card's due day and the yearly deadlines, imported once | Reminders arrive on time even if the laptop stays shut for a week |
| Personal advice vs cost, trust and LLMs that agree too readily | Code computes every number; the LLM ranks, explains and cites; advice is re-run only when flags change | The LLM is called only when something new happens, and every claim it makes can be checked mechanically |
| A polished product vs getting into daily use | A thin working path first; polish on real data | Every phase ends with something he uses |

## Goals vs. Non-Goals

**In-scope goals:**
- **Imports:**
  - SBI and Axis statements (CSV/XLSX preferred);
  - credit card statements;
  - CDSL CAS;
  - US broker holdings;
  - payslip, Form 16, EPF and PPF figures;
  - hand-entered FDs/RDs, insurance and loans/EMIs.
- One ledger in which nothing is counted twice, whatever the overlap or import order.
- Spending analytics by category, with a need/want/savings split. Partial months and the unlabelled share are visible.
- Net worth built from dated valuation snapshots. Each part shows its date and source, and estimates are labelled.
- A monthly import session (about 30 minutes, timed by the app) that covers imports, the review of unknown counterparties and pending transfers, and closing the month. Extra imports are allowed at any time.
- Deterministic monitors, starting with 50/30/20.
- LLM-assisted explanations and advice:
  - they cite verified rules and the profile;
  - code checks their numbers;
  - whether he acted on them is recorded.
- **Privacy:**
  - data stays on his personal machine;
  - LLM calls are pseudonymised, use `store:false` and are capped;
  - the coding agent never sees real data.
- A light-theme UI with a high level of finish, polished on real data.

**Out-of-scope non-goals:**
- Live market prices, bank APIs, Account Aggregator, reading SMS.
- Multiple users, and advice to anyone other than the owner.
- Depreciating gadgets as assets.
- Dark mode.
- In v1: phone access, login, reminders and notifications (deferred, Major H).

## Alternatives Weighed

- **Use an existing finance app.** Rejected by author: he wants an app of his own, built from scratch.
- **Read bank SMS.** Rejected during ideation: an iPhone app cannot read SMS, and small UPI payments often send none.
- **Account Aggregator.** Set aside during ideation. It suits apps that serve other users; reconsider if TrueTally is ever opened to others.
- **MongoDB.** Rejected during ideation: a ledger is relational and needs exact decimal arithmetic and constraints.
- **PostgreSQL (in Docker or native).** Rejected by author in favour of SQL Server Express. He knows SQL Server, and it runs as a Windows service with no Docker. Cost: SQL Server has no deferred constraints, so sum-to-zero uses a posted-flag trigger instead.
- **SQLite.** Rejected by author. It has no exact decimal type, and it cannot enforce sum-to-zero inside the database.
- **Single-row ledger with classification.** Rejected by author in favour of light double-entry. Single rows cannot represent salary breakdowns, EMI conversions, partial refunds or split bills without conventions that every report must know.
- **Hangfire.** Rejected by author. Its default 10 retries multiply LLM spend, and the failed jobs it keeps hold arguments and exception text (a privacy leak under B3). A status column on each task row gives restart safety without it.
- **Weekly bank downloads as the designed routine.** Rejected by author in favour of a monthly session: weekly downloads mean about 8–10 OTP logins a month, only to get a fresher dashboard in mid-month.
- **Automatic month closing.** Rejected by author; he closes months himself from a checklist the app builds.
- **LLM-written issuer templates (parsers that run locally).** Rejected by author. Each template is development work and breaks when a layout changes. LLM extraction costs well under ₹100 a year, and code checks catch its errors.
- **Hand entry for payslip, Form 16, EPF and PPF.** Rejected by author: he wants documents read, not typed in.
- **Sending the CAS to the LLM.** Rejected by author: `casparser` is exact, and it keeps the document with the most PAN data off the API.
- **A Cash wallet account with month-end counts or logged cash spends.** Rejected by author: it adds a step to every close for a small share of spending. ATM withdrawals count as spending instead.
- **Blazor for the UI.** Rejected during ideation: the React ecosystem (shadcn/ui, Motion, chart libraries) fits the UI goal better. C# stays on the backend.
- **A Python-only backend.** Rejected during ideation: the author's strength is C#. Python is only an optional helper, for example for `casparser`.
- **A local LLM (Ollama) as the default.** Set aside during ideation: lower extraction quality and hardware cost. It remains swappable behind the gateway.
- **OpenAI Files, Assistants, Batch and vector-store APIs.** Rejected during ideation: they keep data until it is deleted.
- **Live market prices.** Rejected by author: he wants "a window, not live".
- **Tracking gadgets as assets.** Rejected by author: they are expenses, with no plan to resell.
- **Dark mode.** Rejected by author.

## Key Decisions & Staging for Next Steps

### Decided by the author

1. He builds his own app from scratch.
2. It runs only on his personal machine. Statements and the database never leave it, except pseudonymised text sent to the LLM.
3. Tracking and the adviser are both in scope. The adviser comes after tracking passes the checkpoint (staging step 5).
4. No live data; the app changes only on import.
5. The LLM budget is nominal, and rises only if the value is shown.
6. It is built with Google Antigravity (Gemini Hydrogen), with stronger models for planning. Backend in .NET, frontend in React.
7. Light theme. **References, named by content:**
   - **Base style:** the blue/white minimal finance dashboard with the dot-matrix expense chart.
   - **From the orange fintech dashboard:** the savings-goals card layout, and a mascot in the same spirit (soft, friendly, with moods). The TrueTally mascot is original artwork, not a copy of that character.
   - **From the dark blue glass admin:** motion feel only (how elements enter and respond), built with Motion. Not its dark theme, glass surfaces or GSAP.
   - The images are stored in `docs/design/reference/` with descriptive file names.
8. Build order: the reviewers' staging, with design tokens and the app shell in Foundations (B5).
9. Ledger: light double-entry with sum-to-zero enforced in the database (Major A).
10. Database: SQL Server Express as a Windows service; LocalDB for development and tests; no Docker (Major I).
11. Document routes: bank statements (PDF only, read from the text layer) and UPI narrations in code; CAS through `casparser`; all other PDFs through LLM extraction with code checks; identity list replaced by exact match (Major D; bank format corrected 2026-12-07).
12. Cash: an ATM withdrawal counts as spending at once ("Cash, not itemised"); no wallet account or counts (Major A).
13. US broker: INDmoney spreadsheet export parsed in code; FX rate from INDmoney, stored with each snapshot (Major C).
14. LLM cap: $2 a month, enforced locally before every call; auto-recharge off (Major F).
15. Critic: code checks only at first; a language critic is added only if measured disputes justify it (Major G).
16. Rule book: one Markdown file per rule in `rules/`, loaded into an immutable versioned table at startup (Major G).
17. Reminders and phone access: deferred. v1 is a Windows app on localhost with no login, alerts or push (Major H).
18. Checkpoint: two consecutive closed months that pass the checks in staging step 5, before design, monitors and adviser work.

### Reviewer consensus (adopted by the author, 2026-12-06)

The author adopted every remaining direction in Major findings A–J and the Nits as written, with the decisions above taking precedence where they differ. In summary:
- Replace the draft ERD with a v1 schema before Phase 2 (B1).
- Immutable statement lines with row-level keys, and labels attached by key (B2).
- Keep real data separate from the agent; ID-only logs; migration discipline (B3).
- Track coverage; monitors run on closed periods only (B4).
- A thin working path first, and the API contract before any UI (B5).
- A designed import routine: drop zone, stored passwords, freshness panel (B6).
- Net worth from valuation snapshots (Major C).
- Parse bank statements in code, with no LLM (Major D). They are PDF only (2026-12-07).
- An LLM call log, a local monthly cap, and retries off for LLM jobs (Major F).
- Code checks the adviser's numbers and citations; recommendations have a lifecycle and are measured (Major G).
- Transfers are classified out of spending whether or not they are paired; one classification scheme with an "Unclassified" bucket; every relabel states whether it applies to the past or only from a date (Major A).
- Counterparty rules on VPA, payee name or descriptor; bulk labelling; "Unlabelled ₹X" always shown (Major B).
- Backups to an encrypted external drive before each import and migration; a monthly restore test; encrypted originals; full-disk encryption; a health page (Major H).
- Motion as the only animation library; a static mascot until the adviser; pinned versions (Major I).
- **One source of truth (Major J):** `docs/decisions.md` holds every decision. `AGENTS.md` holds only standing rules and links to it. `progress.md` holds only status.

### Open decisions for the author

1. **Ledger shape:** ~~a light double-entry journal, or single rows plus classification?~~ **Decided: light double-entry** (see Major A).
2. **Database:** ~~PostgreSQL in Docker (pinned image), or SQLite as one file?~~ **Decided: SQL Server Express**as a Windows service, LocalDB for tests, no Docker (see Major I).
3. **Background jobs:** ~~Hangfire, or an in-process queue?~~ **Decided: in-process `BackgroundService`; the database row is the job; no automatic LLM retries** (see Major I).
4. **Document routes:** ~~CAS through `casparser` or the LLM? Payslip, Form 16, EPF and PPF by hand or the LLM? Card PDFs through the LLM or LLM-written templates?~~ **Decided: `casparser` for the CAS; LLM extraction with code checks for card statements, payslip, Form 16, EPF and PPF** (see Major D).
5. **Cash:** ~~treat ATM withdrawals as spending ("Cash, not itemised"), or do periodic cash counts?~~ **Decided: an ATM withdrawal counts as spending at once ("Cash, not itemised", a want by default)** (see Major A).
6. **Reminders:** ~~`.ics` calendar export, web push, or both?~~ **Decided: deferred; no reminders or notifications in v1. Start from recurring `.ics` when revisited** (see Major H).
7. **Critic:** ~~keep a language critic, use code checks only, or both?~~ **Decided: code checks only at first; add a checklist language critic only if disputes show judgement errors** (see Major G).
8. **Rule book:** ~~a versioned table in the app, or a hand-maintained `rules.md`?~~ **Decided: one Markdown file per rule in `rules/`, loaded into a versioned table at startup** (see Major G).
9. **Phone access and login:** ~~in v1 or later?~~ **Decided: later. v1 is localhost-only with no login** (see Major H).
10. **Monthly LLM cap:** ~~what number?~~ **Decided: $2 a month, hard stop, with a warning at 80%** (see Major F).
11. **US broker:** ~~which one, and where does the FX rate come from?~~ **Decided: INDmoney spreadsheet export parsed in code; INDmoney's FX rate stored with each snapshot** (see Major C).

### Proposed staging (replaces phases 0–9 once agreed)

1. **Foundations.**
   - v1 schema and API contract (OpenAPI).
   - Design tokens (accent colour, type scale, 4px spacing) and the app shell (layout, navigation). No polished screens.
   - Real and development databases kept apart, with backups.
   - Logging rules.
2. **Thin working path.** SBI statement PDF → statement lines → ledger → one spending chart with need/want, in use within the first week.
3. **Ledger complete.**
   - Axis import.
   - Counterparty rules.
   - Review screen for unknown payees and pending transfers.
   - Coverage tracking, the closing checklist and the session timer.
   - Transfers with pending states.
4. **Other documents and net worth.**
   - The LLM gateway: pseudonymiser with the identity list, pre-send scanner, `store:false` test, token pre-check, `llm_calls` log and caps.
   - LLM extraction with code checks: card statements one issuer at a time (Axis for both Axis cards, then SBI Card, then ICICI), then payslip, Form 16, EPF and PPF.
   - CAS through `casparser`.
   - INDmoney spreadsheet import in code (transactions and holdings).
   - Manual entry forms (FDs/RDs, insurance, loans).
   - Valuation snapshots.
5. **Checkpoint (author, 2026-12-06): two consecutive months closed through the monthly session.** No new features are built during it, only fixes. Each month passes when:
   - every account's ledger balance matches its statement's closing balance;
   - the session takes about 30 minutes or less;
   - under 10% of transactions are unlabelled;
   - from the second month on, no bug forced a correction to past numbers.

   A failed month is fixed and the count restarts.
6. **Design system** applied to real data, building on the Foundations tokens. Includes the mascot as a static image.
7. **Monitors.** Five or six, shown in the app.
8. **Adviser.**
   - Code checks on numbers and citations.
   - Recommendation lifecycle.
   - Measure whether he acts on the advice.
9. **Deferred items,** only where a need has appeared: OCR, Ollama, reminders (recurring `.ics`, then push), phone access with login.

### Facts checked (2026-12-06)

A research subagent checked these against primary sources. All six hold, with the corrections noted.

- **Aspire and PostgreSQL 18: true.** This no longer matters after open decision 2 (no PostgreSQL, no Docker). Kept for the record.
  - Aspire 13.4.0 (June 2026) changed the default PostgreSQL image from 17.6 to 18.3. The current default is 18.6.
  - Version 18 mounts its data at a new path, so a volume created under 17 fails to start.
  - The tag can be pinned with `WithImageTag(...)` before `WithDataVolume()`.
  - The release notes did not mention the break. ([aspire#17907](https://github.com/microsoft/aspire/issues/17907))
- **`casparser` needs the original PDF: true.**
  - Re-printed or "Save as PDF" copies are rejected.
  - It is MIT-licensed, supports CDSL (as well as NSDL, CAMS and KFintech), and parses fully offline.
  - The only network step is the optional `casparser-isin --update`. ([README](https://github.com/codereverser/casparser))
- **Microsoft.Extensions.AI telemetry can capture message content: true.**
  - `OpenTelemetryChatClient.EnableSensitiveData` defaults to `false`.
  - It becomes `true` if `OTEL_INSTRUMENTATION_GENAI_CAPTURE_MESSAGE_CONTENT=true`. Setting the property in code overrides the variable.
  - So set it to `false` explicitly in code.
- **Income-tax Act 1961 vs 2025: true.**
  - Up to FY 2025-26, the 1961 Act applies. From tax year 2026-27, the 2025 Act applies.
  - **Form 16 becomes Form No. 130**, under the Income-tax Rules, 2026. Form 16A becomes Form No. 131.
  - The importer and the rule book need both names.
- **Hangfire keeps failed jobs: true.**
  - Failed jobs, with their arguments and exception details, stay until deleted.
  - The default is 10 automatic retries.
- **OpenAI `store` defaults: true.**
  - Chat Completions defaults to `store: false`. Responses defaults to `store: true`.
  - Abuse-monitoring logs may still be kept for up to 30 days.
  - In Microsoft.Extensions.AI.OpenAI, set `ChatOptions.RawRepresentationFactory` to return options with `StoredOutputEnabled = false`. `AdditionalProperties` does not reach `store`.

### Statement samples checked (author, 2026-12-07)

Checked against redacted samples of his own statements. No personal values are recorded here.

- **UPI reference: present on both banks.**
  - Axis: `UPI/P2A/<12-digit ref>/<name>/<note>` for payments to people, and `UPI/P2M/<ref>/<merchant>/...` for payments to merchants. P2A/P2M is a free signal for classification.
  - SBI: `UPI/CR/<ref>/<name>/<bank>/<vpa>/<note>` and `UPI/DR/...`.
  - A self-transfer from Axis to SBI shows the same reference on both sides, so transfers can be paired on the reference (Major A).
- **SBI cuts off names and VPAs** (for example a name cut to its first 8 characters, or a VPA cut after `@` plus one letter). Counterparty rules must match a VPA by prefix or fall back to the name; an exact VPA match is not enough (Major B).
- **Other narration types seen:**
  - Axis: `RD/<number>/` (recurring deposit; a transfer to an asset, not spending).
  - SBI: `IMPS/<ref>/...`, `DIRECT DR` (no detail; goes to review), `ACHDr <mandate ref> <name>` (NACH debits such as SIP mandates), and `ACHCr <ref> <name>` (dividends and other credits).
  - The same NACH mandate prints with different name lengths (`INDIAN CLEARING CORP` / `INDIAN CLEARIN`). Rules key on the mandate reference, not the text.
- **Rows can repeat (B2).** SBI showed two ₹3,000 ACH debits on one day with the same mandate reference. This confirms the B2 key needs its occurrence index. The running balance stays a check, not part of the key.
- **Layouts differ by bank. One parser per bank, with no shared column map:**
  - Axis: `Tran Date` (DD-MM-YYYY), `Chq No`, `Particulars`, `Debit`, `Credit`, `Balance`, `Init. Br`. The opening balance is printed as a row.
  - SBI: `Date` (DD-MM-YY), `Transaction Reference`, `Ref.No./Chq.No.`, `Credit`, `Debit`, `Balance`. Credit comes before debit. Opening and closing balances are printed above and below the table.
  - Both print a running balance, so every row can be checked against the one before, and the closing balance against the ledger (staging step 5).
- **Card statements: PDF only** for Axis, SBI Card and ICICI. All cards take the LLM extraction route with code checks (decision 11).
- **INDmoney samples: two reports, neither a holdings report.** A separate holdings export exists (see below).
  - **LRS report:** a summary block, then a table: `Transaction Date` (YYYY-MM-DD), `Bank Used`, `Money Movement` (Deposit/Withdrawal), `INR Amount`, `GST Charged`, `TCS Charged(Indicative)`, `Bank Fixed Fee`, `Exchange Rate`, `USD Amount`, `Broker`. A disclaimer block follows the table.
    - `-` means empty.
    - USD withdrawals are negative.
    - A withdrawal through a non-partner bank has a blank bank and exchange rate 0. The rate then comes from the matching bank credit.
    - The summary totals equal the sum of the rows, so the parser checks this.
  - **Wallet statement:** `Date`, `Type` (BUY, COMMISSION, …), `Description`, `Money Movement` (Money In/Money Out), `($) Amount`, `Ticker`, `Quantity`, `($) Price`, `($) Commission`, `($) Updated Trade Balance`, `($) Updated Withdrawable Balance`.
    - Amounts are unsigned; the sign comes from `Money Movement`.
    - Quantities have 8 decimal places, so the schema uses `decimal(18,8)` for quantity.
    - Commission is posted as its own row on the next day.
    - Cells can carry stray line breaks, so the parser trims them.
  - **Effect on decision 13:**
    - The LRS rate is the rate on the day of each deposit, not a valuation rate.
    - Holdings are rebuilt from the wallet statement's trades.
    - A valuation snapshot needs a price for each ticker and a USD→INR rate on the snapshot date, from the INDmoney app or entered by hand.

**Answered by the author (2026-12-07):**
- **Axis and SBI statements come only as PDF.** This changes decision 11: there are no bank CSVs. Bank tables are read in code from the PDF's text layer with a PDF library (for example PdfPig, MIT-licensed), still with no LLM. If the text layer has no table, the import is rejected; it does not fall back to the LLM. PDF passwords use the stored passwords from B6.
- **INDmoney exports are `.xlsx`, and a holdings export exists.** The holdings export provides the valuation snapshot, and the trades in the wallet statement cross-check it.
  - **Holdings export layout (sample checked 2026-12-07):** a header block (`Holdings Details`, `As Of Date` as YYYY-MM-DD, an account number), blank rows, then a table, then a disclaimer block.
  - **Columns:** `Symbol`, `Name`, `Quantity`, `($) Cost Price`, `($) Invested`, `($) Market Price`, `($) Market Value`, `($) Unrealized P&L`, `Broker`. The screenshot cut off the last four names; the parser matches them by prefix (`($) Cost Pri`, `($) Market P`, `($) Market V`, `($) Unrealiz`) and the exact names are confirmed on the first real import.
  - **Checks the numbers support:** `Quantity × Market Price = Market Value` and `Market Value − Invested = Unrealized P&L`, both to 4 decimals. Quantities run to 7 decimal places here and 8 in the wallet statement, so `decimal(18,8)` holds both.
  - **Tolerance:** INDmoney's disclaimer allows a mismatch of up to $0.10 from rounding. The cross-check of holdings against rebuilt wallet trades uses that tolerance per ticker; a larger gap goes to review.
  - **The snapshot date is `As Of Date`,** not the import date.
  - **No FX rate in this file.** The USD→INR rate for the snapshot date is still entered by hand or taken from the INDmoney app (decision 13).
  - The account number in the header is on the identity list and is never sent to the LLM (this file never goes to the LLM anyway).
- **An external backup drive is available** (Major H).
- **Windows 11 Insider.** Insider is an update channel, not an edition. Check Settings → System → About: if the edition is Pro, BitLocker is available. Insider builds are pre-release and can break things, so the backups and the monthly restore test matter even more.

**Confirmed by the author:** "Form 18" in the original notes means Form 16, the salary TDS certificate (Form No. 130 from tax year 2026-27).
