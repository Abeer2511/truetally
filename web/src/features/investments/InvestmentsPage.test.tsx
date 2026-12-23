import { QueryClientProvider } from "@tanstack/react-query";
import { fireEvent, render, screen, waitFor, within } from "@testing-library/react";
import { MemoryRouter } from "react-router";
import { describe, expect, it, vi } from "vitest";
import { createAppQueryClient } from "@/app/App";
import {
  type Account,
  type InvestmentCostAllocation,
  type InvestmentDetail,
  type InvestmentHolding,
  type InvestmentsOverview,
  type PortfolioPerformancePoint,
  type Sip,
  type StockWalletSummary,
} from "@/api/client";
import { computeDynamicHoldingsPerPage, InvestmentsPage } from "./InvestmentsPage";

function jsonResponse(body: unknown, status = 200): Response {
  return new Response(JSON.stringify(body), {
    status,
    headers: { "Content-Type": "application/json" },
  });
}

function renderInvestmentsPage() {
  const client = createAppQueryClient();
  return render(
    <QueryClientProvider client={client}>
      <MemoryRouter initialEntries={["/investments"]}>
        <InvestmentsPage />
      </MemoryRouter>
    </QueryClientProvider>,
  );
}

function makeAccount(
  overrides: Partial<Account> & Pick<Account, "id" | "name" | "kind" | "institution" | "balance">,
): Account {
  return {
    loanGroup: null,
    maskedIdentifier: null,
    currency: "INR",
    openingDate: "2026-04-01",
    openingBalance: "0.00",
    maturityDate: null,
    annualRatePercent: null,
    principalOrInstalment: null,
    maturityAmount: null,
    matured: false,
    readyToArchive: false,
    balanceAsOf: "2026-11-30",
    isSpendingAccount: overrides.kind === "savings",
    statementDueDay: null,
    coveredTo: null,
    archived: false,
    canDelete: true,
    ...overrides,
  };
}

const DEFAULT_ACCOUNTS: Account[] = [
  makeAccount({
    id: 1,
    name: "Primary Savings",
    kind: "savings",
    institution: "sbi",
    maskedIdentifier: "5951",
    balance: "90000.00",
  }),
  makeAccount({
    id: 91,
    name: "CAS Holdings",
    kind: "investment",
    institution: "cdsl",
    maskedIdentifier: "0001",
    balance: "0.00",
  }),
  makeAccount({
    id: 92,
    name: "Broker Wallet",
    kind: "investment",
    institution: "self",
    openingBalance: "100000.00",
    balance: "125000.00",
  }),
];

async function readRequest(input: RequestInfo | URL, init?: RequestInit): Promise<{
  url: string;
  method: string;
  // eslint-disable-next-line @typescript-eslint/no-explicit-any
  body: any;
}> {
  if (input instanceof Request) {
    const text = await input.clone().text();
    return {
      url: input.url,
      method: input.method.toUpperCase(),
      body: text ? JSON.parse(text) : null,
    };
  }
  const text = init?.body ? String(init.body) : "";
  return {
    url: String(input),
    method: (init?.method ?? "GET").toUpperCase(),
    body: text ? JSON.parse(text) : null,
  };
}

function makeHolding(overrides: Partial<InvestmentHolding> & Pick<InvestmentHolding, "instrumentId" | "kind" | "name" | "valueInr">): InvestmentHolding {
  return {
    symbol: null,
    isin: null,
    sector: null,
    marketCap: null,
    currency: "INR",
    accountId: 91,
    accountName: "CAS Holdings",
    asOf: "2026-11-30",
    units: "100",
    price: "100.00",
    costInr: null,
    costSource: "none",
    allocatedCostInr: null,
    unrealisedGainInr: null,
    unrealisedGainPercent: null,
    origin: "statement",
    previousAsOf: null,
    previousValueInr: null,
    valueChangeInr: null,
    priceChange: null,
    unitChange: null,
    activeSipCount: 0,
    monthlySipTotal: "0.00",
    historyCount: 1,
    ...overrides,
  };
}

