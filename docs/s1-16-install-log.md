# S1-16 First Install Log (2026-12-08)

Record of the manual setup steps performed on `ABEER-PC` (`Windows 10 Home Single Language`, Build `26300`, Device Encryption on) during `S1-16` ([runbooks.md](runbooks.md) §1–§7 + §10 first-install path), in the exact order executed.

- All secrets/passphrases are masked as `<###-<input_name>-###>`.
- Personal Microsoft account email from one `sqlcmd` error is masked as `<###-microsoft-account-email-###>`.
- **Deferred for later:** `runbooks.md` §8 (recovery key & external backup drive) and §11 (`restore-test.ps1`), to be completed before importing real data / `S1-19`.

---

## 1. Create the `truetally-svc` service account (`runbooks.md` §2)

**Elevated PowerShell:**

```powershell
$pw = Read-Host -AsSecureString "Password for truetally-svc (generate it in your password manager, 32+ chars)"
# Input: <###-truetally-svc-password-###>

New-LocalUser -Name "truetally-svc" -Password $pw -PasswordNeverExpires -UserMayNotChangePassword `
  -Description "TrueTally service account"

$k = "HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Winlogon\SpecialAccounts\UserList"
New-Item -Path $k -Force | Out-Null
New-ItemProperty -Path $k -Name "truetally-svc" -Value 0 -PropertyType DWord -Force | Out-Null
```

**Normal PowerShell** (initialized DPAPI user profile using `<###-truetally-svc-password-###>`):

```powershell
runas /user:truetally-svc "cmd /c echo profile created"
```

**Check (Normal PowerShell):**

```text
PS C:\Users\abeer> Get-LocalUser truetally-svc

Name          Enabled Description
----          ------- -----------
truetally-svc True    TrueTally service account


PS C:\Users\abeer> Test-Path C:\Users\truetally-svc
True
```

---

## 2. Install & configure SQL Server 2025 Express (`runbooks.md` §3)

### 2.1 Installer options
1. Ran SQL Server 2025 Express installer (`17.0.1000.9`), selected **Custom**, media download target `C:\SQL2025`.
2. In **SQL Server 2025 Setup**:
   - **Azure Extension for SQL Server:** unchecked.
   - **Feature Selection:** kept **Database Engine Services** only (unchecked `SQL Server Replication`, `AI Services and Language Extensions`, `Full-Text and Semantic Extractions for Search`; **LocalDB** under Shared Features was already checked).
   - **Instance Configuration:** Named instance / Instance ID set to `TRUETALLY`.
   - **Server Configuration:** kept `NT Service\MSSQL$TRUETALLY` (`Automatic`), `SQL Server Browser` (`Disabled`), and left Volume Maintenance Tasks unchecked.
   - **Database Engine Configuration:** selected **Mixed Mode**, entered `<###-sa-password-###>`, kept `ABEER-PC\abeer` in SQL Server administrators.

### 2.2 Create `tt_admin`, `TrueTally`, and `truetally-svc` permissions (SSMS)
Connected in SSMS to `ABEER-PC\TRUETALLY` using Windows Authentication (`ABEER-PC\abeer`) and ran:

```sql
CREATE LOGIN tt_admin WITH PASSWORD = '<###-tt_admin-password-###>', CHECK_POLICY = ON;
ALTER SERVER ROLE sysadmin ADD MEMBER tt_admin;

CREATE LOGIN [ABEER-PC\truetally-svc] FROM WINDOWS;

CREATE DATABASE TrueTally;
GO
USE TrueTally;
CREATE USER [ABEER-PC\truetally-svc] FROM LOGIN [ABEER-PC\truetally-svc];
ALTER ROLE db_datareader ADD MEMBER [ABEER-PC\truetally-svc];
ALTER ROLE db_datawriter ADD MEMBER [ABEER-PC\truetally-svc];
GRANT EXECUTE TO [ABEER-PC\truetally-svc];
GO
USE TrueTally;
ALTER ROLE db_backupoperator ADD MEMBER [ABEER-PC\truetally-svc];
GO
USE master;
ALTER SERVER ROLE dbcreator ADD MEMBER [ABEER-PC\truetally-svc];
```

