import { useMemo, useRef, useState } from "react";
import { Check, Copy, FolderOpen, Terminal } from "lucide-react";
import { Button } from "@/ui/button";
import { ConfirmPulse, useConfirmPulse } from "@/ui/confirm-pulse";
import { IconCrossfade } from "@/ui/icon-crossfade";

const STORAGE_KEY = "tt.kb.unlockFolder";
const INSTALL_COMMAND = "winget install --id QPDF.QPDF -e";
const QPDF_EXE = "C:\\Program Files\\qpdf\\bin\\qpdf.exe";

function stripQuotes(value: string): string {
  const trimmed = value.trim();
  if (trimmed.length >= 2 && trimmed.startsWith('"') && trimmed.endsWith('"')) {
    return trimmed.slice(1, -1).trim();
  }
  return trimmed;
}

function escapePowerShellSingleQuoted(value: string): string {
  return `'${value.replace(/'/g, "''")}'`;
}

function joinFolderAndFile(folder: string, fileName: string): string {
  const cleanFolder = stripQuotes(folder).replace(/[\\/]+$/, "");
  const cleanFile = stripQuotes(fileName);
  if (!cleanFolder) {
    return cleanFile;
  }
  if (!cleanFile) {
    return cleanFolder;
  }
  const sep = cleanFolder.includes("/") && !cleanFolder.includes("\\") ? "/" : "\\";
  return `${cleanFolder}${sep}${cleanFile}`;
}

export function buildUnblockedPdfPath(inputPath: string): string {
  const clean = stripQuotes(inputPath);
  if (!clean) {
    return "";
  }

  const lastSep = Math.max(clean.lastIndexOf("\\"), clean.lastIndexOf("/"));
  const dir = lastSep >= 0 ? clean.slice(0, lastSep + 1) : "";
  const file = lastSep >= 0 ? clean.slice(lastSep + 1) : clean;
  if (!file) {
    return "";
  }

  const dotIdx = file.lastIndexOf(".");
  if (dotIdx > 0) {
    const stem = file.slice(0, dotIdx);
    const ext = file.slice(dotIdx);
    if (stem.endsWith("-unblocked")) {
      return `${dir}${stem}${ext}`;
    }
    return `${dir}${stem}-unblocked${ext}`;
  }

  if (file.endsWith("-unblocked")) {
    return `${dir}${file}`;
  }
  return `${dir}${file}-unblocked`;
}

function splitPath(fullPath: string): { folder: string; fileName: string } {
  const clean = stripQuotes(fullPath);
  const lastSep = Math.max(clean.lastIndexOf("\\"), clean.lastIndexOf("/"));
  if (lastSep < 0) {
    return { folder: "", fileName: clean };
  }
  return {
    folder: clean.slice(0, lastSep),
    fileName: clean.slice(lastSep + 1),
  };
}

export function buildQpdfUnlockCommand(inputPath: string, outputPath: string): string {
  const inArg = escapePowerShellSingleQuoted(stripQuotes(inputPath) || "C:\\path\\to\\locked.pdf");
  const outArg = escapePowerShellSingleQuoted(stripQuotes(outputPath) || "C:\\path\\to\\locked-unblocked.pdf");
  return [
    '$pw = Read-Host "PDF password" -AsSecureString',
    '$plainPw = [System.Net.NetworkCredential]::new("", $pw).Password',
    `& "${QPDF_EXE}" --password="$plainPw" --decrypt ${inArg} ${outArg}`,
    "$plainPw = $null; $pw = $null",
  ].join("\n");
}

function readSavedFolder(): string {
  try {
    return window.localStorage.getItem(STORAGE_KEY) ?? "";
  } catch {
    return "";
  }
}

function saveFolder(value: string): void {
  try {
    if (value) {
      window.localStorage.setItem(STORAGE_KEY, value);
    } else {
      window.localStorage.removeItem(STORAGE_KEY);
    }
  } catch {
    // Ignore storage errors (private browsing, quota, etc.).
  }
}