describe("InvestmentsPage", () => {
  it("displays holdings, matches SIP debits, creates a new SIP, and hides SIP panels on non-fund categories", async () => {
    const sips: Sip[] = [
      {
        id: 1,
        instrumentId: 501,
        instrumentName: "Axis Bluechip Direct Plan",
        accountId: 91,
        sourceAccountId: 1,
        sourceAccountName: "Primary Savings",
        labelPattern: "ICCL MUTUAL FUND",
        amount: "5000.00",
        matchExactAmount: true,
        debitDay: 10,
        frequency: "monthly",
        active: true,
        startDate: null,
        endDate: null,
        matchedLinesCount: 1,
      },
    ];

    const holdings: InvestmentHolding[] = [
      makeHolding({
        instrumentId: 501,
        kind: "mf",
        symbol: "INF846K01DP8",
        isin: "INF846K01DP8",
        sector: "Diversified Equity",
        marketCap: "large_cap",
        name: "Axis Bluechip Direct Plan",
        units: "1234.567",
        price: "52.345",
        valueInr: "64623.41",
        costInr: "50000.00",
        costSource: "statement",
        unrealisedGainInr: "14623.41",
        unrealisedGainPercent: 29.25,
        previousAsOf: "2026-10-31",
        previousValueInr: "60000.00",
        valueChangeInr: "4623.41",
        priceChange: "2.345",
        unitChange: "95.123",
        activeSipCount: 1,
        monthlySipTotal: "5000.00",
        historyCount: 2,
      }),
      makeHolding({
        instrumentId: 502,
        kind: "stock_in",
        symbol: "INE001A01036",
        isin: "INE001A01036",
        sector: "Financials",
        marketCap: "large_cap",
        name: "Acme Financial Services Ltd",
        units: "10",
        price: "1500.00",
        valueInr: "15000.00",
      }),
    ];

    // eslint-disable-next-line @typescript-eslint/no-explicit-any
    const calls: Array<{ url: string; method: string; body: any }> = [];
    const fetchMock = vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
      const req = await readRequest(input, init);
      const { url, method, body } = req;
      calls.push(req);

      if (url.includes("/api/accounts")) {
        return jsonResponse(DEFAULT_ACCOUNTS);
      }

      if (url.includes("/api/investments/overview")) {
        const overview: InvestmentsOverview = {
          holdings,
          performance: [
            {
              asOf: "2026-10-31",
              totalValueInr: "60000.00",
              mfValueInr: "60000.00",
              stockValueInr: "0.00",
              usStockValueInr: "0.00",
              otherValueInr: "0.00",
              totalCostInr: "45000.00",
              costCoveredCount: 1,
              holdingsCount: 1,
            },
            {
              asOf: "2026-11-30",
              totalValueInr: "79623.41",
              mfValueInr: "64623.41",
              stockValueInr: "15000.00",
              usStockValueInr: "0.00",
              otherValueInr: "0.00",
              totalCostInr: "50000.00",
              costCoveredCount: 1,
              holdingsCount: 2,
            },
          ],
          wallet: {
            walletAccountId: null,
            walletAccountName: null,
            fundedInr: "0.00",
            allocatedToStocksInr: "0.00",
            unallocatedCashInr: "0.00",
          },
          allocations: [],
        };
        return jsonResponse(overview);
      }

      if (url.includes("/api/investments/501") && method === "GET") {
        const detail: InvestmentDetail = {
          holding: holdings[0],
          snapshots: [
            {
              id: 1,
              asOf: "2026-10-31",
              units: "1139.444",
              price: "50.000",
              value: "60000.00",
              currency: "INR",
              valueInr: "60000.00",
              costInr: "45000.00",
              unrealisedGainInr: "15000.00",
              origin: "statement",
              documentId: 7,
            },
            {
              id: 2,
              asOf: "2026-11-30",
              units: "1234.567",
              price: "52.345",
              value: "64623.41",
              currency: "INR",
              valueInr: "64623.41",
              costInr: "50000.00",
              unrealisedGainInr: "14623.41",
              origin: "statement",
              documentId: 8,
            },
          ],
          allocations: [],
          sips,
          matchedSipLines: [
            {
              sipId: 1,
              statementLineId: 901,
              accountId: 1,
              accountName: "Primary Savings",
              lineKey: "L-901",
              postingDate: "2026-11-10",
              amount: "5000.00",
              description: "ACH/ICCL MUTUAL FUND SIP",
              effectiveEntryKind: "investment",
              sourceDocumentId: 10,
              sourceFilename: "nov_sbi.pdf",
            },
          ],
        };
        return jsonResponse(detail);
      }

      if (url.includes("/api/investments/502") && method === "GET") {
        const detail: InvestmentDetail = {
          holding: holdings[1],
          snapshots: [
            {
              id: 3,
              asOf: "2026-11-30",
              units: "10",
              price: "1500.00",
              value: "15000.00",
              currency: "INR",
              valueInr: "15000.00",
              costInr: null,
              unrealisedGainInr: null,
              origin: "statement",
              documentId: 8,
            },
          ],
          allocations: [],
          sips: [],
          matchedSipLines: [],
        };
        return jsonResponse(detail);
      }

      if (url.endsWith("/api/sips") && method === "POST") {
        const created: Sip = {
          id: 2,
          instrumentId: Number(body.instrumentId),
          instrumentName: "Axis Bluechip Direct Plan",
          accountId: 91,
          sourceAccountId: body.sourceAccountId ? Number(body.sourceAccountId) : null,
          sourceAccountName: body.sourceAccountId ? "Primary Savings" : null,
          labelPattern: String(body.labelPattern),
          amount: String(body.amount),
          matchExactAmount: Boolean(body.matchExactAmount ?? true),
          debitDay: body.debitDay ? Number(body.debitDay) : null,
          frequency: body.frequency as Sip["frequency"],
          active: true,
          startDate: null,
          endDate: null,
          matchedLinesCount: 0,
        };
        sips.push(created);
        return jsonResponse(created, 201);
      }

      return jsonResponse({ code: "not_found", title: "Not Found" }, 404);
    });

    vi.stubGlobal("fetch", fetchMock);

    renderInvestmentsPage();

    expect(await screen.findByText("ACH/ICCL MUTUAL FUND SIP")).toBeInTheDocument();
    expect(screen.getByText("Matched SIP statement lines (1)")).toBeInTheDocument();

    fireEvent.click(screen.getByRole("button", { name: /Add SIP/i }));
    fireEvent.change(screen.getByLabelText(/Statement text to match/i), {
      target: { value: "AXISMF" },
    });
    fireEvent.change(screen.getByLabelText(/SIP amount/i), {
      target: { value: "2500.00" },
    });
    fireEvent.click(screen.getByRole("button", { name: /Save SIP/i }));

    await waitFor(() => {
      const postCall = calls.find(
        (c) => c.url.endsWith("/api/sips") && c.method === "POST",
      );
      expect(postCall).toBeDefined();
      expect(postCall?.body?.labelPattern).toBe("AXISMF");
      expect(postCall?.body?.amount).toBe("2500.00");
    });

    // Switch to Stocks & ETFs tab: verifies non-MF holdings hide SIP panels and show CAS snapshot note.
    fireEvent.click(screen.getByRole("tab", { name: /Stocks & ETFs/i }));
    expect(
      await screen.findByText(/Statement holding snapshot only/i),
    ).toBeInTheDocument();
    expect(screen.queryByText("SIPs & linked statement lines")).not.toBeInTheDocument();
  });

  it("switches categories, searches holdings, inspects multi-snapshot trajectory, and renders native US prices", async () => {
    const holdings: InvestmentHolding[] = [
      makeHolding({
        instrumentId: 501,
        kind: "mf",
        symbol: "INF879O01027",
        isin: "INF879O01027",
        sector: "Diversified Equity",
        marketCap: "large_cap",
        name: "Parag Parikh Flexi Cap Direct Growth",
        units: "1450.25",
        price: "80.00",
        valueInr: "116020.00",
        costInr: "95000.00",
        costSource: "statement",
        unrealisedGainInr: "21020.00",
        unrealisedGainPercent: 22.13,
        previousAsOf: "2026-10-31",
        previousValueInr: "110000.00",
        valueChangeInr: "6020.00",
        activeSipCount: 1,
        monthlySipTotal: "10000.00",
        historyCount: 2,
      }),
      makeHolding({
        instrumentId: 502,
        kind: "mf",
        symbol: "INF179K01BB8",
        isin: "INF179K01BB8",
        sector: "Mid Cap Equity",
        marketCap: "mid_cap",
        name: "HDFC Mid-Cap Opportunities Direct Plan",
        units: "1200.00",
        price: "179.6296",
        valueInr: "215555.55",
        costInr: "180000.00",
        costSource: "statement",
        unrealisedGainInr: "35555.55",
        unrealisedGainPercent: 19.75,
        historyCount: 1,
      }),
      makeHolding({
        instrumentId: 503,
        kind: "stock_us",
        symbol: "MSFT",
        sector: "US Tech",
        marketCap: "large_cap",
        currency: "USD",
        accountId: 93,
        accountName: "US Broker",
        name: "Microsoft Corp",
        units: "0.75",
        price: "420.50",
        valueInr: "25980.00",
        origin: "statement",
        historyCount: 1,
      }),
    ];

    const fetchMock = vi.fn(async (input: RequestInfo | URL) => {
      const url = typeof input === "string" ? input : input instanceof Request ? input.url : String(input);

      if (url.includes("/api/accounts")) {
        return jsonResponse(DEFAULT_ACCOUNTS);
      }

      if (url.includes("/api/investments/overview")) {
        const overview: InvestmentsOverview = {
          holdings,
          performance: [
            {
              asOf: "2026-10-31",
              totalValueInr: "110000.00",
              mfValueInr: "110000.00",
              stockValueInr: "0.00",
              usStockValueInr: "0.00",
              otherValueInr: "0.00",
              totalCostInr: "95000.00",
              costCoveredCount: 1,
              holdingsCount: 1,
            },
            {
              asOf: "2026-11-30",
              totalValueInr: "357555.55",
              mfValueInr: "331575.55",
              stockValueInr: "0.00",
              usStockValueInr: "25980.00",
              otherValueInr: "0.00",
              totalCostInr: "275000.00",
              costCoveredCount: 2,
              holdingsCount: 3,
            },
          ],
          wallet: {
            walletAccountId: null,
            walletAccountName: null,
            fundedInr: "0.00",
            allocatedToStocksInr: "0.00",
            unallocatedCashInr: "0.00",
          },
          allocations: [],
        };
        return jsonResponse(overview);
      }

      if (url.includes("/api/investments/501")) {
        return jsonResponse({
          holding: holdings[0],
          snapshots: [
            {
              id: 11,
              asOf: "2026-10-31",
              units: "1400.00",
              price: "78.5714",
              value: "110000.00",
              currency: "INR",
              valueInr: "110000.00",
              costInr: "90000.00",
              unrealisedGainInr: "20000.00",
              origin: "statement",
              documentId: 7,
            },
            {
              id: 12,
              asOf: "2026-11-30",
              units: "1450.25",
              price: "80.00",
              value: "116020.00",
              currency: "INR",
              valueInr: "116020.00",
              costInr: "95000.00",
              unrealisedGainInr: "21020.00",
              origin: "statement",
              documentId: 8,
            },
          ],
          allocations: [],
          sips: [],
          matchedSipLines: [],
        } satisfies InvestmentDetail);
      }

      if (url.includes("/api/investments/502")) {
        return jsonResponse({
          holding: holdings[1],
          snapshots: [
            {
              id: 13,
              asOf: "2026-11-30",
              units: "1200.00",
              price: "179.6296",
              value: "215555.55",
              currency: "INR",
              valueInr: "215555.55",
              costInr: "180000.00",
              unrealisedGainInr: "35555.55",
              origin: "statement",
              documentId: 8,
            },
          ],
          allocations: [],
          sips: [],
          matchedSipLines: [],
        } satisfies InvestmentDetail);
      }

      if (url.includes("/api/investments/503")) {
        return jsonResponse({
          holding: holdings[2],
          snapshots: [
            {
              id: 14,
              asOf: "2026-11-30",
              units: "0.75",
              price: "420.50",
              value: "315.38",
              currency: "USD",
              valueInr: "25980.00",
              costInr: null,
              unrealisedGainInr: null,
              origin: "statement",
              documentId: 9,
            },
          ],
          allocations: [],
          sips: [],
          matchedSipLines: [],
        } satisfies InvestmentDetail);
      }

      return jsonResponse({ code: "not_found", title: "Not Found" }, 404);
    });

    vi.stubGlobal("fetch", fetchMock);

    renderInvestmentsPage();

    await waitFor(() => {
      expect(screen.getAllByText("₹3,57,555.55").length).toBeGreaterThanOrEqual(1);
    });
    expect(screen.getByText(/Invested .* \(2 of 3\)/)).toBeInTheDocument();

    // Multi-snapshot fund shows interactive trajectory SVG.
    fireEvent.click(screen.getByRole("button", { name: /Parag Parikh Flexi Cap Direct Growth/i }));
    expect(await screen.findByText("Valuation trajectory")).toBeInTheDocument();

    // Search filters visible holdings in Mutual funds tab, and Clear search resets it.
    fireEvent.change(screen.getByLabelText("Search holdings"), {
      target: { value: "HDFC" },
    });
    expect(await screen.findByText("1 of 2 · ₹2,15,555.55")).toBeInTheDocument();
    fireEvent.click(screen.getByRole("button", { name: "Clear search" }));
    expect(await screen.findByText("2 of 2 · ₹3,31,575.55")).toBeInTheDocument();

    // US stocks tab preserves USD unit price.
    fireEvent.click(screen.getByRole("tab", { name: /US stocks/i }));
    expect(await screen.findByText(/At \$420\.5/)).toBeInTheDocument();

    // Empty category displays empty state.
    fireEvent.click(screen.getByRole("tab", { name: /Bonds/i }));
    expect(await screen.findByText("No bonds imported yet")).toBeInTheDocument();
  });

  it("supports performance & allocation charts, broker cash wallet linking, bulk/inline cost allocation, tags, and allocation delete", async () => {
    let wallet: StockWalletSummary = {
      walletAccountId: null,
      walletAccountName: null,
      fundedInr: "0.00",
      allocatedToStocksInr: "0.00",
      unallocatedCashInr: "0.00",
    };

    const holdings: InvestmentHolding[] = [
      makeHolding({
        instrumentId: 601,
        kind: "stock_in",
        symbol: "INE040A01034",
        isin: "INE040A01034",
        sector: null,
        marketCap: null,
        name: "HDFC Bank Limited",
        units: "50",
        price: "1600.00",
        valueInr: "80000.00",
        costInr: null,
        costSource: "none",
        allocatedCostInr: null,
      }),
      makeHolding({
        instrumentId: 602,
        kind: "stock_in",
        symbol: "INE021A01026",
        isin: "INE021A01026",
        sector: "Industrials",
        marketCap: "large_cap",
        name: "Acme Industries Limited",
        units: "25",
        price: "2400.00",
        valueInr: "60000.00",
        costInr: "45000.00",
        costSource: "allocated",
        allocatedCostInr: "45000.00",
        unrealisedGainInr: "15000.00",
        unrealisedGainPercent: 33.33,
      }),
      makeHolding({
        instrumentId: 603,
        kind: "stock_us",
        symbol: "NVDA",
        sector: "US Tech",
        marketCap: "large_cap",
        currency: "USD",
        accountId: 93,
        accountName: "US Broker",
        name: "NVIDIA Corp",
        units: "1.5",
        price: "120.00",
        valueInr: "15000.00",
        origin: "statement",
      }),
    ];

    const allocationsByInstrument: Record<number, InvestmentCostAllocation[]> = {
      601: [],
      602: [
        {
          id: 800,
          instrumentId: 602,
          instrumentName: "Acme Industries Limited",
          sourceAccountId: 92,
          sourceAccountName: "Broker Wallet",
          allocationDate: "2026-10-15",
          amountInr: "45000.00",
          kind: "initial",
          note: "Initial stake",
        },
      ],
      603: [],
    };

    const performance: PortfolioPerformancePoint[] = [
      {
        asOf: "2026-10-31",
        totalValueInr: "120000.00",
        mfValueInr: "0.00",
        stockValueInr: "105000.00",
        usStockValueInr: "15000.00",
        otherValueInr: "0.00",
        totalCostInr: "45000.00",
        costCoveredCount: 1,
        holdingsCount: 3,
      },
      {
        asOf: "2026-11-30",
        totalValueInr: "155000.00",
        mfValueInr: "0.00",
        stockValueInr: "140000.00",
        usStockValueInr: "15000.00",
        otherValueInr: "0.00",
        totalCostInr: "45000.00",
        costCoveredCount: 1,
        holdingsCount: 3,
      },
    ];

    function recomputeWallet(): StockWalletSummary {
      if (wallet.walletAccountId === null) {
        return {
          walletAccountId: null,
          walletAccountName: null,
          fundedInr: "0.00",
          allocatedToStocksInr: "0.00",
          unallocatedCashInr: "0.00",
        };
      }
      const allAllocs = Object.values(allocationsByInstrument).flat();
      const linkedSum = allAllocs
        .filter((a) => a.sourceAccountId === wallet.walletAccountId)
        .reduce((sum, a) => sum + Math.round(Number(a.amountInr) * 100), 0);
      const fundedPaise = 12500000;
      const idlePaise = fundedPaise - linkedSum;
      return {
        walletAccountId: 92,
        walletAccountName: "Broker Wallet",
        fundedInr: "125000.00",
        allocatedToStocksInr: (linkedSum / 100).toFixed(2),
        unallocatedCashInr: (idlePaise / 100).toFixed(2),
      };
    }

    // eslint-disable-next-line @typescript-eslint/no-explicit-any
    const calls: Array<{ url: string; method: string; body: any }> = [];
    const fetchMock = vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
      const req = await readRequest(input, init);
      const { url, method, body } = req;
      calls.push(req);

      if (url.includes("/api/accounts")) {
        return jsonResponse(DEFAULT_ACCOUNTS);
      }

      if (url.includes("/api/investments/overview")) {
        wallet = recomputeWallet();
        return jsonResponse({
          holdings,
          performance,
          wallet,
          allocations: Object.values(allocationsByInstrument).flat(),
        } satisfies InvestmentsOverview);
      }

      if (url.includes("/api/investments/wallet") && method === "PUT") {
        wallet = {
          ...wallet,
          walletAccountId: body.accountId as number | null,
          walletAccountName: body.accountId === 92 ? "Broker Wallet" : null,
        };
        wallet = recomputeWallet();
        return jsonResponse(wallet);
      }

      if (url.includes("/api/investments/cost-allocations/bulk") && method === "POST") {
        for (const item of body.items) {
          const target = holdings.find((h) => h.instrumentId === item.instrumentId);
          if (target) {
            if (item.sector !== undefined) target.sector = item.sector;
            if (item.marketCap !== undefined) target.marketCap = item.marketCap;
            const prev = Number(target.allocatedCostInr ?? "0");
            const next = Number(item.amountInr);
            if (body.replaceInitialAllocations) {
              allocationsByInstrument[target.instrumentId] = (
                allocationsByInstrument[target.instrumentId] ?? []
              ).filter((a) => a.kind !== "initial");
            }
            if (next !== 0 || prev !== 0) {
              allocationsByInstrument[target.instrumentId] = [
                ...(allocationsByInstrument[target.instrumentId] ?? []),
                {
                  id: 850 + target.instrumentId,
                  instrumentId: target.instrumentId,
                  instrumentName: target.name,
                  sourceAccountId: body.sourceAccountId ?? null,
                  sourceAccountName: body.sourceAccountId === 92 ? "Broker Wallet" : null,
                  allocationDate: body.allocationDate,
                  amountInr: item.amountInr,
                  kind: item.kind ?? "initial",
                  note: item.note ?? null,
                },
              ];
            }
            const sumAllocs = (allocationsByInstrument[target.instrumentId] ?? []).reduce(
              (s, a) => s + Number(a.amountInr),
              0,
            );
            target.allocatedCostInr = sumAllocs > 0 ? sumAllocs.toFixed(2) : null;
            target.costInr = target.allocatedCostInr;
            target.costSource = sumAllocs > 0 ? "allocated" : "none";
          }
        }
        wallet = recomputeWallet();
        return jsonResponse({
          holdings,
          performance,
          wallet,
          allocations: Object.values(allocationsByInstrument).flat(),
        } satisfies InvestmentsOverview);
      }

      if (url.endsWith("/api/investments/cost-allocations") && method === "POST") {
        const target = holdings.find((h) => h.instrumentId === body.instrumentId)!;
        const created: InvestmentCostAllocation = {
          id: 810,
          instrumentId: body.instrumentId,
          instrumentName: target.name,
          sourceAccountId: body.sourceAccountId ?? null,
          sourceAccountName: body.sourceAccountId === 92 ? "Broker Wallet" : null,
          allocationDate: body.allocationDate,
          amountInr: body.amountInr,
          kind: body.kind,
          note: body.note ?? null,
        };
        allocationsByInstrument[target.instrumentId] = [
          created,
          ...(allocationsByInstrument[target.instrumentId] ?? []),
        ];
        const sumAllocs = allocationsByInstrument[target.instrumentId].reduce(
          (s, a) => s + Number(a.amountInr),
          0,
        );
        target.allocatedCostInr = sumAllocs.toFixed(2);
        target.costInr = target.allocatedCostInr;
        target.costSource = "allocated";
        target.unrealisedGainInr = (Number(target.valueInr) - sumAllocs).toFixed(2);
        return jsonResponse(created, 201);
      }

      const deleteAllocMatch = url.match(/\/api\/investments\/cost-allocations\/(\d+)$/);
      if (deleteAllocMatch && method === "DELETE") {
        const allocId = Number(deleteAllocMatch[1]);
        for (const key of Object.keys(allocationsByInstrument)) {
          const idNum = Number(key);
          allocationsByInstrument[idNum] = allocationsByInstrument[idNum].filter((a) => a.id !== allocId);
          const target = holdings.find((h) => h.instrumentId === idNum);
          if (target) {
            const sumAllocs = allocationsByInstrument[idNum].reduce((s, a) => s + Number(a.amountInr), 0);
            target.allocatedCostInr = sumAllocs > 0 ? sumAllocs.toFixed(2) : null;
            target.costInr = target.allocatedCostInr;
            target.costSource = sumAllocs > 0 ? "allocated" : "none";
          }
        }
        return new Response(null, { status: 204 });
      }

      const tagsMatch = url.match(/\/api\/investments\/(\d+)\/tags$/);
      if (tagsMatch && method === "PATCH") {
        const idNum = Number(tagsMatch[1]);
        const target = holdings.find((h) => h.instrumentId === idNum)!;
        target.sector = body.sector ?? null;
        target.marketCap = body.marketCap ?? null;
        return jsonResponse(target);
      }

      const detailMatch = url.match(/\/api\/investments\/(\d+)$/);
      if (detailMatch && method === "GET") {
        const idNum = Number(detailMatch[1]);
        const target = holdings.find((h) => h.instrumentId === idNum)!;
        return jsonResponse({
          holding: target,
          snapshots: [
            {
              id: idNum * 10,
              asOf: "2026-11-30",
              units: target.units,
              price: target.price,
              value: target.valueInr,
              currency: target.currency,
              valueInr: target.valueInr,
              costInr: target.costInr,
              unrealisedGainInr: target.unrealisedGainInr,
              origin: target.origin,
              documentId: 20,
            },
          ],
          allocations: allocationsByInstrument[idNum] ?? [],
          sips: [],
          matchedSipLines: [],
        } satisfies InvestmentDetail);
      }

      return jsonResponse({ code: "not_found", title: "Not Found" }, 404);
    });

    vi.stubGlobal("fetch", fetchMock);

    renderInvestmentsPage();

    // 1. Multi-date performance chart & allocation donut modes.
    expect(
      await screen.findByRole("img", { name: "Portfolio performance across 2 valuation dates" }),
    ).toBeInTheDocument();

    const seriesGroup = screen.getByRole("group", { name: "Chart series" });
    fireEvent.click(within(seriesGroup).getByRole("button", { name: "Stocks & ETFs" }));
    expect(
      within(seriesGroup).getByRole("button", { name: "Stocks & ETFs" }),
    ).toHaveAttribute("aria-pressed", "true");

    const modeGroup = screen.getByRole("group", { name: "Allocation breakdown view" });
    fireEvent.click(within(modeGroup).getByRole("button", { name: "Sector" }));
    expect(
      await screen.findByRole("img", { name: "Allocation donut chart by sector" }),
    ).toBeInTheDocument();
    expect(screen.getByText("Untagged")).toBeInTheDocument();

    fireEvent.click(within(modeGroup).getByRole("button", { name: "Cap" }));
    expect(
      await screen.findByRole("img", { name: "Allocation donut chart by cap" }),
    ).toBeInTheDocument();

    // 2. Link Broker Wallet account and record an incremental buy on HDFC Bank Limited.
    fireEvent.change(screen.getByLabelText("Broker cash wallet"), {
      target: { value: "92" },
    });

    await waitFor(() => {
      expect(screen.getByText("₹80,000.00 idle")).toBeInTheDocument();
    });

    fireEvent.change(screen.getByLabelText("Stock or holding"), {
      target: { value: "601" },
    });
    fireEvent.change(screen.getByLabelText("Stock allocation amount"), {
      target: { value: "65000" },
    });
    fireEvent.click(screen.getByRole("button", { name: /Allocate cost/i }));

    await waitFor(() => {
      const allocPost = calls.find(
        (c) =>
          c.url.endsWith("/api/investments/cost-allocations") &&
          c.method === "POST",
      );
      expect(allocPost).toBeDefined();
      expect(allocPost?.body?.instrumentId).toBe(601);
      expect(allocPost?.body?.sourceAccountId).toBe(92);
      expect(allocPost?.body?.amountInr).toBe("65000.00");
      expect(allocPost?.body?.kind).toBe("buy");
    });

    expect(await screen.findByText(/Recorded cost allocation on HDFC Bank Limited/i)).toBeInTheDocument();

    // 3. Bulk distribution dialog checks live BigInt remaining wallet cash and saves sectors/cap/cost.
    fireEvent.click(screen.getByRole("button", { name: /Distribute bulk cost & sectors/i }));
    const dialog = await screen.findByRole("dialog");

    fireEvent.change(within(dialog).getByLabelText("Cost for HDFC Bank Limited"), {
      target: { value: "70000" },
    });
    fireEvent.change(within(dialog).getByLabelText("Sector for HDFC Bank Limited"), {
      target: { value: "Financials" },
    });
    fireEvent.change(within(dialog).getByLabelText("Market cap for HDFC Bank Limited"), {
      target: { value: "large_cap" },
    });

    // 1,25,000 funded - (70,000 + 45,000) = 10,000 remaining idle in modal summary.
    expect(within(dialog).getByText("₹10,000.00")).toBeInTheDocument();

    fireEvent.click(within(dialog).getByRole("button", { name: "Save allocations & tags" }));

    await waitFor(() => {
      expect(screen.queryByRole("dialog")).not.toBeInTheDocument();
    });

    // 4. Select HDFC Bank Limited -> inline Edit sector / cap & delete allocation row.
    fireEvent.click(screen.getByRole("tab", { name: /Stocks & ETFs/i }));
    fireEvent.click(await screen.findByRole("button", { name: /HDFC Bank Limited/i }));

    fireEvent.click(await screen.findByRole("button", { name: /Edit sector \/ cap/i }));
    fireEvent.change(screen.getByLabelText("Holding sector"), {
      target: { value: "Private Banking" },
    });
    fireEvent.click(screen.getByRole("button", { name: "Save tags" }));

    await waitFor(() => {
      const patchCall = calls.find(
        (c) =>
          c.url.includes("/api/investments/601/tags") &&
          c.method === "PATCH",
      );
      expect(patchCall).toBeDefined();
      expect(patchCall?.body?.sector).toBe("Private Banking");
    });

    const deleteAllocBtn = await screen.findByRole("button", { name: "Delete cost allocation 810" });
    fireEvent.click(deleteAllocBtn);

    await waitFor(() => {
      const delCall = calls.find(
        (c) =>
          c.url.endsWith("/api/investments/cost-allocations/810") &&
          c.method === "DELETE",
      );
      expect(delCall).toBeDefined();
    });
  });

  it("computes dynamic holdings page limits from available space and paginates overflowing lists cleanly", async () => {
    const tallSideBySide = computeDynamicHoldingsPerPage({
      detailHeightPx: 1080,
      windowHeightPx: 900,
      isSideBySide: true,
      headerHeightPx: 104,
      cardHeightsPx: [114, 114, 114],
    });
    expect(tallSideBySide.withoutPaginationLimit).toBe(7);
    expect(tallSideBySide.withPaginationLimit).toBe(7);

    const compactSideBySide = computeDynamicHoldingsPerPage({
      detailHeightPx: 680,
      windowHeightPx: 720,
      isSideBySide: true,
      headerHeightPx: 104,
      cardHeightsPx: [114, 114],
    });
    expect(compactSideBySide.withoutPaginationLimit).toBe(4);
    expect(compactSideBySide.withPaginationLimit).toBe(4);

    const narrowStacked = computeDynamicHoldingsPerPage({
      detailHeightPx: 1100,
      windowHeightPx: 800,
      isSideBySide: false,
      headerHeightPx: 104,
      cardHeightsPx: [116, 116],
    });
    expect(narrowStacked.withoutPaginationLimit).toBe(3);

    const manyHoldings: InvestmentHolding[] = Array.from({ length: 11 }, (_, idx) =>
      makeHolding({
        instrumentId: 700 + idx,
        kind: "stock_in",
        symbol: `SYM${idx + 1}`,
        name: `Sample Holding ${String(idx + 1).padStart(2, "0")}`,
        valueInr: `${(20 - idx) * 1000}.00`,
        sector: idx >= 9 ? "Utilities" : "Technology",
      }),
    );

    vi.stubGlobal(
      "fetch",
      vi.fn(async (input: RequestInfo | URL) => {
        const { url } = await readRequest(input);
        if (url.includes("/api/accounts")) {
          return jsonResponse(DEFAULT_ACCOUNTS);
        }
        if (url.endsWith("/api/investments/overview")) {
            const overview: InvestmentsOverview = {
              holdings: manyHoldings,
              performance: [],
              allocations: [],
              wallet: {
              walletAccountId: null,
              walletAccountName: null,
              fundedInr: "0.00",
              allocatedToStocksInr: "0.00",
              unallocatedCashInr: "0.00",
            },
          };
          return jsonResponse(overview);
        }
        const detailMatch = /\/api\/investments\/(\d+)/.exec(url);
        if (detailMatch) {
          const id = Number(detailMatch[1]);
          const found = manyHoldings.find((h) => h.instrumentId === id) ?? manyHoldings[0];
          const detail: InvestmentDetail = {
            holding: found,
            snapshots: [],
            allocations: [],
            sips: [],
            matchedSipLines: [],
          };
          return jsonResponse(detail);
        }
        return jsonResponse({ code: "not_found", title: "Not Found" }, 404);
      }),
    );

    renderInvestmentsPage();

    fireEvent.click(await screen.findByRole("tab", { name: /Stocks & ETFs/i }));

    const holdingsAside = await screen.findByRole("complementary", { name: "Holdings list" });

    // Page 1 shows first 8 complete items with pagination controls.
    expect(within(holdingsAside).getByText("Sample Holding 01")).toBeInTheDocument();
    expect(within(holdingsAside).getByText("Sample Holding 08")).toBeInTheDocument();
    expect(within(holdingsAside).queryByText("Sample Holding 09")).not.toBeInTheDocument();
    expect(within(holdingsAside).getByText(/1–8 of 11/)).toBeInTheDocument();

    const pagination = within(holdingsAside).getByRole("navigation", { name: "Holdings list pagination" });
    expect(within(pagination).getByText("Page 1 of 2")).toBeInTheDocument();

    // Navigate to Page 2 to view remaining 3 holdings.
    fireEvent.click(within(pagination).getByRole("button", { name: "Next page" }));
    expect(within(holdingsAside).getByText("Sample Holding 09")).toBeInTheDocument();
    expect(within(holdingsAside).getByText("Sample Holding 11")).toBeInTheDocument();
    expect(within(holdingsAside).queryByText("Sample Holding 01")).not.toBeInTheDocument();
    expect(within(holdingsAside).getByText(/9–11 of 11/)).toBeInTheDocument();

    // Filtering down to 2 items removes pagination automatically and jumps back to page 1.
    fireEvent.change(within(holdingsAside).getByLabelText("Search holdings"), {
      target: { value: "Utilities" },
    });
    expect(within(holdingsAside).getByText("Sample Holding 10")).toBeInTheDocument();
    expect(within(holdingsAside).getByText("Sample Holding 11")).toBeInTheDocument();
    expect(within(holdingsAside).queryByRole("navigation", { name: "Holdings list pagination" })).not.toBeInTheDocument();
  });
});
