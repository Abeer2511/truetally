# Antigravity instructions: simplify document security

Two turns. Paste **Turn 1**, review the diff, and commit. Then paste **Turn 2**, review, and commit.
Paste the owner approval block at the top of both turns.

---

## Owner approval (paste at the top of both turns)

> Owner decision, 2026-12-07. This is my explicit approval. It overrides the current text of the files named below.
>
> 1. **Keep as they are:** the service-account wall (D-030), the unlock passphrase (D-031), the Host filter and no-store (D-032), DPAPI under the service account (D-034), the encrypted backups and the recovery key (D-035), the logging rules (D-063), and the LocalDB guard.
> 2. **Remove the encrypted document store.** Original files are stored as bytes in the database.
> 3. **Remove stored PDF passwords.** I remove the password before I upload. The app refuses a password-protected file with the code `password_protected` and stores nothing.
> 4. **Remove the write-only inbox:** S3-11, S3-12 and runbooks §12.
> 5. **Add an egress guard.** No network or LLM types are allowed outside `TrueTally.Llm`. Also add a Content-Security-Policy on the SPA and a firewall step to the runbooks.
> 6. **D-061 approval:** the new migration may `DROP TABLE tt.document_passwords` and drop the column `tt.source_documents.stored_path`. No real database exists yet, because S1-16 is not done.
> 7. My machine runs Windows **Home**, and Device Encryption is on.

---

## Turn 1: re-plan the docs (no code)

> Read AGENTS.md. This is an owner instruction, not a plan task. Apply the approval above to the docs listed below **exactly as written**. Change no code, no `openapi.yaml` and no `schema.md` yet; S1-20 does those. When you finish, stop and show me the diff.

### 1. `docs/decisions.md`

Replace these rows. Keep each row's ID and section, and keep the table format.

| ID | New Decision text | Status | Source |
|---|---|---|---|
| D-030 | Same text, but remove the words "the document store," from the list of things only the service account can reach. | Decided | RFC B3 |
| D-034 | Secrets (the backup data key, the OpenAI key, the identity list) are protected with DPAPI under the service account. Nothing secret is in `appsettings*.json`, user-secrets or environment variables. No document password is ever stored (D-042). *Changed 2026-12-07: PDF passwords and the document-store key removed. Follow: architecture §6, schema.md.* | Decided | RFC B3, B6; owner 2026-12-07 |
| D-035 | A **recovery key** is created once at setup: the backup data key, wrapped with a recovery passphrase he keeps in his password manager, written to the backup drive. Without it, a Windows reinstall would make every backup unreadable, because DPAPI keys die with the account. *Changed 2026-12-07: the key now protects backups only; documents live in the database (D-053).* | Decided | owner 2026-12-07 |
| D-037 | Statement files leave Downloads straight away. He removes the password (D-042), uploads the unlocked copy through the drop zone, then deletes both files from Downloads. The service stores the original bytes in the database (D-053). There is no inbox folder. *Changed 2026-12-07: the inbox was dropped as not worth its permission setup, and the encrypted file copy was replaced by database storage.* | Decided (2026-12-07) | RFC B3, B6; owner |
| D-041 | Full-disk encryption on the machine. The machine runs Windows Home and Device Encryption is on (checked 2026-12-07). Windows Home cannot turn on BitLocker To Go, so the backup drive is protected by the app's backup encryption only (D-035). | Decided (2026-12-07) | RFC Major H |
| D-053 | **Four layers** (RFC B2): (1) original documents, stored as bytes in the database (`source_document_contents`) and indexed by SHA-256, protected by the wall (D-030), disk encryption (D-041) and encrypted backups (D-035); (2) immutable statement lines with natural keys; (3) his labels, notes and links, attached to line keys; (4) derived data, rebuildable from 2 and 3. *Changed 2026-12-07: originals moved from the encrypted file store into the database, so that one backup holds everything.* | Decided | RFC B2; owner 2026-12-07 |

Add these two rows at the end of §3:

