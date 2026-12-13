import { QueryClientProvider } from "@tanstack/react-query";
import { fireEvent, render, screen, waitFor } from "@testing-library/react";
import { MemoryRouter, Route, Routes } from "react-router";
import { describe, expect, it, vi } from "vitest";
import { createAppQueryClient } from "@/app/App";
import { LedgerFilterProvider } from "@/app/LedgerFilterContext";
import { MonthProvider } from "@/app/MonthContext";
import { ReviewPage } from "@/features/review/ReviewPage";
import { SpendingPage } from "./SpendingPage";

function jsonResponse(body: unknown, status = 200): Response {
  return new Response(JSON.stringify(body), {
    status,
    headers: { "Content-Type": "application/json" },
  });
}

describe("SpendingPage", () => {
  it("renders always-visible unlabelled share, as-of date, partial badge, and visx trend chart", async () => {
    const fetchMock = vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
      const url = typeof input === "string" ? input : input instanceof Request ? input.url : String(input);
      const method = (init?.method ?? (input instanceof Request ? input.method : "GET")).toUpperCase();

      if (url.includes("/api/analytics/spending/trend") && method === "GET") {
        return jsonResponse([
          {
            month: "2026-09",
            isPartial: false,
            need: "8000.00",
            want: "2000.00",
            savings: "5000.00",
            unclassified: "0.00",
          },
          {
            month: "2026-10",
            isPartial: true,
            need: "11000.00",
            want: "6000.00",
            savings: "5000.00",
            unclassified: "4000.00",
          },
        ]);
      }

      if (url.includes("/api/analytics/spending?month=2026-10") && method === "GET") {
        return jsonResponse({
          month: "2026-10",
          monthState: "open",
          isPartial: true,
          asOf: "2026-10-15",
          total: "21000.00",
          incomeBase: "50000.00",
          byBucket: {
            need: "11000.00",
            want: "6000.00",
            savings: "5000.00",
            unclassified: "4000.00",
          },
          byCategory: [
            { categoryId: 10, name: "Rent", bucket: "need", amount: "11000.00", count: 1 },
            { categoryId: 30, name: "Cash, not itemised", bucket: "want", amount: "2000.00", count: 1 },
          ],
          unlabelled: {
            amount: "4000.00",
            share: 0.1905,
            count: 1,
          },
          cashShare: 0.0952,
        });
      }

      throw new Error(`Unexpected request: ${method} ${url}`);
    });

    vi.stubGlobal("fetch", fetchMock);

    render(
      <QueryClientProvider client={createAppQueryClient()}>
        <MemoryRouter>
          <MonthProvider initialMonth="2026-10">
            <SpendingPage />
          </MonthProvider>
        </MemoryRouter>
      </QueryClientProvider>,
    );

    expect(await screen.findByText("Partial month")).toBeInTheDocument();
    expect(screen.getAllByText(/Unlabelled ₹4,000\.00 \(19%\)/).length).toBeGreaterThanOrEqual(1);
    expect(screen.getAllByText(/As of 15 Oct 2026/).length).toBeGreaterThanOrEqual(1);
    expect(screen.getByRole("img", { name: "Six month spending trend chart" })).toBeInTheDocument();
    expect(screen.getByText("Cash, not itemised")).toBeInTheDocument();
  });

  it("supports multi-month presets inside the dashboard and fetches aggregate spending", async () => {
    const fetchMock = vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
      const url = typeof input === "string" ? input : input instanceof Request ? input.url : String(input);
      const method = (init?.method ?? (input instanceof Request ? input.method : "GET")).toUpperCase();

      if (url.includes("/api/analytics/spending/trend") && method === "GET") {
        return jsonResponse([]);
      }

      if (url.includes("/api/analytics/spending/aggregate") && method === "GET") {
        return jsonResponse({
          months: ["2026-10", "2026-11", "2026-12"],
          isPartial: false,
          asOf: "2026-12-31",
          total: "45000.00",
          incomeBase: "120000.00",
          byBucket: { need: "30000.00", want: "15000.00", savings: "10000.00", unclassified: "0.00" },
          byCategory: [
            { categoryId: 10, name: "Rent", bucket: "need", amount: "30000.00", count: 3 },
          ],
          unlabelled: { amount: "0.00", share: 0, count: 0 },
          cashShare: 0,
        });
      }

      if (url.includes("/api/analytics/spending?month=") && method === "GET") {
        return jsonResponse({
          month: "2026-12",
          monthState: "open",
          isPartial: false,
          asOf: "2026-12-31",
          total: "15000.00",
          incomeBase: "40000.00",
          byBucket: { need: "10000.00", want: "5000.00", savings: "0.00", unclassified: "0.00" },
          byCategory: [],
          unlabelled: { amount: "0.00", share: 0, count: 0 },
          cashShare: 0,
        });
      }

      throw new Error(`Unexpected request: ${method} ${url}`);
    });

    vi.stubGlobal("fetch", fetchMock);

    render(
      <QueryClientProvider client={createAppQueryClient()}>
        <MemoryRouter>
          <MonthProvider initialMonth="2026-12">
            <SpendingPage />
          </MonthProvider>
        </MemoryRouter>
      </QueryClientProvider>,
    );

    expect(await screen.findByText("₹15,000.00")).toBeInTheDocument();

    fireEvent.click(screen.getByRole("button", { name: "Selected month" }));
    fireEvent.click(screen.getByRole("button", { name: "Last 3 months" }));

    expect(await screen.findByText("₹45,000.00")).toBeInTheDocument();
    expect(screen.getByText("3 months combined")).toBeInTheDocument();
  });

  it("navigates from Review lines / Unlabelled chip to Review All lines filtered to the selected period dates", async () => {
    const requestedLineUrls: string[] = [];

    const fetchMock = vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
      const url = typeof input === "string" ? input : input instanceof Request ? input.url : String(input);
      const method = (init?.method ?? (input instanceof Request ? input.method : "GET")).toUpperCase();

      if (url.includes("/api/analytics/spending/trend") && method === "GET") {
        return jsonResponse([]);
      }

      if (url.includes("/api/analytics/spending/aggregate") && method === "GET") {
        return jsonResponse({
          months: ["2026-10", "2026-11", "2026-12"],
          isPartial: false,
          asOf: "2026-12-31",
          total: "45000.00",
          incomeBase: "120000.00",
          byBucket: { need: "30000.00", want: "10000.00", savings: "0.00", unclassified: "5000.00" },
          byCategory: [],
          unlabelled: { amount: "5000.00", share: 0.1111, count: 2 },
          cashShare: 0,
        });
      }

      if (url.includes("/api/analytics/spending?month=") && method === "GET") {
        return jsonResponse({
          month: "2026-12",
          monthState: "open",
          isPartial: false,
          asOf: "2026-12-31",
          total: "20000.00",
          incomeBase: "50000.00",
          byBucket: { need: "12000.00", want: "5000.00", savings: "0.00", unclassified: "3000.00" },
          byCategory: [],
          unlabelled: { amount: "3000.00", share: 0.15, count: 1 },
          cashShare: 0,
        });
      }

      if (
        (url.includes("/api/review/unknown-payees")
          || url.endsWith("/api/counterparties")
          || url.endsWith("/api/counterparty-rules")
          || url.includes("/api/categories")
          || url.includes("/api/accounts"))
        && method === "GET"
      ) {
        return jsonResponse([]);
      }

      if (url.includes("/api/lines") && method === "GET") {
        requestedLineUrls.push(url);
        return jsonResponse({ items: [], nextCursor: null });
      }

      throw new Error(`Unexpected request: ${method} ${url}`);
    });

    vi.stubGlobal("fetch", fetchMock);

    render(
      <QueryClientProvider client={createAppQueryClient()}>
        <LedgerFilterProvider>
          <MemoryRouter initialEntries={["/"]}>
            <MonthProvider initialMonth="2026-12">
              <Routes>
                <Route path="/" element={<SpendingPage />} />
                <Route path="/review" element={<ReviewPage />} />
              </Routes>
            </MonthProvider>
          </MemoryRouter>
        </LedgerFilterProvider>
      </QueryClientProvider>,
    );

    expect(await screen.findByText("₹20,000.00")).toBeInTheDocument();

    // Switch to Last 3 months (Oct–Dec 2026) then click "Review lines".
    fireEvent.click(screen.getByRole("button", { name: "Selected month" }));
    fireEvent.click(screen.getByRole("button", { name: "Last 3 months" }));
    expect(await screen.findByText("₹45,000.00")).toBeInTheDocument();

    fireEvent.click(screen.getByRole("link", { name: "Review lines" }));

    expect(await screen.findByLabelText("Filter statement lines")).toBeInTheDocument();
    expect((screen.getByLabelText("Label state") as HTMLSelectElement).value).toBe("unlabelled");
    expect((screen.getByLabelText("From date") as HTMLInputElement).value).toBe("2026-10-01");
    expect((screen.getByLabelText("To date") as HTMLInputElement).value).toBe("2026-12-31");

    await waitFor(() => {
      const lastLineUrl = requestedLineUrls[requestedLineUrls.length - 1] ?? "";
      expect(lastLineUrl).toContain("from=2026-10-01");
      expect(lastLineUrl).toContain("to=2026-12-31");
      expect(lastLineUrl).toContain("labelState=unlabelled");
    });
  });
});
