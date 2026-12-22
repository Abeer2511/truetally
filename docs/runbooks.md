# TrueTally runbooks

Step-by-step procedures that **he** runs. The coding agent never runs anything in this file, except the parts marked "development".

Conventions:
- "Elevated" means a PowerShell window opened with **Run as administrator**. Everything else runs in a normal window.
- `<you>` is his Windows user name (`$env:USERNAME`).
- Paths come from `docs/architecture.md` §6.
- Each procedure ends with a **Check**. Do not move on until the check passes.

## Contents

1. One-time checks (Windows edition, disk encryption, versions)
2. Service account
3. SQL Server Express (real data)
4. LocalDB (development and tests)
5. Folders and permissions
6. Install the service
7. Unlock passphrase
8. Recovery key and backup drive
9. Deploy a new build
10. Database migrations
11. Backups and the monthly restore test
12. Removing a document password
13. Making parser fixtures: PdfProbe and Scrubber (stage 2 onwards)
14. When something breaks
15. Disaster recovery

---

## 1. One-time checks

Run these in a normal window and write the answers in `progress.md` under "Open checks".

```powershell
(Get-CimInstance Win32_OperatingSystem) | Select-Object Caption, Version, BuildNumber
```
- `Caption` shows **Home** or **Pro**. "Insider" is a release channel, not an edition.

Disk encryption:
- **Pro:** in an elevated window, run `manage-bde -status C:`. `Protection Status` must be `Protection On`. If it is off, turn on BitLocker for C: and save the recovery key to your Microsoft account **and** on paper.
- **Home:** go to Settings → Privacy & security → Device encryption. It must be **On**. If that page is missing, the device does not support it. Record this as a known risk: the database files would be unencrypted at rest. Backups are still encrypted by the app. This machine: Home, Device Encryption on (2026-12-07).

Version checks (after sections 3 and 4):
```powershell
sqllocaldb versions
sqlcmd -S .\TRUETALLY -U tt_admin -Q "SELECT @@VERSION"   # asks for the password
```
- The LocalDB major version must equal the Express major version (D-014). If no LocalDB exists for that Express version, install the Express and LocalDB versions that do pair (for example 2022 for both), and record the choice in `docs/decisions.md`.

**Check:** `progress.md` lists the edition, the encryption state and both SQL versions.

---

## 2. Service account

Elevated window:

```powershell
$pw = Read-Host -AsSecureString "Password for truetally-svc (generate it in your password manager, 32+ chars)"
New-LocalUser -Name "truetally-svc" -Password $pw -PasswordNeverExpires -UserMayNotChangePassword `
  -Description "TrueTally service account"
# Do NOT add it to Administrators or Users.

# Hide it from the sign-in screen
$k = "HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Winlogon\SpecialAccounts\UserList"
New-Item -Path $k -Force | Out-Null
New-ItemProperty -Path $k -Name "truetally-svc" -Value 0 -PropertyType DWord -Force | Out-Null
```

Notes:
- Do **not** deny local logon. The admin tasks in sections 7, 8 and 11 run as this account through `runas`, and `runas` needs an interactive logon. Hiding the account and using a long random password is enough.
- Save the password in your password manager entry "TrueTally service account".
- If you ever change the password, the service stops starting. Update it in `services.msc` → TrueTally → Log On. DPAPI keys survive a password change made this way. They do **not** survive deleting and re-creating the account; see section 15 for that case.

Create the account's profile once, so DPAPI has somewhere to keep its keys:
```powershell
runas /user:truetally-svc "cmd /c echo profile created"
```

**Check:** `Get-LocalUser truetally-svc` shows `Enabled = True`, and the folder `C:\Users\truetally-svc` exists.

---

## 3. SQL Server Express (real data)

1. Download **SQL Server Express** at the pinned version (see `docs/decisions.md`, D-014 and D-020) and choose **Custom** install.
2. Feature: **Database Engine Services** only.
3. Instance: **Named instance `TRUETALLY`**.
4. Service accounts: keep the default engine account, `NT Service\MSSQL$TRUETALLY`.
5. Authentication: **Mixed mode**. Give `sa` a long random password from your password manager; you will disable `sa` shortly. The installer insists on at least one Windows administrator, so keep **Add Current User** for now. Step 7 removes it.
6. Finish the install. Install **SSMS** if you want a GUI.
7. Connect once as yourself (Windows authentication, `.\TRUETALLY`) and run this, replacing `<you>` and `<COMPUTERNAME>`:

```sql
-- Your SSMS login for real data (D-036). Type its password each time; never save it.
CREATE LOGIN tt_admin WITH PASSWORD = '<from password manager>', CHECK_POLICY = ON;
ALTER SERVER ROLE sysadmin ADD MEMBER tt_admin;

