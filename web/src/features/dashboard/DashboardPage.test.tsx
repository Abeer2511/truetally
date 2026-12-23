import { QueryClientProvider } from "@tanstack/react-query";
import { fireEvent, render, screen } from "@testing-library/react";
import { MemoryRouter } from "react-router";
import { describe, expect, it, vi } from "vitest";
import { createAppQueryClient } from "@/app/App";
import { LedgerFilterProvider } from "@/app/LedgerFilterContext";
import { MonthProvider } from "@/app/MonthContext";
import { DashboardPage } from "./DashboardPage";

function jsonResponse(body: unknown, status = 200): Response {
  return new Response(JSON.stringify(body), {
    status,
    headers: { "Content-Type": "application/json" },
  });
}

describe("DashboardPage", () => {
  it("renders headline net cashflow, interactive visx chart, review queue, open loans, and recent entries", async () => {
    const fetchMock = vi.fn(async (input: RequestInfo | URL) => {
      const url = typeof input === "string" ? input : input instanceof Request ? input.url : String(input);

      if (url.includes("/api/analytics/spending/trend")) {
        return jsonResponse([
          { month: "2026-11", isPartial: false, need: "20000.00", want: "10000.00", savings: "15000.00", unclassified: "0.00" },
          { month: "2026-12", isPartial: true, need: "12000.00", want: "8000.00", savings: "5000.00", unclassified: "2000.00" },
        ]);
      }

      if (url.includes("/api/analytics/spending")) {
        return jsonResponse({
          month: "2026-12",
          monthState: "open",
          isPartial: true,
          asOf: "2026-12-20",
          total: "20000.00",
          incomeBase: "65000.00",
          byBucket: { need: "12000.00", want: "8000.00", savings: "5000.00", unclassified: "2000.00" },
          byCategory: [],
          unlabelled: { amount: "2000.00", share: 0.1, count: 2 },
          cashShare: 0.05,
        });
      }

      if (url.includes("/api/accounts")) {
        return jsonResponse([
          {
            id: 9,
            name: "Rohan",
            kind: "money_lent",
            institution: "Personal",
            maskedIdentifier: null,
            currency: "INR",
            openingDate: "2026-10-01",
            openingBalance: "0.00",
            balance: "4500.00",
            loanGroup: "Friend loan",
            archived: false,
            canDelete: false,
            isSpendingAccount: false,
            maturityDate: null,
            matured: false,
            readyToArchive: false,
          },
        ]);
      }

      if (url.includes("/api/transfers")) {
        return jsonResponse([{ id: 1 }]);
      }

      if (url.includes("/api/extraction-reviews")) {
        return jsonResponse([{ id: 2 }]);
      }

      if (url.endsWith("/api/months")) {
        return jsonResponse([{ yearMonth: "2026-12", state: "open" }]);
      }

      if (url.includes("/api/entries")) {
        return jsonResponse({
          items: [
            {
              id: 101,
              entryDate: "2026-12-19",
              kind: "spend",
              origin: "derived",
              description: "Grocery market",
              source: { accountId: 1, lineKey: "k1" },
              documentId: 3,
              reversesEntryId: null,
              postings: [
                { accountId: 1, categoryId: null, amount: "-1250.00", bucket: null },
                { accountId: null, categoryId: 12, amount: "1250.00", bucket: "need" },
              ],
            },
          ],
          nextCursor: null,
        });
      }

      throw new Error(`Unexpected URL: ${url}`);
    });

    vi.stubGlobal("fetch", fetchMock);

    render(
      <QueryClientProvider client={createAppQueryClient()}>
        <LedgerFilterProvider>
          <MemoryRouter>
            <MonthProvider initialMonth="2026-12">
              <DashboardPage />
            </MonthProvider>
          </MemoryRouter>
        </LedgerFilterProvider>
      </QueryClientProvider>,
    );

    // Net cashflow = 65000.00 - 20000.00 = ₹45,000.00 (loans strictly excluded)
    expect(await screen.findByText("₹45,000.00")).toBeInTheDocument();
    expect(screen.getByText("Transfers and loans excluded")).toBeInTheDocument();
    expect(screen.getByText(/Unlabelled ₹2,000\.00 \(10%\)/)).toBeInTheDocument();
    expect(screen.getByText("Rohan")).toBeInTheDocument();
    expect(screen.getAllByText("₹4,500.00").length).toBeGreaterThanOrEqual(2);
    expect(screen.getByText("Grocery market")).toBeInTheDocument();
    expect(screen.getByText("-₹1,250.00")).toBeInTheDocument();
    expect(screen.getByText("Unlabelled outflows")).toBeInTheDocument();
    expect(screen.getByText("Pending transfers")).toBeInTheDocument();
    expect(screen.getByText("Extraction reviews")).toBeInTheDocument();

    // Keyboard focus switches inspected month in the readout
    const novBar = screen.getByRole("button", { name: /November 2026/ });
    fireEvent.focus(novBar);
    expect(screen.getByText("Need ₹20,000")).toBeInTheDocument();
  });

  it("shows the static mascot in the all-caught-up review queue state", async () => {
    const fetchMock = vi.fn(async (input: RequestInfo | URL) => {
      const url = typeof input === "string" ? input : input instanceof Request ? input.url : String(input);

      if (url.includes("/api/analytics/spending/trend")) {
        return jsonResponse([]);
      }
      if (url.includes("/api/analytics/spending")) {
        return jsonResponse({
          month: "2026-12",
          monthState: "closed",
          isPartial: false,
          asOf: "2026-12-31",
          total: "10000.00",
          incomeBase: "50000.00",
          byBucket: { need: "10000.00", want: "0.00", savings: "0.00", unclassified: "0.00" },
          byCategory: [],
          unlabelled: { amount: "0.00", share: 0, count: 0 },
          cashShare: 0,
        });
      }
      if (url.includes("/api/entries")) {
        return jsonResponse({ items: [], nextCursor: null });
      }
      if (url.endsWith("/api/months")) {
        return jsonResponse([{ yearMonth: "2026-12", state: "closed" }]);
      }
      return jsonResponse([]);
    });

    vi.stubGlobal("fetch", fetchMock);

    render(
      <QueryClientProvider client={createAppQueryClient()}>
        <LedgerFilterProvider>
          <MemoryRouter>
            <MonthProvider initialMonth="2026-12">
              <DashboardPage />
            </MonthProvider>
          </MemoryRouter>
        </LedgerFilterProvider>
      </QueryClientProvider>,
    );

    expect(await screen.findByText("All caught up")).toBeInTheDocument();
    expect(document.querySelectorAll("img[src='/truetally-mascot.jpg']").length).toBeGreaterThanOrEqual(1);
  });
});
