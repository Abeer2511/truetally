# What CLI admin tasks, PowerShell scripts, and disaster recovery steps exist?

Category: Admin & Operations
Tags: cli, tasks, set-passphrase, set-openai-key, create-recovery-key, recover, restore-test, decrypt-backup, deploy, migrate, disaster recovery, truetally-svc

While everyday use happens in the browser, key management, deployments, database migrations, and disaster recovery are owner-operated PowerShell and CLI procedures on your Windows machine.

---

### 1. Production vs. Development boundary
- **Production (`TrueTally` Windows service):** Runs under the dedicated `truetally-svc` Windows account on `http://127.0.0.1:7410`, connected to SQL Server Express `.\TRUETALLY`, storing DPAPI keys, logs, and encrypted backups under `C:\TrueTally\`.
- **Development (`LocalDB`):** Runs under your everyday Windows login on `http://localhost:5080` (API) + `http://localhost:5173` (Vite proxy) against `(localdb)\MSSQLLocalDB`, using passphrase `dev`.

---

### 2. Service-account CLI tasks (`--task`)
Tasks that touch DPAPI-protected keys must run as `truetally-svc` using `runas /user:truetally-svc /profile`:

```powershell
runas /user:truetally-svc /profile "C:\TrueTally\app\TrueTally.Api.exe --environment Production --task <task-name>"
```

- **`--task set-passphrase`:** Prompts twice (without echo) and writes the PBKDF2-SHA256 hash (`600,000` iterations) to `C:\TrueTally\data\keys\unlock.json`. Run any time to change your browser unlock passphrase.
- **`--task set-openai-key`:** Prompts for your OpenAI API key and saves it DPAPI-encrypted under `truetally-svc`.
- **`--task create-recovery-key --out D:\TrueTally-backup\recovery-key.json`:** Prompts for a **recovery passphrase** (keep separate from your unlock passphrase in your password manager) and wraps the backup data key into `recovery-key.json`.
- **`--task restore-test`:** Decrypts the newest `.bak.enc`, restores to scratch database `TrueTally_RestoreTest`, verifies table row counts & posting sums, drops the scratch DB, and records `restore_verified_at` (normally launched via `.\scripts\restore-test.ps1`).
- **`--task decrypt-backup --in <path.bak.enc> --out <path.bak>`:** Decrypts a backup `.bak.enc` file for manual SQL restore.
- **`--task recover --recovery-key <path\recovery-key.json>`:** Prompts for your recovery passphrase, unwraps the original backup data key, and re-wraps it under the current machine/account's DPAPI (required on a new PC or after reinstalling Windows).
- **`--task seed-dev`** *(Development LocalDB only)*: Refuses non-LocalDB connections; seeds synthetic accounts and committed scrubbed fixtures for dev testing.

---

### 3. Repository scripts (run from repo root)
- **`.\scripts\migrate.ps1`** (normal PowerShell window): Generates a reviewable idempotent SQL migration script in `artifacts\migrate-<timestamp>.sql`. Always take an encrypted backup first (**Health -> Back up now**), read the SQL script, stop `TrueTally`, apply via `sqlcmd -S .\TRUETALLY -U tt_admin -d TrueTally -I -b -i artifacts\migrate-<timestamp>.sql`, and record the newest migration ID in `artifacts\last-applied-migration.txt`.
- **`.\scripts\deploy.ps1`** (elevated PowerShell window, clean `git status`): Publishes .NET Release binaries + built React UI (`wwwroot`), checks `artifacts\last-applied-migration.txt`, stops `TrueTally`, mirrors to `C:\TrueTally\app`, restarts the service, and checks `/api/health/live`.
- **`.\scripts\restore-test.ps1`** (normal PowerShell window): Prompts for `truetally-svc`'s password and runs `--task restore-test`.

---

### 4. Disaster recovery (moving to a new PC or Windows reinstall)
Changing `truetally-svc`'s password preserves DPAPI keys, **but reinstalling Windows or deleting/recreating the account does not**. Keep these outside git (in your password manager + offline drive):
- **TrueTally recovery passphrase** (mandatory to unwrap `recovery-key.json`)
- `recovery-key.json` + newest `truetally-*.bak.enc`
- `truetally-svc`, `tt_admin`, and unlock passphrases

**New-machine steps:**
1. Follow the first-install setup (create `truetally-svc`, SQL Server Express `TRUETALLY`, `C:\TrueTally\` permissions, deploy, apply migrations, set unlock passphrase).
2. Copy `recovery-key.json` and the newest `.bak.enc` to `C:\TrueTally\data\`.
3. Run `--task recover --recovery-key C:\TrueTally\data\recovery-key.json` as `truetally-svc` and enter your recovery passphrase.
4. Stop `TrueTally`, run `--task decrypt-backup` to produce `restore.bak`, run `RESTORE DATABASE TrueTally FROM DISK='...' WITH REPLACE, CHECKSUM` as `tt_admin`, delete `restore.bak`, and start `TrueTally`.