-- The app's login
CREATE LOGIN [<COMPUTERNAME>\truetally-svc] FROM WINDOWS;

CREATE DATABASE TrueTally;
GO
USE TrueTally;
CREATE USER [<COMPUTERNAME>\truetally-svc] FROM LOGIN [<COMPUTERNAME>\truetally-svc];
ALTER ROLE db_datareader ADD MEMBER [<COMPUTERNAME>\truetally-svc];
ALTER ROLE db_datawriter ADD MEMBER [<COMPUTERNAME>\truetally-svc];
GRANT EXECUTE TO [<COMPUTERNAME>\truetally-svc];
GO
-- Needed for BACKUP DATABASE from the app (architecture §6)
USE TrueTally;
ALTER ROLE db_backupoperator ADD MEMBER [<COMPUTERNAME>\truetally-svc];
GO
-- Needed for the restore test (it restores under a scratch name and drops it)
USE master;
ALTER SERVER ROLE dbcreator ADD MEMBER [<COMPUTERNAME>\truetally-svc];
```

8. Disconnect. Reconnect as **`tt_admin`** with SQL Server authentication. Then remove your Windows login and disable `sa`:

```sql
DROP LOGIN [<COMPUTERNAME>\<you>];
ALTER LOGIN sa DISABLE;
```

9. Leave TCP/IP **disabled** (the Express default). The app connects over shared memory with `Server=.\TRUETALLY`.

Notes:
- The app's login is **not** `db_owner`, so it cannot change the schema. Migrations run as `tt_admin` (section 10).
- Being a local administrator still lets you recover the instance in single-user mode, so you cannot be locked out for good.

**Check:** in a normal window, `sqlcmd -S .\TRUETALLY -E -Q "SELECT 1"` **fails** with a login error. `sqlcmd -S .\TRUETALLY -U tt_admin -Q "SELECT 1"` asks for the password and works.

---

## 4. LocalDB (development and tests)

LocalDB comes with the SQL Server Express installer ("LocalDB" option) or as `SqlLocalDB.msi`. Install the version that matches section 3.

```powershell
sqllocaldb versions
sqllocaldb create MSSQLLocalDB -s    # if it does not exist yet
sqllocaldb info MSSQLLocalDB
```

The development connection string is `Server=(localdb)\MSSQLLocalDB;Database=TrueTally_Dev;Integrated Security=true;TrustServerCertificate=true`. Tests create and drop `tt_test_<guid>` databases on their own (architecture §9).

**Check:** `sqllocaldb info MSSQLLocalDB` shows `State: Running` after `sqllocaldb start MSSQLLocalDB`.

---

## 5. Folders and permissions

Elevated window. This creates the folders and replaces their inherited permissions.

```powershell
$svc = "$env:COMPUTERNAME\truetally-svc"
$sql = "NT SERVICE\MSSQL`$TRUETALLY"
$root = "C:\TrueTally"

"app","data\keys","data\logs","data\backups" | ForEach-Object {
  New-Item -ItemType Directory -Force -Path (Join-Path $root $_) | Out-Null
}

# Root and app: service reads; SYSTEM and elevated Administrators (deploy) manage
icacls $root /inheritance:r /grant:r "SYSTEM:(OI)(CI)F" "Administrators:(OI)(CI)F" "${svc}:(OI)(CI)RX"

# Data: the service account has full control
icacls "$root\data" /grant "${svc}:(OI)(CI)M"