### 2.3 Remove Windows admin login & disable `sa` (SSMS as `tt_admin`)
Reconnected in SSMS as `tt_admin` (`<###-tt_admin-password-###>`).

1. First `DROP LOGIN` attempt while old SSMS connection/tab was still open:
```text
Msg 15434, Level 16, State 1, Line 1
Could not drop login 'ABEER-PC\abeer' as the user is currently logged in.

Completion time: 2026-12-08T02:27:06.5673903+05:30
```

2. Closed the `ABEER-PC\abeer` connection/tab and re-ran; hit database-ownership error:
```text
Msg 15174, Level 16, State 1, Line 1
Login 'ABEER-PC\abeer' owns one or more database(s). Change the owner of the database(s) before dropping the login.
```

3. Transferred ownership of `TrueTally` to `tt_admin` and dropped/disabled logins:
```sql
ALTER AUTHORIZATION ON DATABASE::TrueTally TO tt_admin;
DROP LOGIN [ABEER-PC\abeer];
ALTER LOGIN sa DISABLE;
```

### 2.4 Verify `-E` fails and `tt_admin` works (Normal PowerShell)
1. First check showed Windows auth (`-E`) still connected:
```text
PS C:\Users\abeer> sqlcmd -S .\TRUETALLY -E -Q "SELECT 1"

-----------
          1

(1 rows affected)
PS C:\Users\abeer> sqlcmd -S .\TRUETALLY -U tt_admin -Q "SELECT 1"
Password: <###-tt_admin-password-###>

-----------
          1

(1 rows affected)
```

2. Checked which principal `-E` used:
```text
PS C:\Users\abeer> sqlcmd -S .\TRUETALLY -E -Q "SELECT SUSER_SNAME(), IS_SRVROLEMEMBER('sysadmin')"

-------------------------------------------------------------------------------------------------------------------------------- -----------
Abeer-PC\abeer                                                                                                                             0

(1 rows affected)
```
In SSMS (`SELECT name, type_desc, is_disabled FROM sys.server_principals WHERE type IN ('U', 'G');`):
```text
NT SERVICE\SQLWriter	WINDOWS_LOGIN	0
NT SERVICE\Winmgmt	WINDOWS_LOGIN	0
NT Service\MSSQL$TRUETALLY	WINDOWS_LOGIN	0
BUILTIN\Users	WINDOWS_GROUP	0
NT AUTHORITY\SYSTEM	WINDOWS_LOGIN	0
NT SERVICE\SQLTELEMETRY$TRUETALLY	WINDOWS_LOGIN	0
ABEER-PC\truetally-svc	WINDOWS_LOGIN	0
```

3. Dropped `BUILTIN\Users` in SSMS (as `tt_admin`):
```sql
DROP LOGIN [BUILTIN\Users];
```

4. Re-ran check in Normal PowerShell:
```text
PS C:\Users\abeer> sqlcmd -S .\TRUETALLY -E -Q "SELECT 1"
Sqlcmd: Error: Microsoft ODBC Driver 17 for SQL Server : Login failed for user 'MicrosoftAccount\<###-microsoft-account-email-###>'..
PS C:\Users\abeer> sqlcmd -S .\TRUETALLY -U tt_admin -Q "SELECT 1"
Password: <###-tt_admin-password-###>

-----------
          1

(1 rows affected)
```

---

## 3. LocalDB & SQL version check (`runbooks.md` §4 & §1)

**Normal PowerShell:**

```text
PS C:\Users\abeer> sqllocaldb versions
Microsoft SQL Server 2019 (15.0.4382.1)
Microsoft SQL Server 2025 (17.0.4025.3)
PS C:\Users\abeer> sqllocaldb create MSSQLLocalDB -s
LocalDB instance "MSSQLLocalDB" created with version 17.0.4025.3.
LocalDB instance "MSSQLLocalDB" started.
PS C:\Users\abeer> sqllocaldb start MSSQLLocalDB
LocalDB instance "MSSQLLocalDB" started.
PS C:\Users\abeer> sqllocaldb info MSSQLLocalDB
Name:               MSSQLLocalDB
Version:            17.0.4025.3
Shared name:
Owner:              ABEER-PC\abeer
Auto-create:        Yes
State:              Running
Last start time:    08-12-2026 02:33:38
Instance pipe name: np:\\.\pipe\LOCALDB#221A012A\tsql\query
PS C:\Users\abeer> sqlcmd -S .\TRUETALLY -U tt_admin -Q "SELECT @@VERSION"
Password: <###-tt_admin-password-###>

------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------
Microsoft SQL Server 2025 (RTM) - 17.0.1000.7 (X64)
        Oct 21 2025 12:05:57
        Copyright (C) 2025 Microsoft Corporation
        Express Edition (64-bit) on Windows 10 Home Single Language 10.0 <X64> (Build 26300: ) (Hypervisor)


(1 rows affected)
```