| ID | Decision | Status | Source |
|---|---|---|---|
| D-042 | **Passwords are removed before upload.** He opens the protected PDF in Edge or Chrome, types the password, and saves it through Print → **Save as PDF**. For an `.xlsx`: File → Info → Protect Workbook → Encrypt with Password, clear the box, and save as a new file. He uploads the unlocked copy. The app never asks for, stores or uses a document password. A PDF that PdfPig cannot open without a password, or an `.xlsx` that is an encrypted package, is refused at upload with `password_protected`, and nothing is stored. A PDF with only an owner password (print or copy restrictions) is accepted. If a browser-saved copy loses its text layer, S2-02 decides the fallback (for example `qpdf --decrypt`). | Decided (2026-12-07) | owner |
| D-043 | **No hidden network access.** Only `TrueTally.Llm` may reference network or LLM types. A test reads the metadata of every TrueTally assembly in `src/` and `tools/`. It fails if any other assembly references types in `System.Net.Http`, `System.Net.Sockets`, `System.Net.WebSockets`, `System.Net.Mail`, `System.Net.NetworkInformation` or `System.Net.Quic`, or the types `System.Net.WebClient`, `WebRequest`, `HttpWebRequest`, `FtpWebRequest`, `HttpListener` or `System.Diagnostics.Process`, or anything in `OpenAI` or `Microsoft.Extensions.AI`. The allowlist changes only when a task's text says so; in stage 4 the casparser runner will need `Process`. Non-API responses carry a Content-Security-Policy that allows only the app's own origin. Until the LLM gateway goes live, a Windows Firewall rule blocks all outbound traffic from the service executable (runbooks §6). | Decided (2026-12-07) | owner |

### 2. `docs/architecture.md`

| Line (approx.) | Change |
|---|---|
| 18 | `Store["C:\\TrueTally\\data\nlogs, keys, backups"]` |
| 63 | `TrueTally.Security/     DPAPI, data key, backup encryption, recovery key, unlock passphrase` |
| §3, after item 4 (~95) | Add item 5: "Responses outside `/api` (the SPA) carry `Content-Security-Policy: default-src 'self'; connect-src 'self'; img-src 'self' data:; font-src 'self'; style-src 'self' 'unsafe-inline'; frame-ancestors 'none'; base-uri 'none'; form-action 'self'` and `X-Content-Type-Options: nosniff` (D-043)." |
| 104–105 | `A["Drop zone upload\n(password already removed, D-042)"]` and `C["Store original bytes in DB\nsource_documents: received"]` |
| 124 | Replace it with: "`PdfWordReader` (in `Importers`) opens the PDF with PdfPig **without a password** and returns a `WordDocument`: pages, each with words (`text`, `x`, `y`, `width`, `height`, `font size`). A file that cannot be opened without a password gives `password_protected` (D-042). Upload refuses such files before storing anything. A page with no words gives `no_text_layer` (D-070)." |
| 190 | Replace it with: "`tools/casparser-bridge/parse_cas.py` reads `{ "path": ... }` as JSON on stdin, calls `casparser.read_cas_pdf` with an empty password (the CAS is password-free, D-042), and writes JSON to stdout. The service writes the bytes from `source_document_contents` to a temp file under `C:\TrueTally\data\tmp\` and deletes it afterwards. This runner is the only code allowed to start a process (D-043)." |
| 211 | Delete the `data\documents\` line. |
| 215 | Delete the `inbox\` line. |
| 217 | Replace it with: "**Original documents** are stored as bytes in `tt.source_document_contents` (D-053), so the database backup contains them. **Data key:** an AES-256-GCM key used for backups. It is DPAPI-protected under the service account and wrapped by the recovery key (D-035)." |
| 222 | "3. If the external drive is connected (configured path, checked for a marker file `truetally-backup.marker`), it copies the newest encrypted backup there." |
| §9 table, API row (~265) | Add "egress guard (D-043); CSP header" to the list of tests. |

### 3. `docs/implementation-plan.md`

**a. Insert this task right after S1-15**, so it is the next agent task:

```markdown
- [ ] **S1-20 Simplify document storage and add the egress guard.** Owner: agent. Depends: S1-12, S1-13, S1-14. Decisions: D-034, D-035, D-037, D-042, D-043, D-053 (changed 2026-12-07).
  - Contract first. In `openapi.yaml`:
    - remove `/api/document-passwords` (three operations);
    - add `password_protected` to `UploadResult.outcome`;
    - in the error-code list, replace `wrong_password` with `password_protected`;
    - rename health component `document_store` to `data_key`.
    Then regenerate the types and remove the three operations from `ContractPending.cs`.
  - New migration `SimplifyDocumentStorage`:
    - create `tt.source_document_contents`;
    - drop `tt.document_passwords`;
    - drop `tt.source_documents.stored_path`.
    **The owner approved this DROP TABLE and column removal on 2026-12-07; no real database exists.** `Down()` restores both. Update `docs/schema.md`.
  - Delete `EncryptedDocumentStore` and the documents folder path. Backups stop copying a documents folder. Health checks the data key instead of the document store, and the check is read-only: it never creates a key.
  - Egress guard test and CSP header (D-043).

  Done when:
  - the migration round-trips on LocalDB;
  - document bytes written to `source_document_contents` read back with a matching SHA-256;
  - the recovery test decrypts a file encrypted on "machine 1" after recovery on "machine 2";
  - Health reports `data_key` down when the key file is missing, and does not create a new one;
  - the egress guard passes on all TrueTally assemblies and detects `HttpClient` in the test assembly;
  - SPA responses carry the CSP header.
