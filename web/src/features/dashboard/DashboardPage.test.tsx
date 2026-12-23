import { QueryClientProvider } from "@tanstack/react-query";
import { fireEvent, render, screen, waitFor } from "@testing-library/react";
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
  it("renders instrument hero, dot matrix, interactive chart modes, metric breakdown drawers, and clickable recent entries", async () => {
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
          byCategory: [
            { categoryId: 12, name: "Groceries", bucket: "need", amount: "12000.00", count: 4 },
            { categoryId: 18, name: "Dining", bucket: "want", amount: "8000.00", count: 3 },
          ],
          unlabelled: { amount: "2000.00", share: 0.1, count: 2 },
          cashShare: 0.05,
        });
      }

      if (url.includes("/api/accounts")) {
        return jsonResponse([
          {
            id: 1,
            name: "Primary SBI",
            kind: "savings",
            institution: "sbi",
            maskedIdentifier: "5951",
            currency: "INR",
            openingDate: "2026-04-01",
            openingBalance: "0.00",
            balance: "50000.00",
            loanGroup: null,
            archived: false,
            canDelete: false,
            isSpendingAccount: true,
            maturityDate: null,
            matured: false,
            readyToArchive: false,
          },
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

      if (url.endsWith("/api/categories")) {
        return jsonResponse([
          { id: 12, name: "Groceries", kind: "expense", defaultBucket: "need", isSystem: false },
          { id: 20, name: "Salary", kind: "income", defaultBucket: "none", isSystem: false },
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
        if (url.includes("kind=income")) {
          return jsonResponse({
            items: [
              {
                id: 201,
                entryDate: "2026-12-01",
                kind: "income",
                origin: "derived",
                description: "Monthly salary",
                source: { accountId: 1, lineKey: "k-sal" },
                documentId: 3,
                reversesEntryId: null,
                postings: [
                  { id: 1, accountId: 1, categoryId: null, amount: "65000.00", bucket: "none", memo: null, originalAmount: null, originalCurrency: null, fxRate: null },
                  { id: 2, accountId: null, categoryId: 20, amount: "-65000.00", bucket: "none", memo: null, originalAmount: null, originalCurrency: null, fxRate: null },
                ],
              },
            ],
            nextCursor: null,
          });
        }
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
                { id: 10, accountId: 1, categoryId: null, amount: "-1250.00", bucket: "none", memo: null, originalAmount: null, originalCurrency: null, fxRate: null },
                { id: 11, accountId: null, categoryId: 12, amount: "1250.00", bucket: "need", memo: null, originalAmount: null, originalCurrency: null, fxRate: null },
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
    expect(screen.getByText("Allocation grid")).toBeInTheDocument();
    expect(screen.getByText("Transfers and loans excluded")).toBeInTheDocument();
    expect(screen.getByText("Rohan")).toBeInTheDocument();
    expect(screen.getByText("Grocery market")).toBeInTheDocument();

    // Switch chart studio modes
    fireEvent.click(screen.getByRole("tab", { name: "Trend" }));
    expect(screen.getByText("Spending outflow")).toBeInTheDocument();
    fireEvent.click(screen.getByRole("tab", { name: "Compare" }));
    expect(screen.getAllByText(/November 2026/).length).toBeGreaterThanOrEqual(1);

    // Click Spending hero tile -> opens Spending breakdown drawer with ranked categories
    fireEvent.click(screen.getByRole("button", { name: /Spending.*View categories/i }));
    expect(await screen.findByRole("dialog", { name: /Spending breakdown/i })).toBeInTheDocument();
    expect(screen.getByText("Groceries")).toBeInTheDocument();
    expect(screen.getByText("Dining")).toBeInTheDocument();
    fireEvent.keyDown(window, { key: "Escape" });
    await waitFor(() => {
      expect(screen.queryByRole("dialog", { name: /Spending breakdown/i })).not.toBeInTheDocument();
    });

    // Click Income hero tile -> fetches income entries drawer
    fireEvent.click(screen.getByRole("button", { name: /Income.*View income entries/i }));
    expect(await screen.findByRole("dialog", { name: /Income breakdown/i })).toBeInTheDocument();
    expect(await screen.findByText("Monthly salary")).toBeInTheDocument();
    fireEvent.keyDown(window, { key: "Escape" });
    await waitFor(() => {
      expect(screen.queryByRole("dialog", { name: /Income breakdown/i })).not.toBeInTheDocument();
    });

    // Click Recent ledger entry -> opens Entry Detail Drawer with resolved names & sum check
    fireEvent.click(screen.getByRole("button", { name: "Inspect Grocery market" }));
    const entryDialog = await screen.findByRole("dialog", { name: "Grocery market" });
    expect(entryDialog).toHaveTextContent("Primary SBI");
    expect(entryDialog).toHaveTextContent("Groceries");
    expect(entryDialog).toHaveTextContent("Balanced double-entry (net ₹0.00)");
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