export function PdfUnlockHelper() {
  const fileInputRef = useRef<HTMLInputElement | null>(null);
  const [folderPath, setFolderPath] = useState<string>(() => readSavedFolder());
  const [fileName, setFileName] = useState<string>("");
  const [copiedKey, setCopiedKey] = useState<"unlock" | "install" | null>(null);
  const [copyError, setCopyError] = useState<string | null>(null);
  const installPulse = useConfirmPulse(160);
  const unlockPulse = useConfirmPulse(160);

  const lockedPath = useMemo(() => {
    if (!fileName) {
      return "";
    }
    return joinFolderAndFile(folderPath, fileName);
  }, [folderPath, fileName]);

  const unblockedPath = useMemo(
    () => buildUnblockedPdfPath(lockedPath),
    [lockedPath],
  );

  const unlockCommand = useMemo(
    () => buildQpdfUnlockCommand(lockedPath, unblockedPath),
    [lockedPath, unblockedPath],
  );

  const hasFullPath = lockedPath.length > 0 && (lockedPath.includes("\\") || lockedPath.includes("/"));

  function handleFolderChange(value: string) {
    const clean = stripQuotes(value);
    setFolderPath(clean);
    saveFolder(clean);
  }

  function handleFullPathPaste(value: string) {
    const clean = stripQuotes(value);
    if (clean.includes("\\") || clean.includes("/")) {
      const parsed = splitPath(clean);
      setFolderPath(parsed.folder);
      setFileName(parsed.fileName);
      saveFolder(parsed.folder);
      return;
    }
    setFileName(clean);
  }

  function handleFilePicked(event: React.ChangeEvent<HTMLInputElement>) {
    const picked = event.target.files?.[0];
    if (!picked) {
      return;
    }
    setFileName(picked.name);
    setCopiedKey(null);
    setCopyError(null);
  }

  async function copyText(text: string, key: "unlock" | "install") {
    setCopyError(null);
    try {
      if (navigator.clipboard && typeof navigator.clipboard.writeText === "function") {
        await navigator.clipboard.writeText(text);
        setCopiedKey(key);
        if (key === "install") {
          installPulse.trigger();
        } else {
          unlockPulse.trigger();
        }
        return;
      }
      setCopyError("Clipboard access is unavailable. Select the command above and press Ctrl+C.");
    } catch {
      setCopyError("Could not copy automatically. Select the command above and press Ctrl+C.");
    }
  }

  return (
    <section
      aria-labelledby="pdf-unlock-helper-heading"
      className="flex flex-col gap-4 rounded-lg border border-primary/30 bg-primary-soft/40 p-4"
    >
      <div className="flex flex-wrap items-start justify-between gap-2">
        <div>
          <h3 id="pdf-unlock-helper-heading" className="text-sm font-medium text-foreground">
            Interactive unlock command builder
          </h3>
          <p className="mt-1 text-xs text-secondary-foreground">
            Pick your locked PDF (or paste its full path via <strong>Shift + Right-click → Copy as path</strong>) to
            build the exact PowerShell command. TrueTally never uploads the PDF or touches your password.
          </p>
        </div>
      </div>

      <div className="grid grid-cols-1 gap-3 md:grid-cols-2">
        <div className="flex flex-col gap-1.5">
          <label htmlFor="unlock-folder-input" className="text-xs font-medium text-foreground">
            Folder path (saved for next time)
          </label>
          <input
            id="unlock-folder-input"
            type="text"
            value={folderPath}
            onChange={(e) => handleFolderChange(e.target.value)}
            placeholder="e.g. C:\Users\You\Downloads"
            className="h-nav-row w-full rounded-md border border-input bg-background px-3 font-mono text-xs text-foreground placeholder:text-muted-foreground"
          />
          <p className="text-xs text-muted-foreground">
            Browsers hide the folder name for security when you browse, so enter the folder once here (or paste the full
            path below).
          </p>
        </div>

        <div className="flex flex-col gap-1.5">
          <label htmlFor="unlock-full-path-input" className="text-xs font-medium text-foreground">
            Locked PDF filename or full path
          </label>
          <div className="flex gap-2">
            <input
              id="unlock-full-path-input"
              type="text"
              value={lockedPath || fileName}
              onChange={(e) => handleFullPathPaste(e.target.value)}
              placeholder="Browse or paste full path to .pdf"
              className="h-nav-row w-full rounded-md border border-input bg-background px-3 font-mono text-xs text-foreground placeholder:text-muted-foreground"
            />
            <input
              ref={fileInputRef}
              type="file"
              accept=".pdf,application/pdf"
              aria-label="Browse locked PDF"
              onChange={handleFilePicked}
              className="sr-only"
            />
            <Button
              type="button"
              variant="outline"
              onClick={() => fileInputRef.current?.click()}
              className="shrink-0"
            >
              <FolderOpen className="size-icon-sm" aria-hidden="true" />
              Browse PDF
            </Button>
          </div>
          {unblockedPath ? (
            <p className="text-xs text-secondary-foreground">
              Output file: <code className="rounded-sm bg-background px-1 py-0.5 font-mono text-xs text-foreground">{unblockedPath}</code>
            </p>
          ) : null}
        </div>
      </div>

      <div className="flex flex-col gap-2">
        <div className="flex flex-wrap items-center justify-between gap-2">
          <span className="text-xs font-medium text-foreground">PowerShell unlock command</span>
          <div className="flex flex-wrap gap-2">
            <ConfirmPulse active={installPulse.active} pulseKey={installPulse.pulseKey}>
              <Button
                type="button"
                variant="outline"
                size="sm"
                onClick={() => void copyText(INSTALL_COMMAND, "install")}
              >
                <IconCrossfade
                  activeKey={copiedKey === "install" ? "check" : "copy"}
                  icon={
                    copiedKey === "install" ? (
                      <Check className="size-icon-sm text-positive" strokeWidth={1.5} aria-hidden="true" />
                    ) : (
                      <Copy className="size-icon-sm" strokeWidth={1.5} aria-hidden="true" />
                    )
                  }
                />
                {copiedKey === "install" ? "Copied install" : "Copy qpdf install"}
              </Button>
            </ConfirmPulse>
            <ConfirmPulse active={unlockPulse.active} pulseKey={unlockPulse.pulseKey}>
              <Button
                type="button"
                size="sm"
                onClick={() => void copyText(unlockCommand, "unlock")}
                disabled={!fileName}
              >
                <IconCrossfade
                  activeKey={copiedKey === "unlock" ? "check" : "terminal"}
                  icon={
                    copiedKey === "unlock" ? (
                      <Check className="size-icon-sm" strokeWidth={1.5} aria-hidden="true" />
                    ) : (
                      <Terminal className="size-icon-sm" strokeWidth={1.5} aria-hidden="true" />
                    )
                  }
                />
                {copiedKey === "unlock" ? "Copied command" : "Copy command for PowerShell"}
              </Button>
            </ConfirmPulse>
          </div>
        </div>

        <pre
          aria-label="Generated PowerShell unlock command"
          className="overflow-x-auto rounded-md border border-border bg-background p-3 font-mono text-xs leading-relaxed text-foreground"
        >
          <code>{unlockCommand}</code>
        </pre>

        {!hasFullPath && fileName ? (
          <p className="text-xs text-warning">
            Add the folder path above so the command points to the exact file on your computer.
          </p>
        ) : null}

        {copyError ? (
          <p className="text-xs text-destructive" role="alert">
            {copyError}
          </p>
        ) : null}

        {copiedKey === "unlock" ? (
          <div
            role="status"
            className="rounded-md border border-positive/30 bg-positive-soft px-3 py-2 text-xs text-foreground"
          >
            Command copied. Browsers cannot launch PowerShell directly for security — press{" "}
            <strong className="font-semibold">Win+R</strong>, type{" "}
            <code className="rounded-sm bg-background px-1 font-mono">powershell</code>, press{" "}
            <strong className="font-semibold">Enter</strong>, then paste (
            <strong className="font-semibold">Ctrl+V</strong>) and run.
          </div>
        ) : (
          <p className="text-xs text-muted-foreground">
            For security, web browsers cannot open PowerShell directly. Click{" "}
            <strong className="font-medium text-foreground">Copy command for PowerShell</strong>, press{" "}
            <strong className="font-medium text-foreground">Win+R</strong>, type{" "}
            <code className="rounded-sm bg-background px-1 font-mono">powershell</code>, press{" "}
            <strong className="font-medium text-foreground">Enter</strong>, and paste (
            <strong className="font-medium text-foreground">Ctrl+V</strong>).
          </p>
        )}
      </div>
    </section>
  );
}
