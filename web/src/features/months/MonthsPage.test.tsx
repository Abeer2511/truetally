import { QueryClientProvider } from "@tanstack/react-query";
import { fireEvent, render, screen, waitFor } from "@testing-library/react";
import { MemoryRouter } from "react-router";
import { describe, expect, it, vi } from "vitest";
import { createAppQueryClient } from "@/app/App";
import { MonthProvider } from "@/app/MonthContext";
import { MonthsPage } from "./MonthsPage";

function jsonResponse(body: unknown, status = 200): Response {
  return new Response(JSON.stringify(body), {
    status,
    headers: { "Content-Type": "application/json" },
  });
}

describe("MonthsPage", () => {
  it("shows coverage gaps, exempts a dormant card, closes the month, and ends an open session", async () => {
    let cardExempt = false;
    let monthClosed = false;
    let sessionEnded = false;

    const fetchMock = vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
      const url = typeof input === "string" ? input : input instanceof Request ? input.url : String(input);
      const method = (init?.method ?? (input instanceof Request ? input.method : "GET")).toUpperCase();

      if (url.endsWith("/api/coverage") && method === "GET") {
        return jsonResponse([
          {
            accountId: 10,
            accountName: "SBI Main",
            isSpendingAccount: true,
            coveredTo: "2026-12-31",
            nextDueHint: "Import from 01 Jan 2027",
          },
          {
            accountId: 11,
            accountName: "Dormant Card",
            isSpendingAccount: true,
            coveredTo: null,
            nextDueHint: "No statement imported yet",
          },
        ]);
      }

      if (url.endsWith("/api/months") && method === "GET") {
        return jsonResponse([
          {
            yearMonth: "2026-12",
            state: monthClosed ? "closed" : "open",
            readyToClose: cardExempt,
            closedAt: monthClosed ? "2026-12-10T12:00:00Z" : null,
            reopenedAt: null,
          },
        ]);
      }

      if (url.includes("/checklist") && method === "GET") {
        return jsonResponse({
          yearMonth: "2026-12",
          accounts: [
            {
              accountId: 10,
              accountName: "SBI Main",
              coveredTo: "2026-12-31",
              status: "covered",
              gap: null,
              ledgerBalance: "15000.00",
              statementClosingBalance: "15000.00",
              balancesMatch: true,
            },
            {
              accountId: 11,
              accountName: "Dormant Card",
              coveredTo: null,
              status: cardExempt ? "exempt" : "gap",
              gap: cardExempt ? null : "No statement imported",
              ledgerBalance: "0.00",
              statementClosingBalance: null,
              balancesMatch: null,
            },
          ],
          unlabelledCount: 1,
          unlabelledAmount: "500.00",
          unlabelledShare: 0.05,
          pendingTransfers: 0,
          canClose: cardExempt,
        });
      }

      if (url.includes("/exemptions") && method === "POST") {
        cardExempt = true;
        return new Response(null, { status: 204 });
      }

      if (url.includes("/close") && method === "POST") {
        monthClosed = true;
        sessionEnded = true;
        return jsonResponse({
          yearMonth: "2026-12",
          state: "closed",
          readyToClose: true,
          closedAt: "2026-12-10T12:00:00Z",
          reopenedAt: null,
        });
      }

      if (url.endsWith("/api/import-sessions") && method === "GET") {
        return jsonResponse([
          {
            id: 3,
            startedAt: "2026-12-10T11:45:00Z",
            endedAt: sessionEnded ? "2026-12-10T12:00:00Z" : null,
            durationMinutes: sessionEnded ? 15 : null,
            targetMonth: "2026-12",
            documentsCount: 2,
          },
        ]);
      }

      throw new Error(`Unexpected request: ${method} ${url}`);
    });

    vi.stubGlobal("fetch", fetchMock);

    render(
      <QueryClientProvider client={createAppQueryClient()}>
        <MemoryRouter>
          <MonthProvider initialMonth="2026-12">
            <MonthsPage />
          </MonthProvider>
        </MemoryRouter>
      </QueryClientProvider>,
    );

    expect(await screen.findByText(/Session #3 open/)).toBeInTheDocument();
    const closeBtn = screen.getByRole("button", { name: "Close month" });
    expect(closeBtn).toBeDisabled();

    fireEvent.click(screen.getByRole("button", { name: "Exempt" }));
    await waitFor(() => {
      expect(screen.getByRole("button", { name: "Close month" })).toBeEnabled();
    });

    fireEvent.click(screen.getByRole("button", { name: "Close month" }));
    expect(await screen.findByText(/Closed December 2026/)).toBeInTheDocument();
    expect(await screen.findByText("15 min")).toBeInTheDocument();
  });
});