# Backups: SQL Server's own identity writes and reads .bak files
icacls "$root\data\backups" /grant "${sql}:(OI)(CI)M"
```

Why this works:
- Your normal (non-elevated) windows, and so Antigravity, have no entry here. `Administrators` only applies to an **elevated** process. **Never run Antigravity, its terminal or `npm`/`dotnet` elevated** (AGENTS.md says the same).

**Check:** in a **normal** window, `Get-ChildItem C:\TrueTally\data` fails with *Access is denied*.

---

## 6. Install the service

Do this once:

1. Deploy the initial build into `C:\TrueTally\app` using section 9 (elevated window, repo root):
   ```powershell
   .\scripts\deploy.ps1 -FirstInstall
   ```
   `-FirstInstall` places the files without starting the service and without requiring `artifacts\last-applied-migration.txt` beforehand.

2. Register the Windows service (elevated window):
   ```powershell
   $cred = Get-Credential "$env:COMPUTERNAME\truetally-svc"
   New-Service -Name "TrueTally" -DisplayName "TrueTally" `
     -BinaryPathName '"C:\TrueTally\app\TrueTally.Api.exe" --environment Production' `
     -Credential $cred -StartupType Automatic
   sc.exe config TrueTally start= delayed-auto
   sc.exe failure TrueTally reset= 86400 actions= restart/60000/restart/60000//
   ```

   Granting the "Log on as a service" right: `New-Service` with a credential usually grants it. If the service fails with error 1069, open `services.msc` → TrueTally → Log On, type the password again and press OK. That grants the right.

3. Do **not** start the service yet. Apply the initial database schema migration first using section 10 (**first-install** path: generate and review the script, run it via `sqlcmd` against `TrueTally`, and write `artifacts\last-applied-migration.txt` — skip the section 10 backup and `Stop-Service` steps since `TrueTally` has no tables yet and the service is still stopped).

Block outbound traffic from the service until the LLM gateway goes live in stage 4 (D-043). Elevated window: `New-NetFirewallRule -DisplayName "TrueTally service: block outbound" -Direction Outbound -Program "C:\TrueTally\app\TrueTally.Api.exe" -Action Block`. Local SQL Server and loopback traffic are not affected. **Check:** Health still shows `database` ok. Stage 4 removes this rule.

**Check:** `Get-Service TrueTally` shows `Stopped` with StartType `Automatic`, and `sqlcmd -S .\TRUETALLY -U tt_admin -d TrueTally -Q "SELECT MAX(MigrationId) FROM __EFMigrationsHistory"` prints the newest migration.

---

## 7. Unlock passphrase

Pick a passphrase of 5 or more random words and keep it in your password manager. You type it in the browser to unlock the app (D-031).

The app's admin tasks are subcommands of the same executable. They must run **as the service account**, because that account's DPAPI protects the keys.

Normal window:
```powershell
runas /user:truetally-svc /profile "C:\TrueTally\app\TrueTally.Api.exe --environment Production --task set-passphrase"
```
A console window opens. It asks for the passphrase twice and writes `C:\TrueTally\data\keys\unlock.json`, which holds a PBKDF2 hash, never the passphrase. Run the same command any time you want to change it.

Then start the service (elevated): `Start-Service TrueTally`.

**Check** (normal window):
```powershell
curl.exe -s http://127.0.0.1:7410/api/health/live                  # {"status":"ok"}
curl.exe -s -i http://127.0.0.1:7410/api/accounts                 # HTTP/1.1 401 ... "code":"locked"

