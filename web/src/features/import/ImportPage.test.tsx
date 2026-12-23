import { QueryClientProvider } from "@tanstack/react-query";
import { fireEvent, render, screen, waitFor } from "@testing-library/react";
import { MemoryRouter } from "react-router";
import { describe, expect, it, vi } from "vitest";
import { createAppQueryClient } from "@/app/App";
import { ImportPage } from "./ImportPage";

function jsonResponse(body: unknown, status = 200): Response {
  return new Response(JSON.stringify(body), {
    status,
    headers: { "Content-Type": "application/json" },
  });
}

describe("ImportPage", () => {
  it("uploads a file, switches preview section, submits duplicate decision, commits, undoes, and shows rejection detail", async () => {
    let docStatus: "received" | "parsed" | "committed" | "undone" = "parsed";
    let retriedDocumentId: number | null = null;
    let committedPayload: {
      accountId?: number;
      sectionIndex?: number;
      duplicateDecisions?: Array<{ lineIndex: number; decision: string }>;
    } | null = null;

    const lineKeyA = "a".repeat(64);

    const fetchMock = vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
      const url = typeof input === "string" ? input : input instanceof Request ? input.url : String(input);
      const method = (init?.method ?? (input instanceof Request ? input.method : "GET")).toUpperCase();

      if (url.includes("/api/accounts") && method === "GET") {
        return jsonResponse([
          {
            id: 10,
            kind: "savings",
            name: "SBI Savings",
            institution: "sbi",
            maskedIdentifier: "5951",
            currency: "INR",
            openingDate: "2026-04-01",
            openingBalance: "1000.00",
            balance: "1000.00",
            balanceAsOf: "2026-10-31",
            coveredTo: "2026-10-31",
            isSpendingAccount: true,
            statementDueDay: null,
            archived: false,
          },
          {
            id: 11,
            kind: "loan",
            name: "SBI Loan",
            institution: "sbi",
            maskedIdentifier: "8411",
            currency: "INR",
            openingDate: "2026-04-01",
            openingBalance: "-160000.00",
            balance: "-160000.00",
            balanceAsOf: "2026-10-31",
            coveredTo: "2026-10-31",
            isSpendingAccount: false,
            statementDueDay: null,
            archived: false,
          },
        ]);
      }

      if (url.includes("/api/llm/usage") && method === "GET") {
        return jsonResponse({
          month: "2026-12",
          model: "gpt-4o-mini",
          openAiKeyConfigured: true,
          callCount: 2,
          inputTokens: 1200,
          outputTokens: 300,
          totalCostUsd: "0.001200",
          softWarningUsd: "2.00",
          softWarningTriggered: false,
          lastCallOutcome: "ok",
          lastCallAt: "2026-12-08T10:00:00Z",
          recentCalls: [],
        });
      }

      if (url.includes("/api/extraction-reviews") && method === "GET") {
        return jsonResponse([]);
      }

      if (url.endsWith("/api/documents") && method === "GET") {
        return jsonResponse([
          {
            id: 1,
            docType: "sbi_statement",
            accountId: 10,
            originalFilename: "sbi-oct.pdf",
            pageCount: 10,
            status: docStatus,
            rejectCode: null,
            rejectDetail: null,
            parserName: "sbi_statement",
            parserVersion: "1.0.0",
            selectedDocType: null,
            detectedDocType: "sbi_statement",
            selectedAccountId: null,
            mismatchWarnings: [],
            receivedAt: "2026-12-08T10:00:00Z",
            committedAt: docStatus === "committed" ? "2026-12-08T10:05:00Z" : null,
            jobId: 5,
          },
          {
            id: 2,
            docType: "sbi_statement",
            accountId: null,
            originalFilename: "sbi-broken.pdf",
            pageCount: 10,
            status: "rejected",
            rejectCode: "balance_check_failed",
            rejectDetail: "running_balance at page 7, row 5: expected 26079.93, found 26099.93",
            parserName: "sbi_statement",
            parserVersion: "1.0.0",
            selectedDocType: null,
            detectedDocType: "sbi_statement",
            selectedAccountId: null,
            mismatchWarnings: [],
            receivedAt: "2026-12-08T09:00:00Z",
            committedAt: null,
            jobId: 4,
          },
        ]);
      }

      if (url.endsWith("/api/documents") && method === "POST") {
        return jsonResponse(
          [{ fileName: "sbi-oct.pdf", outcome: "queued", documentId: 1, jobId: 5 }],
          202,
        );
      }

      if (url.endsWith("/api/jobs/5") && method === "GET") {
        docStatus = "parsed";
        return jsonResponse({
          id: 5,
          kind: "parse_document",
          subjectId: 1,
          status: "done",
          attempts: 1,
          errorCode: null,
          errorDetail: null,
          startedAt: "2026-12-08T10:00:01Z",
          finishedAt: "2026-12-08T10:00:02Z",
        });
      }

      if (url.includes("/api/documents/1/preview") && method === "GET") {
        const isSection2 = url.includes("sectionIndex=2");
        return jsonResponse({
          documentId: 1,
          docType: "sbi_statement",
          accountId: isSection2 ? 11 : 10,
          candidateAccountIds: [10, 11],
          periodStart: "2026-10-01",
          periodEnd: "2026-10-31",
          openingBalance: isSection2 ? "166544.10" : "22592.51",
          closingBalance: isSection2 ? "161031.20" : "12378.01",
          totalLines: isSection2 ? 2 : 16,
          newLines: isSection2 ? 2 : 15,
          existingLines: 0,
          possibleDuplicates: isSection2
            ? []
            : [
                {
                  lineIndex: 3,
                  line: {
                    postingDate: "2026-10-12",
                    amount: "450.00",
                    direction: "D",
                    reference: "689857693999",
                    description: "UPI/DR/689857693999/CAFE",
                    runningBalance: "15000.00",
                    page: 7,
                    rowOnPage: 4,
                  },
                  matches: [
                    {
                      accountId: 10,
                      lineKey: lineKeyA,
                      postingDate: "2026-10-11",
                      amount: "450.00",
                      direction: "D",
                      reference: null,
                      description: "Prior cafe debit",
                      runningBalance: "15000.00",
                      channel: "upi",
                      upiKind: "P2M",
                      counterpartyName: "CAFE",
                      counterpartyVpa: null,
                      labelSource: "none",
                      ruleId: null,
                      entryKind: "unclassified",
                      counterpartyId: null,
                      categoryId: null,
                      bucket: null,
                      note: null,
                      decideLater: false,
                      splits: [],
                      entryId: 100,
                      transferState: null,
                    },
                  ],
                },
              ],
          checks: [
            { name: "running_balance", passed: true },
            { name: "opening_closing", passed: true },
          ],
          lines: isSection2
            ? [
                {
                  postingDate: "2026-10-05",
                  amount: "5512.90",
                  direction: "C",
                  reference: null,
                  description: "DEPOSIT TRANSFER",
                  runningBalance: "161031.20",
                  page: 10,
                  rowOnPage: 1,
                },
              ]
            : [
                {
                  postingDate: "2026-10-01",
                  amount: "77.02",
                  direction: "C",
                  reference: "689857693934",
                  description: "UPI/CR/689857693934/PAVELHA/HDFC/fki3569@ok",
                  runningBalance: "22669.53",
                  page: 7,
                  rowOnPage: 1,
                },
              ],
          overlapsClosedMonth: null,
          sections: [
            {
              sectionIndex: 0,
              accountType: "SAVING ACCOUNT",
              maskedAccountNumber: "XXXXXXX5951",
              accountId: 10,
              periodStart: "2026-10-01",
              periodEnd: "2026-10-31",
              openingBalance: "22592.51",
              closingBalance: "12378.01",
              totalLines: 16,
            },
            {
              sectionIndex: 2,
              accountType: "DL/TL ACCOUNT",
              maskedAccountNumber: "XXXXXXX8411",
              accountId: 11,
              periodStart: "2026-10-01",
              periodEnd: "2026-10-31",
              openingBalance: "166544.10",
              closingBalance: "161031.20",
              totalLines: 2,
            },
          ],
        });
      }

      if (url.endsWith("/api/documents/1/commit") && method === "POST") {
        const bodyText = typeof init?.body === "string" ? init.body : await (input as Request).text();
        committedPayload = JSON.parse(bodyText);
        docStatus = "committed";
        return jsonResponse({
          documentId: 1,
          status: "committed",
          linesAdded: 15,
          linesAlreadyPresent: 0,
          linesRemoved: 0,
          reopenedMonths: [],
        });
      }

      if (url.endsWith("/api/documents/2/diagnostics") && method === "GET") {
        return jsonResponse({
          documentId: 2,
          docType: "sbi_statement",
          status: "rejected",
          rejectCode: "balance_check_failed",
          rejectDetail: "running_balance at page 7, row 5: expected 26079.93, found 26099.93",
          extractionReviewId: null,
          failedCheck: null,
          failedDetail: null,
          extractedJson: null,
          sourcePages: [
            {
              pageNumber: 7,
              lines: ["05-11-26 | UPI/DR/MART | 120.00 | 26099.93"],
            },
          ],
        });
      }

      if (url.endsWith("/api/documents/2/retry") && method === "POST") {
        retriedDocumentId = 2;
        return jsonResponse({ jobId: 4 }, 202);
      }

      if (url.endsWith("/api/jobs/4") && method === "GET") {
        return jsonResponse({
          id: 4,
          kind: "parse_document",
          subjectId: 2,
          status: "done",
          attempts: 2,
          errorCode: null,
          errorDetail: null,
          startedAt: "2026-12-08T09:05:00Z",
          finishedAt: "2026-12-08T09:05:01Z",
        });
      }

      if (url.endsWith("/api/documents/1/undo") && method === "POST") {
        docStatus = "undone";
        return jsonResponse({
          documentId: 1,
          status: "undone",
          linesAdded: 0,
          linesAlreadyPresent: 0,
          linesRemoved: 15,
          reopenedMonths: [],
        });
      }

      throw new Error(`Unexpected request: ${method} ${url}`);
    });

    vi.stubGlobal("fetch", fetchMock);

    render(
      <QueryClientProvider client={createAppQueryClient()}>
        <MemoryRouter>
          <ImportPage />
        </MemoryRouter>
      </QueryClientProvider>,
    );

    expect(await screen.findByText("sbi-oct.pdf")).toBeInTheDocument();

    // Check rejection details display (check, location, expected, found), sent page text, and retry parse action.
    fireEvent.click(screen.getByRole("button", { name: "Details" }));
    expect(await screen.findByText("page 7, row 5")).toBeInTheDocument();
    expect(screen.getByText(/balance or total check on the statement did not add up/)).toBeInTheDocument();
    expect(screen.getByText("26079.93")).toBeInTheDocument();
    expect(screen.getByText("26099.93")).toBeInTheDocument();
    expect(screen.getByText(/Document #2 \(sbi-broken\.pdf\) rejected/)).toBeInTheDocument();
    expect(await screen.findByText(/05-11-26 \| UPI\/DR\/MART/)).toBeInTheDocument();

    fireEvent.click(screen.getByRole("button", { name: "Retry parse" }));
    await waitFor(() => {
      expect(retriedDocumentId).toBe(2);
    });

    // Preview parsed multi-section document & keep duplicate decision -> commit -> undo.
    fireEvent.click(screen.getByRole("button", { name: "Preview" }));
    expect(await screen.findByText("Possible duplicate rows (1)")).toBeInTheDocument();
    expect(screen.getByText("UPI/CR/689857693934/PAVELHA/HDFC/fki3569@ok")).toBeInTheDocument();
    expect(screen.getByText("₹22,669.53")).toBeInTheDocument();

    const decisionSelect = screen.getByLabelText("Decision for row 3");
    fireEvent.change(decisionSelect, { target: { value: "keep" } });

    fireEvent.click(screen.getByRole("button", { name: "Commit import" }));
    await waitFor(() => {
      expect(committedPayload).not.toBeNull();
    });
    expect(committedPayload!.duplicateDecisions).toEqual([{ lineIndex: 3, decision: "keep" }]);
    expect(await screen.findByText(/15 added/)).toBeInTheDocument();

    fireEvent.click(screen.getByRole("button", { name: "Undo import" }));
    expect(await screen.findByText(/15 removed/)).toBeInTheDocument();
  });

  it("opens uploaded and re-uploaded files in horizontal tabs without duplicate preview panels, hiding commit on committed sections", async () => {
    vi.stubGlobal(
      "fetch",
      vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
        const url = typeof input === "string" ? input : input instanceof Request ? input.url : String(input);
        const method = (init?.method ?? (input instanceof Request ? input.method : "GET")).toUpperCase();

        if (url.includes("/api/accounts") && method === "GET") {
          return jsonResponse([
            {
              id: 10,
              kind: "savings",
              name: "SBI Savings",
              institution: "sbi",
              maskedIdentifier: "5951",
              currency: "INR",
              openingDate: "2026-04-01",
              openingBalance: "1000.00",
              balance: "1000.00",
              balanceAsOf: "2026-10-31",
              coveredTo: "2026-10-31",
              isSpendingAccount: true,
              statementDueDay: null,
              archived: false,
            },
            {
              id: 11,
              kind: "loan",
              name: "SBI Loan",
              institution: "sbi",
              maskedIdentifier: "8411",
              currency: "INR",
              openingDate: "2026-04-01",
              openingBalance: "-100000.00",
              balance: "-100000.00",
              balanceAsOf: "2026-10-31",
              coveredTo: "2026-10-31",
              isSpendingAccount: false,
              statementDueDay: null,
              archived: false,
            },
          ]);
        }

        if (url.includes("/api/llm/usage") && method === "GET") {
        return jsonResponse({
          month: "2026-12",
          model: "gpt-4o-mini",
          openAiKeyConfigured: true,
          callCount: 2,
          inputTokens: 1200,
          outputTokens: 300,
          totalCostUsd: "0.001200",
          softWarningUsd: "2.00",
          softWarningTriggered: false,
          lastCallOutcome: "ok",
          lastCallAt: "2026-12-08T10:00:00Z",
          recentCalls: [],
        });
      }

      if (url.includes("/api/extraction-reviews") && method === "GET") {
          return jsonResponse([]);
        }

        if (url.endsWith("/api/documents") && method === "GET") {
          return jsonResponse([
            {
              id: 1,
              docType: "sbi_statement",
              accountId: 10,
              originalFilename: "sbi-nov.pdf",
              pageCount: 11,
              status: "parsed",
              rejectCode: null,
              rejectDetail: null,
              parserName: "sbi_statement",
              parserVersion: "1.0.0",
              receivedAt: "2026-12-10T10:00:00Z",
              committedAt: null,
              jobId: 11,
            },
            {
              id: 2,
              docType: "sbi_statement",
              accountId: 10,
              originalFilename: "sbi-aug.pdf",
              pageCount: 11,
              status: "committed",
              rejectCode: null,
              rejectDetail: null,
              parserName: "sbi_statement",
              parserVersion: "1.0.0",
              receivedAt: "2026-12-10T09:00:00Z",
              committedAt: "2026-12-10T09:05:00Z",
              jobId: 12,
            },
          ]);
        }

        if (url.endsWith("/api/documents") && method === "POST") {
          return jsonResponse(
            [
              { fileName: "sbi-nov.pdf", outcome: "queued", documentId: 1, jobId: 11 },
              { fileName: "sbi-aug.pdf", outcome: "duplicate_file", documentId: 2, jobId: 12 },
            ],
            202,
          );
        }

        if (url.endsWith("/api/jobs/11") && method === "GET") {
          return jsonResponse({
            id: 11,
            kind: "parse_document",
            subjectId: 1,
            status: "done",
            attempts: 1,
            errorCode: null,
            errorDetail: null,
            startedAt: "2026-12-10T10:00:01Z",
            finishedAt: "2026-12-10T10:00:02Z",
            updatedAt: "2026-12-10T10:00:02Z",
          });
        }

        if (url.includes("/api/documents/1/preview") && method === "GET") {
          return jsonResponse({
            documentId: 1,
            sectionIndex: 0,
            docType: "sbi_statement",
            accountId: 10,
            candidateAccountIds: [10],
            periodStart: "2026-11-01",
            periodEnd: "2026-11-30",
            openingBalance: "5000.00",
            closingBalance: "4800.00",
            totalLines: 1,
            newLines: 1,
            existingLines: 0,
            possibleDuplicates: [],
            lines: [
              {
                postingDate: "2026-11-05",
                amount: "200.00",
                direction: "D",
                reference: "999888777666",
                description: "UPI/DR/999888777666/GROCER/HDFC/grocer@ok",
                runningBalance: "4800.00",
                page: 8,
                rowOnPage: 1,
              },
            ],
            checks: [
              { name: "running_balance", passed: true },
              { name: "opening_closing", passed: true },
            ],
            overlapsClosedMonth: null,
            committed: false,
            sections: [
              {
                sectionIndex: 0,
                accountType: "SAVING ACCOUNT",
                maskedAccountNumber: "XXXXXXX5951",
                accountId: 10,
                periodStart: "2026-11-01",
                periodEnd: "2026-11-30",
                openingBalance: "5000.00",
                closingBalance: "4800.00",
                totalLines: 1,
                committed: false,
              },
              {
                sectionIndex: 1,
                accountType: "DL/TL ACCOUNT",
                maskedAccountNumber: "XXXXXXX8411",
                accountId: 11,
                periodStart: "2026-11-01",
                periodEnd: "2026-11-30",
                openingBalance: "100000.00",
                closingBalance: "95000.00",
                totalLines: 1,
                committed: false,
              },
            ],
          });
        }

        if (url.includes("/api/documents/2/preview") && method === "GET") {
          return jsonResponse({
            documentId: 2,
            sectionIndex: 0,
            docType: "sbi_statement",
            accountId: 10,
            candidateAccountIds: [10],
            periodStart: "2026-08-01",
            periodEnd: "2026-08-31",
            openingBalance: "3000.00",
            closingBalance: "3500.00",
            totalLines: 1,
            newLines: 0,
            existingLines: 1,
            possibleDuplicates: [],
            lines: [
              {
                postingDate: "2026-08-12",
                amount: "500.00",
                direction: "C",
                reference: "111222333444",
                description: "UPI/CR/111222333444/SALARY/ICIC/pay@ok",
                runningBalance: "3500.00",
                page: 8,
                rowOnPage: 2,
              },
            ],
            checks: [
              { name: "running_balance", passed: true },
              { name: "opening_closing", passed: true },
            ],
            overlapsClosedMonth: null,
            committed: true,
            sections: [
              {
                sectionIndex: 0,
                accountType: "SAVING ACCOUNT",
                maskedAccountNumber: "XXXXXXX5951",
                accountId: 10,
                periodStart: "2026-08-01",
                periodEnd: "2026-08-31",
                openingBalance: "3000.00",
                closingBalance: "3500.00",
                totalLines: 1,
                committed: true,
              },
              {
                sectionIndex: 1,
                accountType: "DL/TL ACCOUNT",
                maskedAccountNumber: "XXXXXXX8411",
                accountId: 11,
                periodStart: "2026-08-01",
                periodEnd: "2026-08-31",
                openingBalance: "100000.00",
                closingBalance: "95000.00",
                totalLines: 1,
                committed: true,
              },
            ],
          });
        }

        throw new Error(`Unexpected request: ${method} ${url}`);
      }),
    );

    const { container } = render(
      <QueryClientProvider client={createAppQueryClient()}>
        <MemoryRouter>
          <ImportPage />
        </MemoryRouter>
      </QueryClientProvider>,
    );

    await screen.findByText("sbi-nov.pdf");

    fireEvent.change(screen.getByLabelText("Account / card"), {
      target: { value: "10" },
    });

    const input = container.querySelector('input[type="file"]') as HTMLInputElement;
    const files = [
      new File(["pdf1"], "sbi-nov.pdf", { type: "application/pdf" }),
      new File(["pdf2"], "sbi-aug.pdf", { type: "application/pdf" }),
    ];
    fireEvent.change(input, { target: { files } });

    const tablist = await screen.findByRole("tablist", { name: "Imported file previews" });
    expect(tablist).toBeInTheDocument();
    const tabs = screen.getAllByRole("tab");
    expect(tabs.length).toBe(2);

    // Tab 1 (uncommitted) shows its Linked account, extracted line, and Target account + Commit import, with only ONE preview panel.
    expect(await screen.findByText("UPI/DR/999888777666/GROCER/HDFC/grocer@ok")).toBeInTheDocument();
    expect(screen.getByText("Linked account")).toBeInTheDocument();
    expect(screen.getAllByText(/SBI Savings \(••5951\)/).length).toBeGreaterThanOrEqual(1);
    expect(screen.queryByText("Recent upload results")).not.toBeInTheDocument();
    expect(screen.getAllByRole("tabpanel").length).toBe(1);
    expect(screen.getByRole("button", { name: "Commit import" })).toBeInTheDocument();

    // Switching to Tab 2 (duplicate_file, committed section) still shows Linked account in Preview while hiding Commit import.
    fireEvent.click(tabs[1]);
    expect(await screen.findByText("UPI/CR/111222333444/SALARY/ICIC/pay@ok")).toBeInTheDocument();
    expect(screen.getByText("Linked account")).toBeInTheDocument();
    expect(screen.getAllByText(/SBI Savings \(••5951\)/).length).toBeGreaterThanOrEqual(1);
    expect(screen.queryByRole("button", { name: "Commit import" })).not.toBeInTheDocument();
    expect(screen.getByText("This account section has already been committed to the ledger.")).toBeInTheDocument();
  });

  it("displays bank rounding notice warning when preview includes rounding adjustments", async () => {
    const fetchMock = vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
      const url = typeof input === "string" ? input : input instanceof Request ? input.url : String(input);
      const method = (init?.method ?? (input instanceof Request ? input.method : "GET")).toUpperCase();

      if (url.includes("/api/accounts") && method === "GET") {
        return jsonResponse([
          {
            id: 10,
            kind: "savings",
            name: "SBI Savings",
            institution: "sbi",
            maskedIdentifier: "5951",
            currency: "INR",
            openingDate: "2026-03-31",
            openingBalance: "8779.61",
            balance: "8779.61",
            balanceAsOf: "2026-03-31",
            coveredTo: null,
            isSpendingAccount: true,
            statementDueDay: null,
            archived: false,
          },
        ]);
      }

      if (url.includes("/api/llm/usage") && method === "GET") {
        return jsonResponse({
          month: "2026-12",
          model: "gpt-4o-mini",
          openAiKeyConfigured: true,
          callCount: 2,
          inputTokens: 1200,
          outputTokens: 300,
          totalCostUsd: "0.001200",
          softWarningUsd: "2.00",
          softWarningTriggered: false,
          lastCallOutcome: "ok",
          lastCallAt: "2026-12-08T10:00:00Z",
          recentCalls: [],
        });
      }

      if (url.includes("/api/extraction-reviews") && method === "GET") {
        return jsonResponse([]);
      }

      if (url.endsWith("/api/documents") && method === "GET") {
        return jsonResponse([
          {
            id: 20,
            docType: "sbi_statement",
            accountId: 10,
            originalFilename: "sbi-0526.pdf",
            pageCount: 10,
            status: "parsed",
            rejectCode: null,
            rejectDetail: null,
            parserName: "sbi_statement",
            parserVersion: "1.0.0",
            receivedAt: "2026-12-11T06:00:00Z",
            committedAt: null,
            jobId: 12,
          },
        ]);
      }

      if (url.endsWith("/api/documents/20/preview") && method === "GET") {
        return jsonResponse({
          documentId: 20,
          sectionIndex: 0,
          docType: "sbi_statement",
          accountId: 10,
          candidateAccountIds: [10],
          periodStart: "2026-04-01",
          periodEnd: "2026-04-30",
          openingBalance: "8779.61",
          closingBalance: "2779.62",
          totalLines: 1,
          newLines: 1,
          existingLines: 0,
          possibleDuplicates: [],
          lines: [
            {
              postingDate: "2026-04-01",
              amount: "6000.00",
              direction: "D",
              reference: null,
              description: "DIRECT DR",
              runningBalance: "2779.62",
              page: 8,
              rowOnPage: 1,
            },
          ],
          checks: [
            { name: "running_balance", passed: true },
            { name: "opening_closing", passed: true },
          ],
          roundingAdjustments: [
            {
              check: "running_balance",
              location: "page 8, row 1",
              postingDate: "2026-04-01",
              expectedBalance: "2779.61",
              foundBalance: "2779.62",
              accountDelta: "0.01",
            },
          ],
          overlapsClosedMonth: null,
          committed: false,
          sections: [],
        });
      }

      throw new Error(`Unexpected request: ${method} ${url}`);
    });

    vi.stubGlobal("fetch", fetchMock);

    render(
      <QueryClientProvider client={createAppQueryClient()}>
        <MemoryRouter>
          <ImportPage />
        </MemoryRouter>
      </QueryClientProvider>,
    );

    const previewButtons = await screen.findAllByRole("button", { name: "Preview" });
    fireEvent.click(previewButtons[0]);

    expect(
      await screen.findByText(/Bank rounding notice \(1 discrepancy within ₹0\.05 tolerance\)/),
    ).toBeInTheDocument();
    expect(
      screen.getByText(/Committing will post a \+₹0\.01 rounding adjustment entry/),
    ).toBeInTheDocument();
    expect(
      screen.getByText(/Running balance at page 8, row 1 \(01 Apr 2026\): expected ₹2,779\.61, printed ₹2,779\.62 \(\+₹0\.01\)/),
    ).toBeInTheDocument();
  });

  it("displays open extraction review with source pages beside editable JSON and re-checks edits", async () => {
    let reviewState: "open" | "fixed" = "open";
    let reviewDetail = "closing_balance at document: expected 750.00, found 999.00";
    let reviewCheck: string | null = "closing_balance";
    let reviewJson = '{"openingBalance":"500.00","closingBalance":"999.00","lines":[]}';

    const fetchMock = vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
      const url = typeof input === "string" ? input : input instanceof Request ? input.url : String(input);
      const method = (init?.method ?? (input instanceof Request ? input.method : "GET")).toUpperCase();

      if (url.includes("/api/accounts") && method === "GET") {
        return jsonResponse([]);
      }

      if (url.endsWith("/api/documents") && method === "GET") {
        return jsonResponse([
          {
            id: 30,
            docType: "axis_card",
            accountId: null,
            originalFilename: "axis-card.pdf",
            pageCount: 1,
            status: reviewState === "fixed" ? "parsed" : "rejected",
            rejectCode: reviewState === "fixed" ? null : "extraction_review_required",
            rejectDetail: reviewState === "fixed" ? null : reviewDetail,
            parserName: null,
            parserVersion: null,
            receivedAt: "2026-12-11T07:00:00Z",
            committedAt: null,
            jobId: null,
          },
        ]);
      }

      if (url.includes("/api/llm/usage") && method === "GET") {
        return jsonResponse({
          month: "2026-12",
          model: "gpt-4o-mini",
          openAiKeyConfigured: true,
          callCount: 2,
          inputTokens: 1200,
          outputTokens: 300,
          totalCostUsd: "0.001200",
          softWarningUsd: "2.00",
          softWarningTriggered: false,
          lastCallOutcome: "ok",
          lastCallAt: "2026-12-08T10:00:00Z",
          recentCalls: [],
        });
      }

      if (url.includes("/api/extraction-reviews") && method === "GET") {
        return jsonResponse(
          reviewState === "open"
            ? [
                {
                  id: 5,
                  documentId: 30,
                  docType: "axis_card",
                  llmCallId: 9,
                  state: "open",
                  failedCheck: reviewCheck,
                  failedDetail: reviewDetail,
                  extractedJson: reviewJson,
                  sourcePages: [
                    {
                      pageNumber: 1,
                      lines: ["Card XXXX4455", "Total Amount Due: 750.00"],
                    },
                  ],
                  createdAt: "2026-12-11T07:00:00Z",
                  updatedAt: "2026-12-11T07:00:00Z",
                },
              ]
            : [],
        );
      }

      if (url.endsWith("/api/extraction-reviews/5") && method === "PUT") {
        reviewState = "fixed";
        reviewCheck = null;
        reviewDetail = "";
        const bodyText =
          typeof init?.body === "string"
            ? init.body
            : input instanceof Request
              ? await input.clone().text()
              : "{}";
        const body = JSON.parse(bodyText) as { extractedJson: string };
        reviewJson = body.extractedJson;
        return jsonResponse({
          id: 5,
          documentId: 30,
          docType: "axis_card",
          llmCallId: 9,
          state: "fixed",
          failedCheck: null,
          failedDetail: null,
          extractedJson: reviewJson,
          sourcePages: [
            {
              pageNumber: 1,
              lines: ["Card XXXX4455", "Total Amount Due: 750.00"],
            },
          ],
          createdAt: "2026-12-11T07:00:00Z",
          updatedAt: "2026-12-11T07:05:00Z",
        });
      }

      if (url.includes("/api/documents/30/preview") && method === "GET") {
        return jsonResponse({
          documentId: 30,
          sectionIndex: 0,
          docType: "axis_card",
          accountId: null,
          candidateAccountIds: [],
          periodStart: "2026-11-01",
          periodEnd: "2026-11-30",
          openingBalance: "500.00",
          closingBalance: "750.00",
          totalLines: 0,
          newLines: 0,
          existingLines: 0,
          possibleDuplicates: [],
          lines: [],
          checks: [{ name: "closing_balance", passed: true }],
          roundingAdjustments: [],
          overlapsClosedMonth: null,
          committed: false,
          sections: [],
        });
      }

      throw new Error(`Unexpected request: ${method} ${url}`);
    });

    vi.stubGlobal("fetch", fetchMock);

    render(
      <QueryClientProvider client={createAppQueryClient()}>
        <MemoryRouter>
          <ImportPage />
        </MemoryRouter>
      </QueryClientProvider>,
    );

    expect(
      await screen.findByText(/Extraction reviews needing attention \(1\)/),
    ).toBeInTheDocument();
    expect(screen.getByText(/Total Amount Due: 750\.00/)).toBeInTheDocument();
    expect(screen.getByLabelText("Formatted JSON tree view")).toBeInTheDocument();
    expect(screen.getByText(/"999\.00"/)).toBeInTheDocument();

    // Switch cleanly from tree view to raw edit mode to fix balance.
    fireEvent.click(screen.getByRole("button", { name: "Edit raw" }));
    const textarea = screen.getByLabelText("Extracted JSON (editable)") as HTMLTextAreaElement;
    expect(textarea.value).toContain('\n  "closingBalance"');
    fireEvent.change(textarea, {
      target: { value: '{"openingBalance":"500.00","closingBalance":"750.00","lines":[]}' },
    });
    fireEvent.click(screen.getByRole("button", { name: "Re-check & stage" }));

    expect(
      await screen.findByText(/Document #30 passed checks and is now staged for Preview & Commit\./),
    ).toBeInTheDocument();
  });

  it("supports optional upload hints, retries extraction_review_required docs, shows mismatch warnings, and hides deposits until toggled", async () => {
    let uploadedFormDocType: string | null = null;
    let uploadedFormAccountId: string | null = null;
    let retryBody: Record<string, unknown> | null = null;

    const fetchMock = vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
      const url = typeof input === "string" ? input : input instanceof Request ? input.url : String(input);
      const method = (init?.method ?? (input instanceof Request ? input.method : "GET")).toUpperCase();

      if (url.includes("/api/accounts") && method === "GET") {
        return jsonResponse([
          {
            id: 10,
            kind: "credit_card",
            name: "SBI Pulse",
            institution: "sbi_card",
            maskedIdentifier: "9032",
            currency: "INR",
            openingDate: "2026-07-08",
            openingBalance: "0.00",
            balance: "0.00",
            balanceAsOf: "2026-10-31",
            coveredTo: "2026-10-31",
            isSpendingAccount: true,
            statementDueDay: 25,
            archived: false,
          },
          {
            id: 21,
            kind: "fd",
            name: "SBI FD",
            institution: "sbi",
            maskedIdentifier: null,
            currency: "INR",
            openingDate: "2026-04-01",
            maturityDate: "2027-04-01",
            openingBalance: "50000.00",
            balance: "50000.00",
            balanceAsOf: "2026-10-31",
            coveredTo: null,
            isSpendingAccount: false,
            statementDueDay: null,
            archived: false,
          },
        ]);
      }

      if (url.includes("/api/llm/usage") && method === "GET") {
        return jsonResponse({
          month: "2026-12",
          model: "gpt-4o-mini",
          openAiKeyConfigured: true,
          callCount: 3,
          inputTokens: 3000,
          outputTokens: 600,
          totalCostUsd: "0.004200",
          softWarningUsd: "2.00",
          softWarningTriggered: false,
          lastCallOutcome: "ok",
          lastCallAt: "2026-12-12T08:00:00Z",
          recentCalls: [],
        });
      }

      if (url.includes("/api/extraction-reviews") && method === "GET") {
        return jsonResponse([]);
      }

      if (url.endsWith("/api/documents") && method === "GET") {
        return jsonResponse([
          {
            id: 40,
            docType: "sbi_card",
            selectedDocType: "axis_card",
            detectedDocType: "sbi_card",
            accountId: 10,
            selectedAccountId: 21,
            mismatchWarnings: [
              "You selected axis_card, but this file looks like sbi_card.",
            ],
            originalFilename: "sbi-pulse-nov.pdf",
            pageCount: 2,
            status: "rejected",
            rejectCode: "extraction_review_required",
            rejectDetail: "closing_balance at page 1, summary: expected 100.00, found 90.00",
            parserName: "llm_extract",
            parserVersion: "card-v3+1",
            receivedAt: "2026-12-12T08:00:00Z",
            committedAt: null,
            jobId: 9,
          },
        ]);
      }

      if (url.endsWith("/api/documents") && method === "POST") {
        if (init?.body instanceof FormData) {
          uploadedFormDocType = init.body.get("docType") as string | null;
          uploadedFormAccountId = init.body.get("accountId") as string | null;
        } else if (input instanceof Request) {
          const rawText = await input.text();
          const docTypeMatch = /name="docType"\r?\n\r?\n([^\r\n]+)/.exec(rawText);
          const accountIdMatch = /name="accountId"\r?\n\r?\n([^\r\n]+)/.exec(rawText);
          uploadedFormDocType = docTypeMatch?.[1] ?? null;
          uploadedFormAccountId = accountIdMatch?.[1] ?? null;
        }
        return jsonResponse(
          [{ fileName: "pulse.pdf", outcome: "queued", documentId: 40, jobId: 9 }],
          202,
        );
      }

      if (url.endsWith("/api/documents/40/diagnostics") && method === "GET") {
        return jsonResponse({
          documentId: 40,
          docType: "sbi_card",
          status: "rejected",
          rejectCode: "extraction_review_required",
          rejectDetail: "closing_balance at page 1, summary: expected 100.00, found 90.00",
          extractionReviewId: 77,
          failedCheck: "closing_balance",
          failedDetail: "closing_balance at page 1, summary: expected 100.00, found 90.00",
          extractedJson: '{"openingBalance":"0.00","closingBalance":"90.00"}',
          sourcePages: [
            { pageNumber: 1, lines: ["SBI Card Statement", "Total Outstanding: 100.00"] },
          ],
        });
      }

      if (url.endsWith("/api/documents/40/retry") && method === "POST") {
        const bodyText =
          typeof init?.body === "string"
            ? init.body
            : input instanceof Request
              ? await input.text()
              : "{}";
        retryBody = JSON.parse(bodyText) as Record<string, unknown>;
        return jsonResponse({ jobId: 12 }, 202);
      }

      if (url.includes("/api/jobs/") && method === "GET") {
        return jsonResponse({
          id: 12,
          kind: "llm_extract",
          subjectId: 40,
          status: "done",
          attempts: 1,
          errorCode: null,
          errorDetail: null,
          startedAt: "2026-12-12T08:05:00Z",
          finishedAt: "2026-12-12T08:05:02Z",
        });
      }

      throw new Error(`Unexpected request: ${method} ${url}`);
    });

    vi.stubGlobal("fetch", fetchMock);

    const { container } = render(
      <QueryClientProvider client={createAppQueryClient()}>
        <MemoryRouter>
          <ImportPage />
        </MemoryRouter>
      </QueryClientProvider>,
    );

    expect(await screen.findByText(/3 calls · \$0\.004200 USD this month/)).toBeInTheDocument();

    // Deposit FD is hidden by default until Show all accounts is clicked.
    const accountSelect = screen.getByLabelText("Account / card") as HTMLSelectElement;
    expect(accountSelect.value).toBe("");
    expect(Array.from(accountSelect.options).map((o) => o.text)).not.toContain("Auto-detect");
    expect(screen.getByRole("button", { name: "Choose files" })).toBeDisabled();
    expect(Array.from(accountSelect.options).map((o) => o.text)).not.toContain("SBI FD");
    fireEvent.click(screen.getByRole("button", { name: "Show all accounts" }));
    expect(Array.from(accountSelect.options).map((o) => o.text)).toContain("SBI FD");

    // Pick hints and drop/upload a file.
    fireEvent.change(screen.getByLabelText("This is a… (optional)"), {
      target: { value: "sbi_card" },
    });
    fireEvent.change(accountSelect, { target: { value: "10" } });
    expect(screen.getByRole("button", { name: "Choose files" })).not.toBeDisabled();

    const fileInput = container.querySelector('input[type="file"]') as HTMLInputElement;
    const file = new File(["%PDF-1.4"], "pulse.pdf", { type: "application/pdf" });
    fireEvent.change(fileInput, { target: { files: [file] } });

    await waitFor(() => {
      expect(uploadedFormDocType).toBe("sbi_card");
      expect(uploadedFormAccountId).toBe("10");
    });

    // Open rejected doc Details: sees mismatch warning, pages sent, formatted JSON tree, and retries cleanly.
    fireEvent.click(screen.getByRole("button", { name: "Details" }));
    expect(
      await screen.findByText("You selected axis_card, but this file looks like sbi_card."),
    ).toBeInTheDocument();
    expect(await screen.findByText(/Total Outstanding: 100\.00/)).toBeInTheDocument();
    expect(await screen.findByLabelText("Formatted JSON tree view")).toBeInTheDocument();

    fireEvent.change(screen.getByLabelText("Statement type for retry"), {
      target: { value: "sbi_card" },
    });
    fireEvent.change(screen.getByLabelText("Account / card for retry"), {
      target: { value: "10" },
    });
    fireEvent.click(screen.getByRole("button", { name: "Retry parse" }));

    await waitFor(() => {
      expect(retryBody).toEqual({ docType: "sbi_card", accountId: 10 });
    });
  });

  it("blocks dropping files before picking an account and supports multi-account or non-account uploads", async () => {
    let uploadCalls = 0;
    let lastFormAccountId: string | null = null;
    let lastFormDocType: string | null = null;

    vi.stubGlobal(
      "fetch",
      vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
        const url = typeof input === "string" ? input : input instanceof Request ? input.url : String(input);
        const method = (init?.method ?? (input instanceof Request ? input.method : "GET")).toUpperCase();

        if (url.includes("/api/accounts") && method === "GET") {
          return jsonResponse([
            {
              id: 10,
              kind: "savings",
              name: "SBI Savings",
              institution: "sbi",
              maskedIdentifier: "5951",
              currency: "INR",
              openingDate: "2026-04-01",
              openingBalance: "1000.00",
              balance: "1000.00",
              balanceAsOf: "2026-10-31",
              coveredTo: "2026-10-31",
              isSpendingAccount: true,
              statementDueDay: null,
              archived: false,
              canDelete: true,
            },
          ]);
        }

        if (url.endsWith("/api/documents") && method === "GET") {
          return jsonResponse([]);
        }

        if (url.includes("/api/llm/usage") || url.includes("/api/extraction-reviews")) {
          return jsonResponse(url.includes("usage") ? {
            month: "2026-12",
            model: "gpt-4o-mini",
            openAiKeyConfigured: true,
            callCount: 0,
            inputTokens: 0,
            outputTokens: 0,
            totalCostUsd: "0.000000",
            softWarningUsd: "2.00",
            softWarningTriggered: false,
            lastCallOutcome: null,
            lastCallAt: null,
            recentCalls: [],
          } : []);
        }

        if (url.endsWith("/api/documents") && method === "POST") {
          uploadCalls += 1;
          if (init?.body instanceof FormData) {
            lastFormDocType = init.body.get("docType") as string | null;
            lastFormAccountId = init.body.get("accountId") as string | null;
          } else if (input instanceof Request) {
            const rawText = await input.text();
            const docTypeMatch = /name="docType"\r?\n\r?\n([^\r\n]+)/.exec(rawText);
            const accountIdMatch = /name="accountId"\r?\n\r?\n([^\r\n]+)/.exec(rawText);
            lastFormDocType = docTypeMatch?.[1] ?? null;
            lastFormAccountId = accountIdMatch?.[1] ?? null;
          }
          return jsonResponse(
            [{ fileName: "multi.pdf", outcome: "queued", documentId: 99, jobId: 99 }],
            202,
          );
        }

        if (url.endsWith("/api/jobs/99")) {
          return jsonResponse({
            id: 99,
            kind: "parse_document",
            subjectId: 99,
            status: "done",
            attempts: 1,
            errorCode: null,
            errorDetail: null,
            startedAt: "2026-12-10T10:00:00Z",
            finishedAt: "2026-12-10T10:00:01Z",
          });
        }

        throw new Error(`Unexpected request: ${method} ${url}`);
      }),
    );

    const { container } = render(
      <QueryClientProvider client={createAppQueryClient()}>
        <MemoryRouter>
          <ImportPage />
        </MemoryRouter>
      </QueryClientProvider>,
    );

    const accountSelect = await screen.findByLabelText("Account / card") as HTMLSelectElement;
    expect(screen.getByRole("button", { name: "Choose files" })).toBeDisabled();

    // Dropping without choosing an account shows an alert and does NOT upload.
    const dropZone = screen.getByLabelText("Statement drop zone");
    const file = new File(["%PDF-1.4"], "sbi-multi.pdf", { type: "application/pdf" });
    fireEvent.drop(dropZone, { dataTransfer: { files: [file] } });

    expect(await screen.findByRole("alert")).toHaveTextContent(
      /Choose an account before uploading/,
    );
    expect(uploadCalls).toBe(0);

    // Selecting "Multiple accounts / not tied to one account" clears the error and allows upload without accountId.
    fireEvent.change(accountSelect, { target: { value: "multi" } });
    expect(screen.getByRole("button", { name: "Choose files" })).not.toBeDisabled();
    const fileInput = container.querySelector('input[type="file"]') as HTMLInputElement;
    fireEvent.change(fileInput, { target: { files: [file] } });

    await waitFor(() => {
      expect(uploadCalls).toBe(1);
    });
    expect(lastFormAccountId).toBeNull();

    // Selecting a single-account-only type resets "multi" and blocks upload until an account is picked;
    // selecting a non-account type like payslip enables upload automatically.
    fireEvent.change(screen.getByLabelText("This is a… (optional)"), {
      target: { value: "axis_card" },
    });
    expect(accountSelect.value).toBe("");
    expect(screen.getByRole("button", { name: "Choose files" })).toBeDisabled();

    fireEvent.change(screen.getByLabelText("This is a… (optional)"), {
      target: { value: "payslip" },
    });
    expect(screen.getByRole("button", { name: "Choose files" })).not.toBeDisabled();
    fireEvent.change(fileInput, { target: { files: [new File(["%PDF"], "pay.pdf", { type: "application/pdf" })] } });
    await waitFor(() => {
      expect(uploadCalls).toBe(2);
    });
    expect(lastFormDocType).toBe("payslip");
    expect(lastFormAccountId).toBeNull();
  });

  it("prompts for usdInrRate on INDmoney holdings commits and sends it in commitImport", async () => {
    let committedPayload: { accountId?: number; usdInrRate?: string | null } | null = null;

    vi.stubGlobal(
      "fetch",
      vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
        const url =
          typeof input === "string" ? input : input instanceof Request ? input.url : String(input);
        const method = (init?.method ?? (input instanceof Request ? input.method : "GET")).toUpperCase();

        if (url.includes("/api/accounts") && method === "GET") {
          return jsonResponse([
            {
              id: 21,
              kind: "us_broker",
              name: "INDmoney US",
              institution: "indmoney",
              maskedIdentifier: null,
              currency: "USD",
              openingDate: "2026-04-01",
              openingBalance: "0.00",
              balance: "0.00",
              balanceAsOf: null,
              coveredTo: null,
              isSpendingAccount: false,
              statementDueDay: null,
              archived: false,
            },
          ]);
        }

        if (url.includes("/api/llm/usage") && method === "GET") {
          return jsonResponse({
            month: "2026-12",
            model: "gpt-4o-mini",
            openAiKeyConfigured: false,
            callCount: 0,
            inputTokens: 0,
            outputTokens: 0,
            totalCostUsd: "0.000000",
            softWarningUsd: "2.00",
            softWarningTriggered: false,
            lastCallOutcome: null,
            lastCallAt: null,
            recentCalls: [],
          });
        }

        if (url.includes("/api/extraction-reviews") && method === "GET") {
          return jsonResponse([]);
        }

        if (url.endsWith("/api/documents") && method === "GET") {
          return jsonResponse([
            {
              id: 77,
              docType: "indmoney_holdings",
              accountId: 21,
              originalFilename: "holdings.xlsx",
              pageCount: 1,
              status: "parsed",
              rejectCode: null,
              rejectDetail: null,
              parserName: "indmoney_holdings",
              parserVersion: "1.0.0",
              selectedDocType: null,
              detectedDocType: "indmoney_holdings",
              selectedAccountId: null,
              mismatchWarnings: [],
              receivedAt: "2026-12-16T10:00:00Z",
              committedAt: null,
              jobId: 77,
            },
          ]);
        }

        if (url.includes("/api/documents/77/preview") && method === "GET") {
          return jsonResponse({
            documentId: 77,
            sectionIndex: 0,
            docType: "indmoney_holdings",
            accountId: 21,
            candidateAccountIds: [21],
            periodStart: "2026-12-16",
            periodEnd: "2026-12-16",
            openingBalance: "0.00",
            closingBalance: "100.05",
            totalLines: 1,
            newLines: 1,
            existingLines: 0,
            possibleDuplicates: [],
            lines: [
              {
                postingDate: "2026-12-16",
                amount: "100.05",
                direction: "C",
                reference: "AAPL",
                description: "AAPL — Apple Inc (1.0005 units @ $100)",
                runningBalance: "100.00",
                page: 1,
                rowOnPage: 7,
              },
            ],
            checks: [
              { name: "running_balance", passed: true },
              { name: "opening_closing", passed: true },
            ],
            roundingAdjustments: [],
            overlapsClosedMonth: null,
            mismatchWarnings: [],
            committed: false,
            sections: [],
          });
        }

        if (url.endsWith("/api/documents/77/commit") && method === "POST") {
          const bodyText =
            typeof init?.body === "string" ? init.body : await (input as Request).text();
          committedPayload = JSON.parse(bodyText) as {
            accountId?: number;
            usdInrRate?: string | null;
          };
          return jsonResponse({
            documentId: 77,
            status: "committed",
            linesAdded: 1,
            linesAlreadyPresent: 0,
            linesRemoved: 0,
            reopenedMonths: [],
          });
        }

        throw new Error(`Unexpected request: ${method} ${url}`);
      }),
    );

    render(
      <QueryClientProvider client={createAppQueryClient()}>
        <MemoryRouter>
          <ImportPage />
        </MemoryRouter>
      </QueryClientProvider>,
    );

    fireEvent.click(await screen.findByRole("button", { name: "Preview" }));

    const rateInput = await screen.findByLabelText("USD → INR rate (required)");
    const commitBtn = screen.getByRole("button", { name: "Commit import" });
    expect(commitBtn).toBeDisabled();

    fireEvent.change(rateInput, { target: { value: "0" } });
    expect(await screen.findByRole("alert")).toHaveTextContent(/positive USD to INR rate/i);
    expect(commitBtn).toBeDisabled();

    fireEvent.change(rateInput, { target: { value: "86.50" } });
    expect(commitBtn).toBeEnabled();
    fireEvent.click(commitBtn);

    await waitFor(() => {
      expect(committedPayload).not.toBeNull();
    });
    expect(committedPayload!.accountId).toBe(21);
    expect(committedPayload!.usdInrRate).toBe("86.50");
  });

  it("shows Confirm holdings & stage for INDmoney wallet reconciliation gaps and sends acceptReconciliationGap", async () => {
    let updateBody: { extractedJson?: string; acceptReconciliationGap?: boolean } | null = null;

    vi.stubGlobal(
      "fetch",
      vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
        const url =
          typeof input === "string" ? input : input instanceof Request ? input.url : String(input);
        const method = (init?.method ?? (input instanceof Request ? input.method : "GET")).toUpperCase();

        if (url.includes("/api/accounts") && method === "GET") {
          return jsonResponse([]);
        }
        if (url.includes("/api/llm/usage") && method === "GET") {
          return jsonResponse({
            month: "2026-12",
            model: "gpt-4o-mini",
            openAiKeyConfigured: false,
            callCount: 0,
            inputTokens: 0,
            outputTokens: 0,
            totalCostUsd: "0.000000",
            softWarningUsd: "2.00",
            softWarningTriggered: false,
            lastCallOutcome: null,
            lastCallAt: null,
            recentCalls: [],
          });
        }
        if (url.endsWith("/api/documents") && method === "GET") {
          return jsonResponse([]);
        }
        if (url.includes("/api/extraction-reviews") && method === "GET") {
          return jsonResponse([
            {
              id: 88,
              documentId: 91,
              docType: "indmoney_holdings",
              llmCallId: null,
              state: "open",
              failedCheck: "holdings_wallet_reconciliation",
              failedDetail: "holdings_wallet_reconciliation at ticker AAPL: expected 0.00, found 100.00",
              extractedJson: JSON.stringify({
                asOfDate: "2026-12-16",
                accountNumber: "99001122",
                rows: [
                  {
                    rowNumber: 7,
                    symbol: "AAPL",
                    name: "Apple Inc",
                    quantity: 1,
                    costPriceUsd: 100,
                    investedUsd: 100,
                    marketPriceUsd: 100,
                    marketValueUsd: 100,
                    unrealizedReturnsUsd: 0,
                    broker: "INDMONEY GLOBAL",
                  },
                ],
              }),
              sourcePages: [],
              createdAt: "2026-12-16T10:00:00Z",
              updatedAt: "2026-12-16T10:00:00Z",
            },
          ]);
        }
        if (url.endsWith("/api/extraction-reviews/88") && method === "PUT") {
          const bodyText =
            typeof init?.body === "string" ? init.body : await (input as Request).text();
          updateBody = JSON.parse(bodyText) as {
            extractedJson?: string;
            acceptReconciliationGap?: boolean;
          };
          return jsonResponse({
            id: 88,
            documentId: 91,
            docType: "indmoney_holdings",
            llmCallId: null,
            state: "fixed",
            failedCheck: null,
            failedDetail: null,
            extractedJson: updateBody.extractedJson ?? "{}",
            sourcePages: [],
            createdAt: "2026-12-16T10:00:00Z",
            updatedAt: "2026-12-16T10:01:00Z",
          });
        }

        throw new Error(`Unexpected request: ${method} ${url}`);
      }),
    );

    render(
      <QueryClientProvider client={createAppQueryClient()}>
        <MemoryRouter>
          <ImportPage />
        </MemoryRouter>
      </QueryClientProvider>,
    );

    const confirmBtn = await screen.findByRole("button", { name: "Confirm holdings & stage" });
    fireEvent.click(confirmBtn);

    await waitFor(() => {
      expect(updateBody).not.toBeNull();
    });
    expect(updateBody!.acceptReconciliationGap).toBe(true);
    expect(
      await screen.findByText(/Document #91 passed checks and is now staged for Preview & Commit/i),
    ).toBeInTheDocument();
  });
});
