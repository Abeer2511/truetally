import { QueryClientProvider } from "@tanstack/react-query";
import { fireEvent, render, screen, within } from "@testing-library/react";
import { MemoryRouter } from "react-router";
import { describe, expect, it, vi } from "vitest";
import { createAppQueryClient } from "@/app/App";
import { LedgerFilterProvider } from "@/app/LedgerFilterContext";
import { LinesPage } from "./LinesPage";
import { ReviewPage } from "@/features/review/ReviewPage";

function jsonResponse(body: unknown, status = 200): Response {
  return new Response(JSON.stringify(body), {
    status,
    headers: { "Content-Type": "application/json" },
  });
}

describe("Review line source info and import preview popup", () => {
  it("reveals the PDF/Excel filename on hover over the info icon and opens import preview popup when clicked", async () => {
    const keyPdf = "a".repeat(64);
    const keyManual = "b".repeat(64);

    const pdfLine = {
      accountId: 10,
      lineKey: keyPdf,
      postingDate: "2026-11-05",
      amount: "120.00",
      direction: "D" as const,
      reference: "771122",
      description: "UPI/DR/771122/CORNER SHOP/Tea",
      runningBalance: "9880.00",
      channel: "upi" as const,
      upiKind: "P2M" as const,
      counterpartyName: "CORNER SHOP",
      counterpartyVpa: "corner@oksbi",
      labelSource: "none" as const,
      ruleId: null,
      entryKind: "unclassified" as const,
      counterpartyId: null,
      categoryId: null,
      bucket: null,
      note: null,
      decideLater: false,
      splits: [],
      entryId: 501,
      transferState: null,
      sourceDocumentId: 42,
      sourceFilename: "sbi-nov-2026.pdf",
    };

    const manualLikeLine = {
      ...pdfLine,
      lineKey: keyManual,
      postingDate: "2026-11-06",
      description: "Cash adjustment",
      sourceDocumentId: null,
      sourceFilename: null,
    };

    const previewPayload = {
      documentId: 42,
      sectionIndex: 0,
      docType: "sbi_statement",
      accountId: 10,
      candidateAccountIds: [10],
      periodStart: "2026-11-01",
      periodEnd: "2026-11-30",
      openingBalance: "10000.00",
      closingBalance: "9880.00",
      totalLines: 1,
      newLines: 0,
      existingLines: 1,
      possibleDuplicates: [],
      lines: [
        {
          postingDate: "2026-11-05",
          amount: "120.00",
          direction: "D",
          reference: "771122",
          description: "UPI/DR/771122/CORNER SHOP/Tea",
          runningBalance: "9880.00",
          page: 1,
          rowOnPage: 3,
        },
      ],
      checks: [
        { name: "running_balance", passed: true },
        { name: "opening_closing", passed: true },
      ],
      roundingAdjustments: [],
      overlapsClosedMonth: null,
      mismatchWarnings: [],
      committed: true,
      sections: [
        {
          sectionIndex: 0,
          accountType: "savings",
          maskedAccountNumber: "6111",
          accountId: 10,
          periodStart: "2026-11-01",
          periodEnd: "2026-11-30",
          openingBalance: "10000.00",
          closingBalance: "9880.00",
          totalLines: 1,
          committed: true,
        },
      ],
    };

    const fetchMock = vi.fn(async (input: RequestInfo | URL) => {
      const url = typeof input === "string" ? input : input instanceof Request ? input.url : String(input);
      if (url.includes("/api/accounts")) {
        return jsonResponse([
          {
            id: 10,
            kind: "savings",
            name: "SBI Main",
            institution: "sbi",
            maskedIdentifier: "6111",
            currency: "INR",
            openingDate: "2026-10-01",
            openingBalance: "10000.00",
            isSpendingAccount: true,
            archived: false,
            balance: "9880.00",
          },
        ]);
      }
      if (url.includes("/api/categories")) {
        return jsonResponse([]);
      }
      if (url.includes("/api/lines")) {
        return jsonResponse({ items: [pdfLine, manualLikeLine], nextCursor: null });
      }
      if (url.includes("/api/documents/42/preview")) {
        return jsonResponse(previewPayload);
      }
      return jsonResponse({ detail: "Not found" }, 404);
    });
    vi.stubGlobal("fetch", fetchMock);

    const queryClient = createAppQueryClient();
    render(
      <QueryClientProvider client={queryClient}>
        <MemoryRouter>
          <LedgerFilterProvider>
            <LinesPage />
          </LedgerFilterProvider>
        </MemoryRouter>
      </QueryClientProvider>,
    );

    expect(await screen.findByText("UPI/DR/771122/CORNER SHOP/Tea")).toBeInTheDocument();

    const infoButton = screen.getByRole("button", {
      name: "Source document info for sbi-nov-2026.pdf",
    });
    expect(screen.queryByRole("tooltip")).not.toBeInTheDocument();

    // Hovering info icon reveals the filename metadata button; lines without a source doc omit the icon.
    fireEvent.mouseEnter(infoButton);
    const filenameButton = await screen.findByRole("button", { name: "sbi-nov-2026.pdf" });
    expect(screen.getAllByLabelText(/Source document info/)).toHaveLength(1);

    // Clicking the filename opens the import preview popup dialog.
    fireEvent.click(filenameButton);

    const dialog = await screen.findByRole("dialog", { name: "Preview: sbi-nov-2026.pdf" });
    expect(await within(dialog).findByText("SBI Main (••6111)")).toBeInTheDocument();
    expect(within(dialog).getByText("p1 r3")).toBeInTheDocument();
    expect(within(dialog).getByText("UPI/DR/771122/CORNER SHOP/Tea")).toBeInTheDocument();

    fireEvent.click(within(dialog).getByRole("button", { name: "Close import preview" }));
    expect(screen.queryByRole("dialog")).not.toBeInTheDocument();
  });

  it("shows the Excel source info icon on Unknown payees sample rows and opens preview popup on click", async () => {
    const keyXlsx = "c".repeat(64);
    const xlsxSampleLine = {
      accountId: 20,
      lineKey: keyXlsx,
      postingDate: "2026-11-06",
      amount: "0.25",
      direction: "D" as const,
      reference: "IND-FEE",
      description: "INDmoney fee line",
      runningBalance: "10.00",
      channel: "other" as const,
      upiKind: null,
      counterpartyName: null,
      counterpartyVpa: null,
      labelSource: "none" as const,
      ruleId: null,
      entryKind: "unclassified" as const,
      counterpartyId: null,
      categoryId: null,
      bucket: null,
      note: null,
      decideLater: false,
      splits: [],
      entryId: 601,
      transferState: null,
      sourceDocumentId: 77,
      sourceFilename: "indmoney-wallet-nov.xlsx",
    };

    const fetchMock = vi.fn(async (input: RequestInfo | URL) => {
      const url = typeof input === "string" ? input : input instanceof Request ? input.url : String(input);
      if (url.includes("/api/accounts")) {
        return jsonResponse([
          {
            id: 20,
            kind: "us_broker",
            name: "INDmoney US",
            institution: "indmoney",
            maskedIdentifier: null,
            currency: "USD",
            openingDate: "2026-10-01",
            openingBalance: "0.00",
            isSpendingAccount: false,
            archived: false,
            balance: "0.00",
          },
        ]);
      }
      if (url.includes("/api/categories")) {
        return jsonResponse([]);
      }
      if (url.includes("/api/counterparties")) {
        return jsonResponse([]);
      }
      if (url.includes("/api/counterparty-rules")) {
        return jsonResponse([]);
      }
      if (url.includes("/api/review/unknown-payees")) {
        return jsonResponse([
          {
            groupKey: "grp-1",
            matchField: "descriptor_contains",
            pattern: "INDmoney fee",
            displayGuess: "INDmoney fee",
            lineCount: 1,
            totalOut: "0.25",
            totalIn: "0.00",
            upiKind: null,
            suggestedCounterpartyId: null,
            sample: [xlsxSampleLine],
          },
        ]);
      }
      if (url.includes("/api/documents/77/preview")) {
        return jsonResponse({
          documentId: 77,
          sectionIndex: 0,
          docType: "indmoney_wallet",
          accountId: 20,
          candidateAccountIds: [20],
          periodStart: "2026-11-01",
          periodEnd: "2026-11-30",
          openingBalance: "10.25",
          closingBalance: "10.00",
          totalLines: 1,
          newLines: 0,
          existingLines: 1,
          possibleDuplicates: [],
          lines: [
            {
              postingDate: "2026-11-06",
              amount: "0.25",
              direction: "D",
              reference: "IND-FEE",
              description: "INDmoney fee line",
              runningBalance: "10.00",
              page: 1,
              rowOnPage: 9,
            },
          ],
          checks: [{ name: "running_balance", passed: true }],
          roundingAdjustments: [],
          overlapsClosedMonth: null,
          mismatchWarnings: [],
          committed: true,
          sections: [],
        });
      }
      return jsonResponse({ detail: "Not found" }, 404);
    });
    vi.stubGlobal("fetch", fetchMock);

    const queryClient = createAppQueryClient();
    render(
      <QueryClientProvider client={queryClient}>
        <MemoryRouter>
          <LedgerFilterProvider>
            <ReviewPage />
          </LedgerFilterProvider>
        </MemoryRouter>
      </QueryClientProvider>,
    );

    const infoButton = await screen.findByRole("button", {
      name: "Source document info for indmoney-wallet-nov.xlsx",
    });
    fireEvent.mouseEnter(infoButton);
    fireEvent.click(await screen.findByRole("button", { name: "indmoney-wallet-nov.xlsx" }));

    const dialog = await screen.findByRole("dialog", { name: "Preview: indmoney-wallet-nov.xlsx" });
    expect(await within(dialog).findByText("p1 r9")).toBeInTheDocument();
    expect(within(dialog).getByText("INDmoney US")).toBeInTheDocument();

    fireEvent.keyDown(window, { key: "Escape" });
    expect(screen.queryByRole("dialog")).not.toBeInTheDocument();
  });
});