$base = 'http://127.0.0.1:7410'
# Wrong passphrase fails with 401 ("code":"wrong_passphrase"):
try { Invoke-RestMethod -Method Post "$base/api/session/unlock" -ContentType 'application/json' -Body '{"passphrase":"wrong"}' } catch { $_.Exception.Response.StatusCode.value__ }
# Right passphrase unlocks and lets /api/health succeed:
$pw = Read-Host -AsSecureString "Unlock passphrase"
$plain = [Runtime.InteropServices.Marshal]::PtrToStringAuto([Runtime.InteropServices.Marshal]::SecureStringToBSTR($pw))
$body = @{ passphrase = $plain } | ConvertTo-Json
$null = Invoke-WebRequest -Method Post "$base/api/session/unlock" -ContentType 'application/json' -Body $body -SessionVariable ttSession
Invoke-RestMethod "$base/api/health" -WebSession $ttSession | ConvertTo-Json -Depth 4
```
`GET /api/health` returns component `"database"` with `"status":"ok"` (and `"restore_test"` / `"backups"` `"warn"` until section 8 and 11 run). *(The browser unlock and Health screens are built later in stage 1 task S1-18.)*

---

## 8. Recovery key and backup mirror / external drive

Without `recovery-key.json` and your recovery passphrase, a Windows reinstall or OS drive failure makes every backup unreadable (D-035).

This machine keeps backups in three layers:
- **Primary local (`C:\TrueTally\data\backups\` on OS SSD):** last 14 encrypted `.bak.enc` files, protected by the `truetally-svc` ACL.
- **Automatic secondary mirror (`D:\TrueTally-backup\` on separate internal HDD, not OneDrive-synced):** receives a copy of every completed `.bak.enc` automatically. Normal access permissions are kept as-is (since the files are encrypted), with `truetally-svc` granted Modify so the service can write there.
- **Manual external / offline copy:** whenever you copy the latest `.bak.enc` and `recovery-key.json` from `D:\TrueTally-backup\` onto an external disk or offline storage, check the confirmation checkbox in the Health screen (or call `PATCH /api/backups/{id}`).

1. Create the mirror folder and marker file on `D:\` (outside OneDrive) and grant `truetally-svc` Modify permission without stripping existing access (elevated window):
   ```powershell
   New-Item -ItemType Directory -Force D:\TrueTally-backup | Out-Null
   New-Item -ItemType File -Force D:\TrueTally-backup\truetally-backup.marker | Out-Null
   icacls D:\TrueTally-backup /grant "$env:COMPUTERNAME\truetally-svc:(OI)(CI)M"
   ```
2. Create the recovery key. Choose a **recovery passphrase**, different from the unlock passphrase, and store it in your password manager as "TrueTally recovery passphrase":
   ```powershell
   runas /user:truetally-svc /profile "C:\TrueTally\app\TrueTally.Api.exe --environment Production --task create-recovery-key --out D:\TrueTally-backup\recovery-key.json"
   ```
   The file holds the data key wrapped with the recovery passphrase (PBKDF2 → AES-GCM). It is useless without the passphrase.
3. Configure `externalBackupPath` (`D:\TrueTally-backup`) and run an on-demand backup using your unlocked `$ttSession` from section 7 (or from the UI once S1-18 is deployed):
   ```powershell
   Invoke-RestMethod -Method Patch "$base/api/settings" -ContentType 'application/json' -Body '{"externalBackupPath":"D:\\TrueTally-backup"}' -WebSession $ttSession
   $job = Invoke-RestMethod -Method Post "$base/api/backups" -WebSession $ttSession
   do { Start-Sleep -Seconds 2; $state = Invoke-RestMethod "$base/api/jobs/$($job.jobId)" -WebSession $ttSession } while ($state.status -in 'pending','running')
   $state.status
   ```
4. When you later copy `recovery-key.json` and the newest `truetally-*.bak.enc` to your external drive, confirm it via the Health checkbox (or before S1-18 is deployed, using `$latest = (Invoke-RestMethod "$base/api/backups" -WebSession $ttSession)[0]; Invoke-RestMethod -Method Patch "$base/api/backups/$($latest.id)" -ContentType 'application/json' -Body '{"copiedToExternal":true}' -WebSession $ttSession`).

**Check:** `Invoke-RestMethod "$base/api/backups" -WebSession $ttSession` shows the newest run with `status: "done"` and `copiedToMirror: true`, `GET /api/health` shows `backups` `"ok"` (and `external_drive` `"ok"` once you confirm an external copy within 30 days), and `D:\TrueTally-backup` contains `recovery-key.json` and one `truetally-*.bak.enc`.

---

## 9. Deploy a new build

The agent builds and tests; you deploy (D-033). Only deploy a commit whose tests pass.

Elevated window, from the repository root:
```powershell
.\scripts\deploy.ps1              # normal deploy
.\scripts\deploy.ps1 -FirstInstall  # first time only: no service exists yet
```

What `deploy.ps1` does, in order:
1. Refuses to run unless elevated, and unless `git status --porcelain` is empty. It prints the commit it is deploying.
2. `dotnet publish src/TrueTally.Api -c Release -r win-x64 --self-contained false -o artifacts\publish`. It also runs `npm --prefix web ci` and `npm --prefix web run build`; the built UI goes into the publish folder's `wwwroot`.
3. For a normal upgrade, checks `artifacts\last-applied-migration.txt` (updated in section 10) and stops if the database is behind the newest migration in the build. On `-FirstInstall`, if `artifacts\last-applied-migration.txt` does not exist yet, it deploys the binaries without starting the service and reminds you to apply the initial migration (section 10) before starting `TrueTally`.
4. Stops the service (unless `-FirstInstall`), copies files with `robocopy artifacts\publish C:\TrueTally\app /MIR /XD logs`, and restarts the service (unless `-FirstInstall`).
5. On normal deploys, polls `http://127.0.0.1:7410/api/health/live` for up to 30 seconds and prints "Deployed <commit>", or the failure.