---

## 4. Folders and permissions (`runbooks.md` §5)

**Elevated PowerShell:**

```text
PS C:\WINDOWS\system32> $svc = "$env:COMPUTERNAME\truetally-svc"
>> $sql = "NT SERVICE\MSSQL`$TRUETALLY"
>> $root = "C:\TrueTally"
>>
>> "app","data\keys","data\logs","data\backups" | ForEach-Object {
>>   New-Item -ItemType Directory -Force -Path (Join-Path $root $_) | Out-Null
>> }
>>
>> icacls $root /inheritance:r /grant:r "SYSTEM:(OI)(CI)F" "Administrators:(OI)(CI)F" "${svc}:(OI)(CI)RX"
>> icacls "$root\data" /grant "${svc}:(OI)(CI)M"
>> icacls "$root\data\backups" /grant "${sql}:(OI)(CI)M"
processed file: C:\TrueTally
Successfully processed 1 files; Failed processing 0 files
processed file: C:\TrueTally\data
Successfully processed 1 files; Failed processing 0 files
processed file: C:\TrueTally\data\backups
Successfully processed 1 files; Failed processing 0 files
```

**Check (Normal PowerShell):**

```text
PS C:\Users\abeer> Get-ChildItem C:\TrueTally\data
Get-ChildItem : Access is denied
At line:1 char:1
+ Get-ChildItem C:\TrueTally\data
+ ~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~
    + CategoryInfo          : PermissionDenied: (C:\TrueTally\data:String) [Get-ChildItem], UnauthorizedAccessException
    + FullyQualifiedErrorId : ItemExistsUnauthorizedAccessError,Microsoft.PowerShell.Commands.GetChildItemCommand

Get-ChildItem : Cannot find path 'C:\TrueTally\data' because it does not exist.
At line:1 char:1
+ Get-ChildItem C:\TrueTally\data
+ ~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~
    + CategoryInfo          : ObjectNotFound: (C:\TrueTally\data:String) [Get-ChildItem], ItemNotFoundException
    + FullyQualifiedErrorId : PathNotFound,Microsoft.PowerShell.Commands.GetChildItemCommand
```

---

## 5. Deploy binaries, register service, apply migrations & add firewall rule (`runbooks.md` §6 & §10)

### 5.1 Deploy & register service (Elevated PowerShell)

```text
PS C:\WINDOWS\system32> Set-Location f:\truetally
>> .\scripts\deploy.ps1 -FirstInstall
Preparing deploy for commit 538936c
...
Build succeeded in 17.8s
...
✓ built in 348ms
First install: apply initial migration (20261207161952_SimplifyDocumentStorage) per runbooks section 10 before starting TrueTally.
...
               Total    Copied   Skipped  Mismatch    FAILED    Extras
    Dirs :        16        15         1         0         0         0
   Files :       112       112         0         0         0         0
   Bytes :   36.59 m   36.59 m         0         0         0         0
   Times :   0:00:00   0:00:00                       0:00:00   0:00:00

Deployed 538936c
```

```text
PS F:\truetally> $cred = Get-Credential "$env:COMPUTERNAME\truetally-svc"
# Password entered in dialog: <###-truetally-svc-password-###>
>> New-Service -Name "TrueTally" -DisplayName "TrueTally" `
>>   -BinaryPathName '"C:\TrueTally\app\TrueTally.Api.exe" --environment Production' `
>>   -Credential $cred -StartupType Automatic
>> sc.exe config TrueTally start= delayed-auto
>> sc.exe failure TrueTally reset= 86400 actions= restart/60000/restart/60000//