```

**b. Edit these tasks:**

| Task | Change |
|---|---|
| S1-12 | Leave it checked. Append to the title: "(document store removed by S1-20)". |
| S1-16 | Add `S1-20` to Depends. |
| S2-01 | Replace "Prompts for a password without echo." with "It never asks for a password." Replace "Prints the encryption type, whether PdfPig opened the file, …" with "Prints whether the file is still encrypted (and how), whether PdfPig opened it without a password, …". Keep the rest. |
| S2-02 | Replace it with: "Runbooks §12, then §13.1 on the **browser-saved** copy. Paste the output to the agent and record 'Browser-saved SBI PDF keeps a text layer with columns: yes/no' in `progress.md`. If **no**: stop. A decision is needed (for example `qpdf --decrypt` on his machine instead of the browser). The agent proposes options and he decides; the decision is recorded in decisions.md." |
| S2-03 | After "`PdfWordReader` (PdfPig → WordDocument)", add: "a file that needs a password gives `password_protected`". |
| S2-07 | Change the `uploadDocuments` bullet to: "hash the file, skip duplicates, refuse a password-protected PDF or `.xlsx` with outcome `password_protected` without storing it (D-042), store the original bytes in `source_document_contents` in the same transaction as the `source_documents` row, detect the doc type, and queue `parse_document`." Delete the bullet "Document password endpoints." In "Done when", replace "a wrong password" with "a password-protected PDF and `.xlsx` are refused and nothing is stored (build both inputs in code: a minimal PDF whose trailer has an `/Encrypt` dictionary that an empty password does not open, and bytes that start with the CFB signature `D0 CF 11 E0 A1 B1 1A E1`; never commit a real or browser-saved file)". Change Depends: replace `S1-12` with `S1-20`. |
| S3-11, S3-12 | Delete both tasks. |
| Stage 4 outline, item 4 | Replace it with: "**CDSL CAS** through the `casparser` bridge (architecture §4.7), from a password-free copy (D-042). First, he checks that casparser reads a browser-saved CAS. The casparser runner is the only class added to the egress-guard allowlist for `Process`, and the task text must say so (D-043)." |

### 4. `docs/runbooks.md`

| Section | Change |
|---|---|
| Contents | Rename the §12 entry to "Removing a document password". |
| §1, Home bullet (~42) | Replace "The documents and backups are still encrypted by the app." with "Backups are still encrypted by the app. This machine: Home, Device Encryption on (2026-12-07)." |
| §5 | In the folder list, remove `"data\documents"` and `"inbox"`. Delete the bullet "The inbox gets its permissions in section 12." |
| §6, at the end before **Check** | Add: "Block outbound traffic from the service until the LLM gateway goes live in stage 4 (D-043). Elevated window: `New-NetFirewallRule -DisplayName "TrueTally service: block outbound" -Direction Outbound -Program "C:\TrueTally\app\TrueTally.Api.exe" -Action Block`. Local SQL Server and loopback traffic are not affected. **Check:** Health still shows `database` ok. Stage 4 removes this rule." |
| §8, step 1 | Replace it with: "Plug in the backup drive. Windows Home cannot turn on BitLocker To Go; the backups are app-encrypted (D-035)." |
| §12 | Replace the whole section with the text below. |
| §13.1 | Run PdfProbe on the **password-free copy** from §12. Replace "It asks for the PDF password if one is needed; …" with "It never asks for a password." Replace the last bullet with: "Paste the output to the agent. It shows whether the browser-saved copy keeps a text layer with the bank's columns. That is an open check in `progress.md`." |
| §13.2 | Add one line: "Use the password-free copy from §12 as input." |
| §15, New machine | Step 2: copy only the newest `truetally-*.bak.enc` and `recovery-key.json` (remove the encrypted document store). Delete step 5 (re-enter the PDF passwords). |

New §12 text:

```markdown
## 12. Removing a document password