The service also pauses background workers and refuses data routes (`503 schema_behind`) whenever the database schema does not match its migrations. In that case Health reports "Database schema behind: run migration <name>".

**Check:** `GET /api/health` (and Health → App version in the browser once S1-18 is deployed) shows the new `appVersion`.

---

## 10. Database migrations

The app never runs `Database.Migrate()` against real data (D-061). You apply a reviewed script.

1. **Back up first** *(skip on first install when the database has no tables/data yet and the service is not running)*: unlock the app and run an on-demand backup (`POST /api/backups` or Health → **Back up now** once deployed). Wait until it reports `done`.
2. Generate the script (normal window, repo root):
   ```powershell
   .\scripts\migrate.ps1
   ```
   This runs `dotnet ef migrations script --idempotent --project src/TrueTally.Data --startup-project src/TrueTally.Api -o artifacts\migrate-<timestamp>.sql`. It prints the list of migrations in the build and the path of the script.
3. **Read the script.** Stop and ask the agent to explain any `DROP`, `DELETE`, `UPDATE` without `WHERE`, or column type change. Per AGENTS.md, nothing destructive should be there without a decision you approved.
4. *(Skip on first install if the service has not been started yet.)* Stop the service (elevated): `Stop-Service TrueTally`.
5. Apply it as `tt_admin`:
   ```powershell
   sqlcmd -S .\TRUETALLY -U tt_admin -d TrueTally -I -b -i artifacts\migrate-<timestamp>.sql
   ```
   `-I` enables `QUOTED_IDENTIFIER` (required for filtered indexes) and `-b` stops at the first error. The script is idempotent, so you can run it again after a fix.
6. Record what was applied:
   ```powershell
   Set-Content artifacts\last-applied-migration.txt "<newest migration name printed in step 2>"
   ```
7. On **first install**, continue with section 7 (unlock passphrase, then start the service). On an **upgrade**, deploy (section 9), which puts the updated build in place and starts the service again.

If step 5 fails partway on an upgrade, do **not** start the service. Restore the backup from step 1 (section 15, "Restore a backup") and ask the agent for a fix.

**Check:** `/api/health` shows `"database"` `"ok"` (no "schema behind" warning), and account balances match those before the migration.

---

## 11. Backups and the monthly restore test

Automatic backups (architecture §6):
- daily at 21:00 if the machine is on;
- before every import commit;
- on demand via Health / `POST /api/backups`.

