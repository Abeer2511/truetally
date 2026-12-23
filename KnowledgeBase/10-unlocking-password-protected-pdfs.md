# How do I unlock a password-protected PDF or Excel file before uploading?

Category: Getting Started & Imports
Tags: unlock, password, pdf, qpdf, chrome, edge, save as pdf, cdsl cas, cas, excel, xlsx, password_protected

TrueTally **never** asks for, stores, or logs document passwords. Always unlock a copy on your computer first, upload the unlocked copy on **Everyday -> Import** (`/import`), and then delete both copies with **Shift+Delete**.

---

### Method 1: Browser Print -> Save as PDF (bank & credit card statements)
Use this for SBI, Axis, and credit card PDFs where the layout stays clean:

1. Open the downloaded PDF in **Edge** or **Chrome** and type its password.
2. Press **Ctrl+P**.
3. Under **Destination** (Edge: **Printer**), choose **Save as PDF** *(do **not** choose "Microsoft Print to PDF")*.
4. Save the unlocked copy (for example with `-open` at the end of the name).
5. Open **Everyday -> Import** (`/import`), select the account, and upload the `-open` file.
6. Delete **both** files with **Shift+Delete**.

---

### Method 2: `qpdf --decrypt` (best for CDSL CAS or when Chrome breaks formatting)
Chrome's Print -> Save as PDF re-renders the PDF from scratch, which can break columns on files like a **CDSL CAS**. `qpdf` removes **only** the password wrapper and keeps the original layout and text layer untouched.

*(Tip: When viewing this guide inside **System -> Knowledge base** `/kb`, use the built-in **Interactive unlock command builder** panel right at the top of this article—pick your folder and PDF, then click **Copy qpdf install** or **Copy command for PowerShell**.)*

#### One-time install (PowerShell)
```powershell
winget install --id QPDF.QPDF -e
```
*(By default this installs to `C:\Program Files\qpdf\bin\qpdf.exe`.)*

#### Unlock a PDF (PowerShell — hides your password)
Replace the two file paths with your actual files:

```powershell
$pw = Read-Host "PDF password" -AsSecureString
$plainPw = [System.Net.NetworkCredential]::new("", $pw).Password
& "C:\Program Files\qpdf\bin\qpdf.exe" --password="$plainPw" --decrypt "C:\path\to\locked.pdf" "C:\path\to\unlocked.pdf"
$plainPw = $null
$pw = $null
```

Check that `unlocked.pdf` opens without asking for a password, upload it on **Everyday -> Import**, and then delete **both** files with **Shift+Delete**.

*(If you opened a **new** PowerShell window after installing `qpdf`, you can also shorten the command to `qpdf` instead of the full path.)*

---

### Excel (`.xlsx`) files
Only needed if the workbook asks for a password when opening:

1. Open the `.xlsx` file in Excel and type the password.
2. Go to **File -> Info -> Protect Workbook -> Encrypt with Password**.
3. Clear the password box completely and click **OK**.
4. Save as a new `.xlsx` file, upload it on **Everyday -> Import**, and delete both files with **Shift+Delete**.

---

### Troubleshooting
- If **Import** rejects the file with **`password_protected`**, the copy you uploaded still has a user password. Repeat Method 1 or Method 2 and make sure you upload the newly created unlocked file.
- If **PowerShell says `qpdf` is not recognized**, either open a new PowerShell window or call it directly using `& "C:\Program Files\qpdf\bin\qpdf.exe"`.