Status   Name               DisplayName
------   ----               -----------
Stopped  TrueTally          TrueTally
[SC] ChangeServiceConfig SUCCESS
[SC] ChangeServiceConfig2 SUCCESS
```

### 5.2 Generate migration script (run in Elevated PowerShell)

```text
PS F:\truetally> Set-Location f:\truetally
>> .\scripts\migrate.ps1
Build started...
Build succeeded.
Migrations in build:
  - 20261207093331_InitialEmpty
  - 20261207104529_Stage1Schema
  - 20261207105046_LedgerTriggers
  - 20261207161952_SimplifyDocumentStorage
Newest migration: 20261207161952_SimplifyDocumentStorage
Generated script: F:\truetally\artifacts\migrate-20261207-211016Z.sql
```

### 5.3 Apply migrations, firewall rule & verify
1. Initial `sqlcmd` attempts (first from `C:\`, then from `f:\truetally`, without `-I` flag):
```text
PS C:\> sqlcmd -S .\TRUETALLY -U tt_admin -d TrueTally -b -i artifacts\migrate-<timestamp>.sql
Sqlcmd: Error: Error occurred while opening or operating on file artifacts\migrate-<timestamp>.sql (Reason: The system cannot find the path specified).
PS C:\> sqlcmd -S .\TRUETALLY -U tt_admin -d TrueTally -b -i artifacts\migrate-20261207-211016Z.sql
Sqlcmd: Error: Error occurred while opening or operating on file artifacts\migrate-20261207-211016Z.sql (Reason: The system cannot find the path specified).
PS C:\> Set-Location f:\truetally
PS F:\truetally> sqlcmd -S .\TRUETALLY -U tt_admin -d TrueTally -b -i artifacts\migrate-20261207-211016Z.sql
Password: <###-tt_admin-password-###>

(1 rows affected)
(3 rows affected)
(30 rows affected)
(1 rows affected)
(5 rows affected)
(1 rows affected)
(3 rows affected)
Msg 1934, Level 16, State 1, Server Abeer-PC\TRUETALLY, Line 1
CREATE INDEX failed because the following SET options have incorrect settings: 'QUOTED_IDENTIFIER'. Verify that SET options are correct for use with indexed views and/or indexes on computed columns and/or filtered indexes and/or query notifications and/or XML data type methods and/or spatial index operations.
PS F:\truetally> Set-Content artifacts\last-applied-migration.txt "20261207161952_SimplifyDocumentStorage"

PS F:\truetally> New-NetFirewallRule -DisplayName "TrueTally service: block outbound" -Direction Outbound -Program "C:\TrueTally\app\TrueTally.Api.exe" -Action Block

Name                          : {f532f392-956c-41ad-9923-2be7f44aae12}
DisplayName                   : TrueTally service: block outbound
Enabled                       : True
Direction                     : Outbound
Action                        : Block
PrimaryStatus                 : OK
Status                        : The rule was parsed successfully from the store. (65536)

PS F:\truetally> Get-Service TrueTally

Status   Name               DisplayName
------   ----               -----------
Stopped  TrueTally          TrueTally

PS F:\truetally> sqlcmd -S .\TRUETALLY -U tt_admin -d TrueTally -Q "SELECT MAX(MigrationId) FROM __EFMigrationsHistory"
Password: <###-tt_admin-password-###>

------------------------------------------------------------------------------------------------------------------------------------------------------
20261207093331_InitialEmpty

(1 rows affected)
```

2. Re-ran with `-I` (`QUOTED_IDENTIFIER ON`), which applied `Stage1Schema` and hit T-SQL batch error in `LedgerTriggers` (`CREATE OR ALTER TRIGGER` wrapped inside `IF NOT EXISTS (...) BEGIN ... END`):
```text
PS F:\truetally> sqlcmd -S .\TRUETALLY -U tt_admin -d TrueTally -I -b -i artifacts\migrate-20261207-211016Z.sql
Password: <###-tt_admin-password-###>