Fourteen local copies are kept in `C:\TrueTally\data\backups\`, and the newest is mirrored automatically to `D:\TrueTally-backup\` whenever `externalBackupPath` is configured and `truetally-backup.marker` is present. When you manually copy the newest `.bak.enc` to an external drive, check the confirmation checkbox on the Health page; Health turns amber after 30 days without a confirmed external copy.

**Monthly restore test** (part of closing a month; takes about 2 minutes):
```powershell
.\scripts\restore-test.ps1
```
The script prompts for `truetally-svc`'s password in the terminal via `Read-Host -AsSecureString` and launches `TrueTally.Api.exe --environment Production --task restore-test` directly under `truetally-svc` with its user profile loaded, failing cleanly if the task exits non-zero or does not report confirmation. The task:
1. decrypts the newest backup;
2. restores it as `TrueTally_RestoreTest`;
3. compares row counts per table and the posting sum per account with the live database;
4. drops the scratch database (failing the restore test if cleanup fails);
5. records `restore_verified_at`.

**Check:** the script prints `Restore test passed`, and `/api/health` (or Health once deployed) shows `restore_test` `"ok"` with `lastRestoreVerifiedAt` set.

---

## 12. Removing a document password

The app never stores or uses a document password (D-042). Remove the password before you upload.

**PDF (bank, card, CAS):**
1. Open the downloaded PDF in Edge or Chrome and type its password.
2. Press Ctrl+P. Under Destination (Edge: Printer), choose **Save as PDF**. Do not choose "Microsoft Print to PDF". Save to Downloads with `-open` at the end of the name.
3. Upload the `-open` file in Import.
4. Delete **both** files from Downloads with Shift+Delete, so they skip the Recycle Bin.

**PDF fallback when Print → Save as PDF breaks formatting (for example CDSL CAS):**
Install `qpdf` once (`winget install --id QPDF.QPDF -e`), then unlock locally without re-rendering the PDF:
```powershell
$pw = Read-Host "PDF password" -AsSecureString
$plainPw = [System.Net.NetworkCredential]::new("", $pw).Password
& "C:\Program Files\qpdf\bin\qpdf.exe" --password="$plainPw" --decrypt "C:\path\to\locked.pdf" "C:\path\to\unlocked.pdf"
$plainPw = $null; $pw = $null
```
Upload `unlocked.pdf`, then delete **both** files with Shift+Delete.

**Excel (`.xlsx`), only if it has a password:** open it, then File → Info → Protect Workbook → Encrypt with Password. Clear the box, choose OK, and save as a new file. Upload it, then delete both files.

If Import says `password_protected`, the copy still has a password. Do step 2 again.

---

## 13. Making parser fixtures: PdfProbe and Scrubber

Parsers are tested against **scrubbed word-layout fixtures** that you make from your real statements (D-077). The agent never sees a real file.

Work in a scratch folder that is not synced to OneDrive, for example `C:\Scratch\tt`, and delete it afterwards.

### 13.1 PdfProbe (stage 2 spike, first)

Run PdfProbe on the **password-free copy** from §12.

```powershell
dotnet run --project tools/TrueTally.PdfProbe -- "C:\Scratch\tt\sbi.pdf"
```
- It never asks for a password.
- It prints only the shape: whether the file is encrypted and how (for example AES-256), whether PdfPig opened it, the page count, the number of words per page, the column x-positions it found, and the header words. It prints **no numbers or names from the rows**.
- Paste the output to the agent. It shows whether the browser-saved copy keeps a text layer with the bank's columns. That is an open check in `progress.md`.

### 13.2 Scrubber

Use the password-free copy from §12 as input.

```powershell
dotnet run --project tools/TrueTally.Scrubber -- "C:\Scratch\tt\sbi.pdf" --bank sbi `
  --out tests\TrueTally.Importers.Tests\Fixtures\sbi\sbi-01.words.json
```
What it does:
- keeps every word's position, page and font size;
- replaces names, VPAs, account and card digits, references and addresses with fake values of the same length and shape;
- shifts every amount by a random factor; it keeps 12-digit UPI refs pairable by mapping each to a consistent fake;
- recomputes the running balances so they still add up.