The app never stores or uses a document password (D-042). Remove the password before you upload.

**PDF (bank, card, CAS):**
1. Open the downloaded PDF in Edge or Chrome and type its password.
2. Press Ctrl+P. Under Destination (Edge: Printer), choose **Save as PDF**. Do not choose "Microsoft Print to PDF". Save to Downloads with `-open` at the end of the name.
3. Upload the `-open` file in Import.
4. Delete **both** files from Downloads with Shift+Delete, so they skip the Recycle Bin.

**Excel (`.xlsx`), only if it has a password:** open it, then File → Info → Protect Workbook → Encrypt with Password. Clear the box, choose OK, and save as a new file. Upload it, then delete both files.

If Import says `password_protected`, the copy still has a password. Do step 2 again.
```

### 5. `progress.md`

- Open checks table:
  - Windows edition row: Result → "Home; Device Encryption on (2026-12-07)".
  - Replace the row "PdfPig opens SBI's encrypted PDF (runbooks §13.1) | S2-02" with "Browser-saved SBI PDF keeps a text layer with columns (runbooks §12, §13.1) | S2-02 | —".
  - Delete the inbox row.
  - Add the row "casparser reads a browser-saved CDSL CAS | stage 4 | —".
- Log: add "2026-12-07: Owner simplified document security. Originals are stored in the database, no PDF password is stored, the inbox is removed, and an egress guard is added (D-030, D-034, D-035, D-037, D-041, D-042, D-043, D-053). Docs re-planned; S1-20 added; no code changed. Next for him: review and commit, then ask for S1-20."

### 6. `AGENTS.md`

Under "Code rules", add one bullet:
- "The egress guard test (D-043) must pass. Its allowlist changes only when the task text says so."

Do not change anything else in AGENTS.md. The data-wall rules stay, including Downloads and `*.pdf`.

---

## Turn 2: implement S1-20

> Read AGENTS.md. Do S1-20 from `docs/implementation-plan.md`. Use the notes below. If a step would need anything not written here or in the docs, stop and ask.

### A. Contract first

1. `docs/api/openapi.yaml`:
   - delete the `/api/document-passwords` and `/api/document-passwords/{institution}` paths (~lines 365–410);
   - `UploadResult.outcome` enum (~1274): `[queued, duplicate_file, unsupported, password_protected]`;
   - error-code list (~1106): `wrong_password` → `password_protected`;
   - `HealthComponent.name` enum (~1132): `document_store` → `data_key`;
   - `uploadDocuments` description (~263): add "A password-protected file is reported as password_protected and not stored (D-042)."
2. `npm --prefix web run gen:api`. Do not hand-edit `web/src/api/schema.d.ts`.
3. `tests/TrueTally.Api.Tests/Contract/ContractPending.cs`: remove `listDocumentPasswords`, `setDocumentPassword` and `deleteDocumentPassword` (lines 17–19).

### B. Database

| File | Change |
|---|---|
| `src/TrueTally.Data/Entities/ImportAndLedgerEntities.cs` | Remove `StoredPath` (line 10). Add `SourceDocumentContentEntity { int SourceDocumentId; byte[] Content; }`. |
| `src/TrueTally.Data/Entities/SystemEntities.cs` | Delete `DocumentPasswordEntity` (line 32). |
| `src/TrueTally.Data/TrueTallyDbContext.cs` | Remove the `DocumentPasswords` DbSet (line 24). Add `SourceDocumentContents`. |
| `src/TrueTally.Data/Configurations/Stage1ModelConfiguration.cs` | Remove the `ConfigureDocumentPasswords` call (line 26) and method (~578–590). Remove the `stored_path` mapping (line 118). Map `tt.source_document_contents`: PK `source_document_id`; FK to `source_documents(id)` with `DeleteBehavior.Restrict`; `content varbinary(max) not null`. |
| New migration | `dotnet ef migrations add SimplifyDocumentStorage --project src/TrueTally.Data --startup-project src/TrueTally.Api`. Check that `Up()` does exactly three things: create `source_document_contents`, drop `document_passwords`, and drop `stored_path`. In `Down()`, re-add `stored_path nvarchar(400) not null` with default `''`, recreate `document_passwords` with its check constraint, and drop the contents table. **Never edit** `20261207104529_Stage1Schema*` or `20261207105046_LedgerTriggers*`. |
| `docs/schema.md` | In `source_documents`: delete the `stored_path` row, change the `reject_code` example `wrong_password` to `password_protected`, and add the line "Bytes in `source_document_contents`." Add a `source_document_contents` table section (columns above; "Layer 1 bytes (D-053). Listing documents never loads this table."). Delete the `document_passwords` section. |

### C. Security and API code

| File | Change |
|---|---|
| `src/TrueTally.Security/EncryptedDocumentStore.cs` | Delete it. Keep `AesGcmFileCipher`, `DataKeyStore`, `KeyProtector`, `UnlockPassphraseStore` and `IConsolePrompt`. |
| `src/TrueTally.Security/DataKeyStore.cs` | Add a read-only check (for example `bool CanReadDataKey()`) that unprotects the existing key file and **never creates one**. |
| `src/TrueTally.Api/Hosting/TrueTallyApiHost.cs` | Remove `documentsDirectory` (line 149) and the `EncryptedDocumentStore` registration (lines 157–159). Keep line 94, which creates the data key at startup. In the SPA branch of `ConfigurePipeline` (~line 377), add the CSP and `X-Content-Type-Options: nosniff` headers from architecture §3 item 5. Leave `/api` responses as they are. |
| `src/TrueTally.Api/Hosting/TrueTallyPaths.cs` | Delete `ResolveDocumentsDirectory` (lines 24–25). |
| `src/TrueTally.Api/Backups/BackupService.cs` | Remove the `EncryptedDocumentStore` constructor parameter (line 24) and the block that copies documents to `<external>\documents` (~343–370). The external copy is the newest `.bak.enc` only. |
| `src/TrueTally.Api/Endpoints/HealthEndpoints.cs` | Replace `CheckDocumentStoreHealth` (~276–296) with `CheckDataKeyHealth(DataKeyStore)`. The component is `data_key`. When OK, the message is "Backup encryption key is readable." When the key is missing or unreadable, the status is `down`, the message is "Backup encryption key could not be read.", and the fix is "Recover the key with your recovery key file (runbooks §15)." Remove the `EncryptedDocumentStore` parameter (line 35) and its use (~247). |

### D. Tests

| File | Change |
|---|---|
| `tests/TrueTally.Api.Tests/Security/KeyAndDocumentStoreTests.cs` | Rename it to `KeyAndRecoveryTests.cs`. Keep the protector test. Replace the document-store test with an `AesGcmFileCipher` round trip (empty, small and over 64 KB) and a tamper test that throws `CryptographicException`. In the recovery test, encrypt the sample with `AesGcmFileCipher` using machine 1's data key into a temp file. After recovery, decrypt it with machine 2's key. Keep the wrong-passphrase case and the log scan. |
| `tests/TrueTally.Api.Tests/Backups/BackupAndRestoreTests.cs` | Remove the document-store use (line 51), the `documents` assertion (line 99) and the constructor argument (line 264). |
| `tests/TrueTally.Api.Tests/Health/HealthDiagnosticsAndSchemaGuardTests.cs` | Line 70: `document_store` → `data_key`. Add a case: delete the key file, then Health shows `data_key` down, and no key file is created. |
| `tests/TrueTally.Api.Tests/Hosting/ApiHostBasicsTests.cs` | Add: a non-API response carries the exact CSP value, and an `/api` response still carries `no-store`. |
| `tests/TrueTally.Data.Tests/Stage1SchemaTests.cs` | In the expected table list (line 32), replace `document_passwords` with `source_document_contents`. Remove the `DocumentPasswords` code (lines 174, 479–480, 621–623) and `StoredPath` (line 664). Add two cases: bytes written to `source_document_contents` read back with the same SHA-256, and content for a missing `source_document_id` fails on the FK. |
| `tests/TrueTally.Data.Tests/LedgerTriggerTests.cs` | Remove `StoredPath` (lines 329, 444). |
| `tests/TrueTally.Data.Tests/LocalDbMigrationRoundTripTests.cs` | Cover the new migration with synthetic data (D-061). Seed `source_documents` rows on the previous migration, migrate up, and check the row count is unchanged. Then migrate down and back up. |
| **New** `tests/TrueTally.Api.Tests/Security/EgressGuardTests.cs` | See section E. |

### E. Egress guard (D-043)

- In `tests/TrueTally.Api.Tests/TrueTally.Api.Tests.csproj`, add `ProjectReference`s to `tools/TrueTally.PdfProbe` and `tools/TrueTally.Scrubber`, and to any `src/` project that is not already referenced, so that every assembly lands in the test output folder. No new package: `System.Reflection.Metadata` is part of the BCL.
- Scan each `TrueTally.*.dll` in `AppContext.BaseDirectory`. Skip `*.Tests.dll` and the allowlist, which is `TrueTally.Llm` only. Use `PEReader` and `MetadataReader.TypeReferences`, and build the full type name from each reference's namespace and name.
- The test fails when a reference matches the D-043 list. The message names the assembly and the type.
- Assert that the scan found `TrueTally.Api`, `Core`, `Data`, `Importers`, `Jobs`, `Security`, `PdfProbe` and `Scrubber`, so an empty folder cannot pass.
- Negative case: scanning `TrueTally.Api.Tests.dll` itself must report `System.Net.Http.HttpClient`.
- If an existing assembly references a listed type, **stop and tell me the assembly and type**. Do not widen the list or the allowlist.

### F. Definition of done

- `dotnet build` (no warnings) and `dotnet test`.
- `npm --prefix web run gen:api`, `npm --prefix web run typecheck`, `npm --prefix web test` and `npm --prefix web run build`.
- The contract test, the log scan and the migration round-trip pass.
- Tick S1-20. Add a `progress.md` log entry that names the files changed and the tests added, plus: "Next for him: commit; when doing S1-16, skip `data\documents` and `inbox` (runbooks §5) and add the firewall rule (runbooks §6)."
- Do not commit.

---

## What you do yourself (not the agent)

1. **After Turn 1:** review and commit. **After Turn 2:** review, run `dotnet test`, and commit.
2. **For every statement:** follow runbooks §12. Unlock with the browser's Save as PDF, upload, then Shift+Delete both files.
3. **At S2-02:** run PdfProbe on a browser-saved SBI copy. If the columns survive, carry on. If not, the agent proposes a fallback (likely `qpdf --decrypt`).
4. **Fixtures:** make Scrubber fixtures from **browser-saved** copies, because that is what you will upload.
5. **At S1-16:** add the firewall rule (§6).
6. **Optional:** turn Wi-Fi off while you run PdfProbe or the Scrubber on real files.