(3 rows affected)
(30 rows affected)
(1 rows affected)
(5 rows affected)
(1 rows affected)
(3 rows affected)
(1 rows affected)
Msg 156, Level 15, State 1, Server Abeer-PC\TRUETALLY, Line 8
Incorrect syntax near the keyword 'OR'.
Msg 156, Level 15, State 1, Server Abeer-PC\TRUETALLY, Line 23
Incorrect syntax near the keyword 'OR'.
Msg 156, Level 15, State 1, Server Abeer-PC\TRUETALLY, Line 75
Incorrect syntax near the keyword 'OR'.
Msg 156, Level 15, State 1, Server Abeer-PC\TRUETALLY, Line 126
Incorrect syntax near the keyword 'OR'.
Msg 134, Level 15, State 1, Server Abeer-PC\TRUETALLY, Line 135
The variable name '@replaceId' has already been declared. Variable names must be unique within a query batch or stored procedure.
PS F:\truetally> sqlcmd -S .\TRUETALLY -U tt_admin -d TrueTally -Q "SELECT MAX(MigrationId) FROM __EFMigrationsHistory"
Password: <###-tt_admin-password-###>

------------------------------------------------------------------------------------------------------------------------------------------------------
20261207104529_Stage1Schema

(1 rows affected)
```

3. Wrote `artifacts\finish-first-install.sql` (separating each `CREATE OR ALTER TRIGGER` from `LedgerTriggers` into its own `GO` batch, inserting `20261207105046_LedgerTriggers` into `__EFMigrationsHistory`, and running the `20261207161952_SimplifyDocumentStorage` transaction) and executed it:
```powershell
sqlcmd -S .\TRUETALLY -U tt_admin -d TrueTally -I -b -i artifacts\finish-first-install.sql
# Password: <###-tt_admin-password-###>
```
```text
PS F:\truetally> sqlcmd -S .\TRUETALLY -U tt_admin -d TrueTally -Q "SELECT MAX(MigrationId) FROM __EFMigrationsHistory"
Password: <###-tt_admin-password-###>

------------------------------------------------------------------------------------------------------------------------------------------------------
20261207161952_SimplifyDocumentStorage
```

---

## 6. Unlock passphrase, Log On As A Service, start service & health check (`runbooks.md` §7)

### 6.1 Set unlock passphrase (Normal PowerShell)
```powershell
runas /user:truetally-svc /profile "C:\TrueTally\app\TrueTally.Api.exe --environment Production --task set-passphrase"
# runas password: <###-truetally-svc-password-###>
# Console prompt (twice): <###-unlock-passphrase-###>
```

### 6.2 Service start error 1069 & fix via `secedit` (Elevated PowerShell)
1. Initial start failed with Error 1069:
```text
PS F:\truetally> Start-Service TrueTally
Start-Service : Service 'TrueTally (TrueTally)' cannot be started due to the following error: Cannot start service TrueTally on computer '.'.
...
PS F:\truetally> sc.exe start TrueTally
[SC] StartService FAILED 1069:

The service did not start due to a logon failure.
```
2. Opening `services.msc` failed with:
   `Restrictions: This operation has been cancelled due to restrictions in effect on this computer. Please contact your system administrator.`
3. Inspected `SeServiceLogonRight` and `truetally-svc`'s SID:
```text
PS F:\truetally> secedit /export /cfg "$env:TEMP\secpol.cfg" /areas USER_RIGHTS
>> Select-String -Path "$env:TEMP\secpol.cfg" -Pattern "SeServiceLogonRight"
>> (Get-LocalUser truetally-svc).SID.Value

The task has completed successfully.
See log %windir%\security\logs\scesrv.log for detail info.

C:\Users\abeer\AppData\Local\Temp\secpol.cfg:16:SeServiceLogonRight = *S-1-5-20,SQLServer2005SQLBrowserUser$ABEER-PC,*S-1-5-80-0,*S-1-5-80-108186975-1105239210-2421557515-2757186805-3210933783,*S-1-5-80-1139627190-3061123085-2955417947-3939819098-3708807329,*S-1-5-80-2652535364-2169709536-2857650723-2622804123-1107741775,*S-1-5-80-3154719189-4196805256-3145252923-591450065-2521494296,*S-1-5-80-344959196-2060754871-2302487193-2804545603-1466107430,*S-1-5-80-3880718306-3832830129-1677859214-2598158968-1052248003,*S-1-5-99-0
S-1-5-21-1096364987-1579227792-2173163679-1011
```
4. Added `*$sid` to `SeServiceLogonRight`, applied with `secedit /configure`, removed temp files, and started the service:
```powershell
$sid = (Get-LocalUser truetally-svc).SID.Value
$cfg = "$env:TEMP\secpol.cfg"
(Get-Content $cfg) | ForEach-Object {
  if ($_ -match '^SeServiceLogonRight\s*=' -and $_ -notmatch [regex]::Escape($sid)) { "$_,*$sid" } else { $_ }
} | Set-Content $cfg -Encoding Unicode