Review it yourself before committing:
```powershell
$f = "tests\TrueTally.Importers.Tests\Fixtures\sbi\sbi-01.words.json"
# Type your own identifiers at the prompt (name parts, account digits, phone, VPA handles), comma separated:
$terms = (Read-Host "Terms to look for") -split "," | ForEach-Object { $_.Trim() } | Where-Object { $_ }
$terms | ForEach-Object { if (Select-String -Path $f -SimpleMatch -Pattern $_ -Quiet) { "FOUND: $_" } }
```
- Nothing should print. If anything does, do not commit. Tell the agent which **kind** of field leaked (for example "the branch address line"), not the value.
- Also skim the file: names should look fake, and amounts should not be ones you recognise.

Then delete `C:\Scratch\tt`.

**Check:** `dotnet test tests/TrueTally.Importers.Tests` passes with the new fixture, after the agent writes or updates the parser.

---

## 14. When something breaks

1. Unlock the app → Health. Each red item states what is wrong and how to fix it.
2. If the agent needs to help: Health → **Download diagnostic bundle**. It contains only versions, error codes, counts and safe log lines, so you can paste it to the agent.
3. A rejected statement shows the failing check, the place (page, row) and the two values. Those values are for you, not the agent. Tell the agent the check name and the place only.
4. Service will not start:
   - Look in Event Viewer → Windows Logs → Application, source `TrueTally`.
   - Error 1069 means re-enter the password in `services.msc`.
5. Logs for the agent: do **not** copy files from `C:\TrueTally\data\logs`. Use the diagnostic bundle.

---

## 15. Disaster recovery

### Restore a backup (same machine, same account)
1. Stop the service (elevated): `Stop-Service TrueTally`.
2. Decrypt the chosen backup:
   ```powershell
   runas /user:truetally-svc /profile "C:\TrueTally\app\TrueTally.Api.exe --environment Production --task decrypt-backup --in C:\TrueTally\data\backups\truetally-<utc>.bak.enc --out C:\TrueTally\data\backups\restore.bak"
   ```
3. As `tt_admin`, restore over the live database:
   ```powershell
   sqlcmd -S .\TRUETALLY -U tt_admin -Q "RESTORE DATABASE TrueTally FROM DISK='C:\TrueTally\data\backups\restore.bak' WITH REPLACE, CHECKSUM"
   ```
4. Delete `restore.bak`, then start the service.

### New machine or reinstalled Windows
The repository on GitHub contains all code, schema migrations, scripts, and design docs — **never** passwords, keys, or backups.

**What you bring from your password manager & backup storage (owner responsibility, D-035):**
- **Password manager:** `TrueTally recovery passphrase` (mandatory for decrypting backups on a new machine), plus your unlock passphrase, `truetally-svc` password, and `tt_admin` SQL login password (or pick fresh ones for the new machine; note that `truetally-svc`'s old Windows password does **not** recover old DPAPI keys).
- **Backup files (from `D:\TrueTally-backup\` or your external drive):** `recovery-key.json` and the newest `truetally-*.bak.enc`.

**Steps on the new machine:**
1. Clone the repository and do sections 2 to 7 again (new `truetally-svc`, SQL Server Express `TRUETALLY`, LocalDB, folders/ACLs, deploy, migrations, `--task set-passphrase`). Note: starting the service creates a fresh empty `C:\TrueTally\data\keys\data.key`; step 3 replaces it with the recovered backup key.
2. Copy the newest `truetally-*.bak.enc` and `recovery-key.json` to `C:\TrueTally\data\` (elevated) and grant `truetally-svc` read access if needed.
3. Re-wrap the original data key under the new account's DPAPI:
   ```powershell
   runas /user:truetally-svc /profile "C:\TrueTally\app\TrueTally.Api.exe --environment Production --task recover --recovery-key C:\TrueTally\data\recovery-key.json"
   ```
   It asks for your **TrueTally recovery passphrase**.
4. Restore the database as in the previous procedure, from step 1 (`Stop-Service TrueTally` → `--task decrypt-backup` → `RESTORE DATABASE TrueTally ...` → delete `restore.bak` → `Start-Service TrueTally`).
5. Recreate `D:\TrueTally-backup` (or configure your new secondary mirror path in Settings) and verify Health is green.

**Check:** do this procedure once, as a drill, on a spare Windows user or a VM before the checkpoint starts. Record the date in `progress.md`.