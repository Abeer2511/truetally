# How do Health checks, 3-tier backups, diagnostic bundles, and Reset imports work?

Category: Health, Backups & Security
Tags: health, backups, external drive, restore test, diagnostic bundle, jobs, retry, reset imports, wipe, security

Open **System -> Health** (`/health`) to check database readiness, manage encrypted backups, confirm external drive copies, retry failed jobs, export diagnostics, or wipe imported test data. (If any check needs attention, the **Health** sidebar link shows an **Attention** badge.)

---

### 1. The 8 System Checks on `/health`
- **Database (`database`):** Confirms SQL Server Express (`.\TRUETALLY` in production, LocalDB in dev) is reachable and up to date. If migrations are missing (`schema_behind`), data endpoints pause with `503` until you apply the migration script (`.\scripts\migrate.ps1`).
- **Background jobs (`jobs`):** Shows `OK` when zero jobs failed; otherwise lists them under **Background jobs needing attention** with a **Retry** button.
- **Local & mirror backups (`backups`):** Runs automatically daily at `21:00`, before every import commit (`pre_import`), and on demand. Turns amber if no completed backup exists within `48 hours` or if a configured mirror copy missed.
- **External drive copy (`external_drive`):** Reminds you if more than **30 days** have passed since you last confirmed copying your encrypted backup to an external drive.
- **Backup encryption key (`data_key`):** Confirms the service account can read the DPAPI-protected AES-256-GCM key (`data.key`). Never creates a silent empty replacement key on health checks.
- **Disk space (`disk_space`):** Warns below `2 GB` free; turns `Down` below `256 MB` free.
- **Monthly restore test (`restore_test`):** Reminds you if no restore verification has run within **35 days**. Run `.\scripts\restore-test.ps1` to turn it green.
- **OpenAI API key (`openai_key`):** Confirms whether the DPAPI-encrypted OpenAI key is configured and whether the last AI call succeeded (`OK`) or failed (`Attention`).

---

### 2. Three-tier backups & confirming external copies
1. **Tier 1 — Local encrypted backups:** TrueTally keeps the last **14** AES-256-GCM encrypted `.bak.enc` files in `C:\TrueTally\data\backups\`.
2. **Tier 2 — Automatic secondary mirror:** If **External backup mirror folder** is set in **Settings** (e.g. `D:\TrueTally-backup`) and contains `truetally-backup.marker`, TrueTally automatically mirrors every completed `.bak.enc` there (`Mirror = Copied` in **Recent backups**).
3. **Tier 3 — Manual external / offline copy:**
   - Manually copy `recovery-key.json` and the latest `truetally-*.bak.enc` onto an external drive or offline storage.
   - Open **System -> Health** (`/health`), and under **Backups and diagnostics**, tick **Copied to external drive**. This records the timestamp on the latest completed backup and clears the 30-day reminder.
- Click **Back up now** at any time to run an immediate encrypted backup + mirror copy.

---

### 3. Downloading a diagnostic bundle (safe troubleshooting)
If something breaks and you want help diagnosing it:
1. Open **System -> Health** (`/health`).
2. Under **Backups and diagnostics**, click **Download diagnostic bundle**.
3. This downloads `truetally-diagnostics-YYYY-MM-DD.json`. It contains **only** app/parser versions, table row counts, job states/error codes, and the last 200 PII-free log lines—never descriptions, names, VPAs, amounts, balances, passwords, or prompt text.

---

### 4. Retrying background jobs & viewing AI local usage
- **AI extraction & local usage:** Shows your configured model, monthly call count, input/output tokens, estimated USD cost, and any **Soft monthly AI cost warning** (calls are never hard-blocked).
- **Background jobs needing attention:** Appears whenever jobs are `pending`, `running`, or `failed`, showing the linked filename and error code, with a **Retry** button on failed jobs.

---

### 5. Reset imports & ledger (`Reset imports & ledger...`)
Use this at the bottom of **System -> Health** (`/health`) if you want to clear test statements and start fresh without recreating accounts or rules:
- **What is permanently deleted:** Every uploaded document (including undone and rejected files), staged/statement lines, derived AND manual ledger entries (including opening balance entries), labels, extraction reviews, transfer pairings, month closes, and import jobs—and every account's **Opening balance** resets to `₹0.00`.
- **What stays intact:** Your **Accounts**, **Categories**, **Counterparties**, **Counterparty rules**, **SIPs**, **Insurance/Loan/Valuation portfolio records**, and **Settings**.
- **Steps:**
  1. Click **Reset imports & ledger...**.
  2. Tick **I understand this permanently wipes all imported statements, manual ledger entries, and reviews, and sets every account opening balance to ₹0.00.**
  3. Enter your **Unlock passphrase** (a pre-reset encrypted backup is saved automatically before wiping).
  4. Click **Confirm & reset**.
