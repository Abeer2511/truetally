import { QueryClientProvider } from "@tanstack/react-query";
import { fireEvent, render, screen } from "@testing-library/react";
import { MemoryRouter } from "react-router";
import { describe, expect, it, vi } from "vitest";
import { createAppQueryClient } from "@/app/App";
import { MonthProvider } from "@/app/MonthContext";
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
});