secedit /configure /db "$env:TEMP\secedit.sdb" /cfg $cfg /areas USER_RIGHTS
Remove-Item "$env:TEMP\secpol.cfg", "$env:TEMP\secedit.sdb", "$env:TEMP\secedit.jfm" -ErrorAction SilentlyContinue

Start-Service TrueTally
Get-Service TrueTally
```

### 6.3 API & Health verification (Normal PowerShell)

```text
PS F:\truetally> curl.exe -s http://127.0.0.1:7410/api/health/live
{"status":"ok"}
PS F:\truetally> curl.exe -s -i http://127.0.0.1:7410/api/accounts
HTTP/1.1 401 Unauthorized
Content-Type: application/problem+json
Date: Mon, 07 Dec 2026 21:31:52 GMT
Cache-Control: no-store
Transfer-Encoding: chunked

{"type":"https://tools.ietf.org/html/rfc9110#section-15.5.2","title":"Locked","status":401,"detail":"Unlock TrueTally with your passphrase.","code":"locked"}
```

```text
PS F:\truetally> $base = 'http://127.0.0.1:7410'
PS F:\truetally> try { Invoke-RestMethod -Method Post "$base/api/session/unlock" -ContentType 'application/json' -Body '{"passphrase":"wrong"}' } catch { $_.Exception.Response.StatusCode.value__ }
401

PS F:\truetally> $pw = Read-Host -AsSecureString "Unlock passphrase"
Unlock passphrase: <###-unlock-passphrase-###>
PS F:\truetally> $plain = [Runtime.InteropServices.Marshal]::PtrToStringAuto([Runtime.InteropServices.Marshal]::SecureStringToBSTR($pw))
PS F:\truetally> $body = @{ passphrase = $plain } | ConvertTo-Json
PS F:\truetally> $null = Invoke-WebRequest -Method Post "$base/api/session/unlock" -ContentType 'application/json' -Body $body -SessionVariable ttSession
# Confirmed [Y] Yes at Invoke-WebRequest Script Execution Risk prompt

PS F:\truetally> Invoke-RestMethod "$base/api/health" -WebSession $ttSession | ConvertTo-Json -Depth 4
{
    "components":  [
                       {
                           "name":  "database",
                           "status":  "ok",
                           "message":  "Database connected and schema up to date.",
                           "fix":  null
                       },
                       {
                           "name":  "jobs",
                           "status":  "ok",
                           "message":  "No failed jobs.",
                           "fix":  null
                       },
                       {
                           "name":  "backups",
                           "status":  "warn",
                           "message":  "No completed backup yet.",
                           "fix":  "Click Back up now."
                       },
                       {
                           "name":  "external_drive",
                           "status":  "warn",
                           "message":  "No backup has been copied to an external drive yet.",
                           "fix":  "Set External backup path in Settings, add truetally-backup.marker, and click Back up now."
                       },
                       {
                           "name":  "data_key",
                           "status":  "ok",
                           "message":  "Backup encryption key is readable.",
                           "fix":  null
                       },
                       {
                           "name":  "disk_space",
                           "status":  "ok",
                           "message":  "Sufficient free disk space.",
                           "fix":  null
                       },
                       {
                           "name":  "restore_test",
                           "status":  "warn",
                           "message":  "Monthly restore test has not been verified yet.",
                           "fix":  "Run scripts/restore-test.ps1."
                       }
                   ],
    "lastImportAt":  null,
    "lastBackupAt":  null,
    "lastExternalCopyAt":  null,
    "lastRestoreVerifiedAt":  null,
    "failedJobs":  0,
    "appVersion":  "1.0.0.0"
}
```
