import { fireEvent, render, screen, waitFor } from "@testing-library/react";
import { afterEach, describe, expect, it, vi } from "vitest";
import { buildQpdfUnlockCommand, buildUnblockedPdfPath, PdfUnlockHelper } from "./PdfUnlockHelper";

describe("PdfUnlockHelper", () => {
  afterEach(() => {
    window.localStorage.clear();
    vi.restoreAllMocks();
  });

  it("appends -unblocked before the extension and escapes single quotes for PowerShell", () => {
    expect(buildUnblockedPdfPath("D:\\Reports\\my cas.pdf")).toBe("D:\\Reports\\my cas-unblocked.pdf");
    expect(buildUnblockedPdfPath("D:\\Reports\\cas-unblocked.pdf")).toBe("D:\\Reports\\cas-unblocked.pdf");

    const cmd = buildQpdfUnlockCommand("D:\\Bob's Files\\cas.pdf", "D:\\Bob's Files\\cas-unblocked.pdf");
    expect(cmd).toContain("'D:\\Bob''s Files\\cas.pdf'");
    expect(cmd).toContain("'D:\\Bob''s Files\\cas-unblocked.pdf'");
    expect(cmd).toContain("C:\\Program Files\\qpdf\\bin\\qpdf.exe");
  });

  it("updates the command when browsing a PDF, pasting a quoted path, and copies for PowerShell", async () => {
    const writeText = vi.fn().mockResolvedValue(undefined);
    Object.defineProperty(navigator, "clipboard", {
      value: { writeText },
      configurable: true,
    });

    render(<PdfUnlockHelper />);

    // Enter folder path (persisted to localStorage).
    const folderInput = screen.getByLabelText("Folder path (saved for next time)");
    fireEvent.change(folderInput, { target: { value: "D:\\Scratch\\tt\\" } });
    expect(window.localStorage.getItem("tt.kb.unlockFolder")).toBe("D:\\Scratch\\tt\\");

    // Pick a file via Browse PDF.
    const fileInput = screen.getByLabelText("Browse locked PDF");
    const file = new File(["%PDF-1.4"], "cdsl-oct.pdf", { type: "application/pdf" });
    fireEvent.change(fileInput, { target: { files: [file] } });

    expect(screen.getByText("D:\\Scratch\\tt\\cdsl-oct-unblocked.pdf")).toBeInTheDocument();

    const copyBtn = screen.getByRole("button", { name: "Copy command for PowerShell" });
    expect(copyBtn).not.toBeDisabled();
    fireEvent.click(copyBtn);

    await waitFor(() => expect(writeText).toHaveBeenCalledTimes(1));
    const copied = writeText.mock.calls[0][0] as string;
    expect(copied).toContain("--decrypt 'D:\\Scratch\\tt\\cdsl-oct.pdf' 'D:\\Scratch\\tt\\cdsl-oct-unblocked.pdf'");
    expect(await screen.findByText(/Command copied\. Browsers cannot launch PowerShell directly/i)).toBeInTheDocument();

    // Pasting a quoted full Windows path (Copy as path) splits folder + filename automatically.
    const fullPathInput = screen.getByLabelText("Locked PDF filename or full path");
    fireEvent.change(fullPathInput, { target: { value: '"C:\\My Docs\\statement.pdf"' } });
    expect(folderInput).toHaveValue("C:\\My Docs");
    expect(screen.getByText("C:\\My Docs\\statement-unblocked.pdf")).toBeInTheDocument();
  });
});
