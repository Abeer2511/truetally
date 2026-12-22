import { QueryClient, QueryClientProvider } from "@tanstack/react-query";
import { fireEvent, render, screen, waitFor } from "@testing-library/react";
import { MemoryRouter } from "react-router";
import { beforeEach, describe, expect, it, vi } from "vitest";
import { NetWorthPage } from "./NetWorthPage";

function jsonResponse(body: unknown, status = 200): Response {
  return new Response(JSON.stringify(body), {
    status,
    headers: { "Content-Type": "application/json" },
  });
}

function renderNetWorth() {
  const client = new QueryClient({
    defaultOptions: { queries: { retry: false } },
  });
  return render(
    <QueryClientProvider client={client}>
      <MemoryRouter>
        <NetWorthPage />
      </MemoryRouter>
    </QueryClientProvider>,
  );
}

describe("NetWorthPage", () => {
  beforeEach(() => {
    vi.restoreAllMocks();
  });

  it("renders summary totals, assets, liabilities, snapshots, and supports as-of date filtering", async () => {
    const requestedUrls: string[] = [];

    const fetchMock = vi.fn(async (input: RequestInfo | URL) => {
      const url = typeof input === "string" ? input : input instanceof Request ? input.url : String(input);
      requestedUrls.push(url);

      if (url.includes("/api/net-worth")) {
        const isNov = url.includes("asOf=2026-11-30");
        return jsonResponse({
          asOf: isNov ? "2026-11-30" : "2026-12-20",
          totalAssetsInr: isNov ? "200000.00" : "410000.00",
          totalLiabilitiesInr: isNov ? "0.00" : "12500.00",
          netWorthInr: isNov ? "200000.00" : "397500.00",
          totalCostInr: "120000.00",
          unrealisedGainInr: "15000.00",
          accounts: isNov
            ? [
                {
                  accountId: 1,
                  accountName: "SBI Savings",
                  accountKind: "savings",
                  institution: "sbi",
                  valueInr: "200000.00",
                  costInr: null,
                  unrealisedGainInr: null,
                  asOf: "2026-11-30",
                  ageDays: 0,
                  source: "ledger",
                },
              ]
            : [
                {
                  accountId: 1,
                  accountName: "SBI Savings",
                  accountKind: "savings",
                  institution: "sbi",
                  valueInr: "275000.00",
                  costInr: null,
                  unrealisedGainInr: null,
                  asOf: "2026-12-19",
                  ageDays: 1,
                  source: "ledger",
                },
                {
                  accountId: 2,
                  accountName: "CDSL Demat",
                  accountKind: "investment",
                  institution: "cdsl",
                  valueInr: "135000.00",
                  costInr: "120000.00",
                  unrealisedGainInr: "15000.00",
                  asOf: "2026-10-01",
                  ageDays: 80,
                  source: "statement",
                },
                {
                  accountId: 3,
                  accountName: "Axis Card",
                  accountKind: "credit_card",
                  institution: "axis",
                  valueInr: "-12500.00",
                  costInr: null,
                  unrealisedGainInr: null,
                  asOf: "2026-12-15",
                  ageDays: 5,
                  source: "ledger",
                },
              ],
          snapshots: isNov
            ? []
            : [
                {
                  id: 10,
                  accountId: 2,
                  instrumentId: 5,
                  instrumentName: "Nifty 50 Index Direct",
                  instrumentKind: "mf",
                  isin: "INF000000001",
                  symbol: "120503",
                  asOf: "2026-10-01",
                  units: "1000",
                  price: "135",
                  value: "135000",
                  currency: "INR",
                  valueInr: "135000.00",
                  fxRate: null,
                  fxSource: null,
                  costInr: "120000.00",
                  unrealisedGainInr: "15000.00",
                  origin: "statement",
                  documentId: 7,
                  ageDays: 80,
                },
              ],
          fixedDepositsCount: 2,
          insurancePoliciesCount: 1,
          loansCount: 1,
        });
      }

      throw new Error(`Unexpected request: ${url}`);
    });

    vi.stubGlobal("fetch", fetchMock);

    renderNetWorth();

    expect(await screen.findByText("₹3,97,500.00")).toBeInTheDocument();
    expect(screen.getByText("₹4,10,000.00")).toBeInTheDocument();
    expect(screen.getAllByText("₹12,500.00").length).toBeGreaterThanOrEqual(1);
    expect(screen.getAllByText("+₹15,000.00").length).toBeGreaterThanOrEqual(1);
    expect(screen.getByText(/Not counted as income/)).toBeInTheDocument();
    expect(screen.getByText("Nifty 50 Index Direct")).toBeInTheDocument();
    expect(screen.getByText("1 older than 45d")).toBeInTheDocument();
    expect(screen.getByText("Axis Card")).toBeInTheDocument();

    fireEvent.change(screen.getByLabelText("As of date"), { target: { value: "2026-11-30" } });
    fireEvent.click(screen.getByRole("button", { name: "Apply" }));

    await waitFor(() => {
      expect(requestedUrls.some((u) => u.includes("asOf=2026-11-30"))).toBe(true);
    });
    expect(await screen.findByText("No liabilities recorded as of this date.")).toBeInTheDocument();
  });

  it("shows empty guidance when no active accounts exist", async () => {
    vi.stubGlobal(
      "fetch",
      vi.fn(async () =>
        jsonResponse({
          asOf: "2026-12-20",
          totalAssetsInr: "0.00",
          totalLiabilitiesInr: "0.00",
          netWorthInr: "0.00",
          totalCostInr: "0.00",
          unrealisedGainInr: "0.00",
          accounts: [],
          snapshots: [],
          fixedDepositsCount: 0,
          insurancePoliciesCount: 0,
          loansCount: 0,
        }),
      ),
    );

    renderNetWorth();

    expect(await screen.findByText(/No active accounts yet/)).toBeInTheDocument();
  });
});
