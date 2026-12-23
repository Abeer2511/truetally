import { QueryClientProvider } from "@tanstack/react-query";
import { fireEvent, render, screen, waitFor } from "@testing-library/react";
import { MemoryRouter } from "react-router";
import { afterEach, describe, expect, it, vi } from "vitest";
import { createAppQueryClient } from "@/app/App";
import { InvestmentsPage } from "./InvestmentsPage";

function jsonResponse(body: unknown, status = 200): Response {
  return new Response(JSON.stringify(body), {
    status,
    headers: { "Content-Type": "application/json" },
  });
}

describe("InvestmentsPage", () => {
  afterEach(() => {
    vi.restoreAllMocks();
  });

  it("shows MFs with SIP links and matched statement lines, and stocks as holding snapshots only", async () => {
    const createdSips: unknown[] = [];

    vi.stubGlobal(
      "fetch",
      vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
        const url = typeof input === "string" ? input : input instanceof Request ? input.url : String(input);
        const method = init?.method ?? (input instanceof Request ? input.method : "GET");

        if (url.endsWith("/api/investments") && method === "GET") {
          return jsonResponse([
            {
              instrumentId: 1,
              kind: "mf",
              symbol: "120503",
              isin: "INF846K01DP8",
              name: "Axis ELSS Direct Growth",
              currency: "INR",
              accountId: 10,
              accountName: "CDSL Demat",
              asOf: "2026-11-30",
              units: "150",
              price: "95",
              valueInr: "14250.00",
              costInr: "12000.00",
              unrealisedGainInr: "2250.00",
              unrealisedGainPercent: 18.75,
              origin: "statement",
              previousAsOf: "2026-10-31",
              previousValueInr: "9000.00",
              valueChangeInr: "5250.00",
              priceChange: "5",
              unitChange: "50",
              activeSipCount: 1,
              monthlySipTotal: "5000.00",
              historyCount: 2,
            },
            {
              instrumentId: 2,
              kind: "stock_in",
              symbol: "RELIANCE",
              isin: "INE002A01018",
              name: "Reliance Industries Ltd",
              currency: "INR",
              accountId: 10,
              accountName: "CDSL Demat",
              asOf: "2026-11-30",
              units: "10",
              price: "1300",
              valueInr: "13000.00",
              costInr: null,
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
            },
          ]);
        }

        if (url.endsWith("/api/accounts?includeArchived=true") && method === "GET") {
          return jsonResponse([
            {
              id: 20,
              kind: "savings",
              name: "Primary SBI",
              loanGroup: null,
              institution: "sbi",
              maskedIdentifier: "5951",
              currency: "INR",
              openingDate: "2026-04-01",
              openingBalance: "0.00",
              maturityDate: null,
              annualRatePercent: null,
              principalOrInstalment: null,
              maturityAmount: null,
              matured: false,
              readyToArchive: false,
              balance: "25000.00",
              balanceAsOf: "2026-11-30",
              isSpendingAccount: true,
              statementDueDay: null,
              coveredTo: "2026-11-30",
              archived: false,
              canDelete: false,
            },
          ]);
        }

        if (url.endsWith("/api/investments/1") && method === "GET") {
          return jsonResponse({
            holding: {
              instrumentId: 1,
              kind: "mf",
              symbol: "120503",
              isin: "INF846K01DP8",
              name: "Axis ELSS Direct Growth",
              currency: "INR",
              accountId: 10,
              accountName: "CDSL Demat",
              asOf: "2026-11-30",
              units: "150",
              price: "95",
              valueInr: "14250.00",
              costInr: "12000.00",
              unrealisedGainInr: "2250.00",
              unrealisedGainPercent: 18.75,
              origin: "statement",
              previousAsOf: "2026-10-31",
              previousValueInr: "9000.00",
              valueChangeInr: "5250.00",
              priceChange: "5",
              unitChange: "50",
              activeSipCount: 1,
              monthlySipTotal: "5000.00",
              historyCount: 2,
            },
            snapshots: [
              {
                id: 2,
                asOf: "2026-11-30",
                units: "150",
                price: "95",
                value: "14250",
                currency: "INR",
                valueInr: "14250.00",
                costInr: "12000.00",
                unrealisedGainInr: "2250.00",
                origin: "statement",
                documentId: 2,
              },
            ],
            sips: [
              {
                id: 1,
                instrumentId: 1,
                instrumentName: "Axis ELSS Direct Growth",
                accountId: 10,
                sourceAccountId: 20,
                sourceAccountName: "Primary SBI",
                labelPattern: "ICCL",
                amount: "5000.00",
                matchExactAmount: true,
                debitDay: 5,
                frequency: "monthly",
                active: true,
                startDate: null,
                endDate: null,
                matchedLinesCount: 1,
              },
            ],
            matchedSipLines: [
              {
                sipId: 1,
                statementLineId: 101,
                accountId: 20,
                accountName: "Primary SBI",
                lineKey: "a".repeat(64),
                postingDate: "2026-11-05",
                amount: "5000.00",
                description: "ACH/ICCL MUTUAL FUND SIP",
                effectiveEntryKind: "investment",
                sourceDocumentId: 5,
                sourceFilename: "sbi-nov.pdf",
              },
            ],
          });
        }

        if (url.endsWith("/api/investments/2") && method === "GET") {
          return jsonResponse({
            holding: {
              instrumentId: 2,
              kind: "stock_in",
              symbol: "RELIANCE",
              isin: "INE002A01018",
              name: "Reliance Industries Ltd",
              currency: "INR",
              accountId: 10,
              accountName: "CDSL Demat",
              asOf: "2026-11-30",
              units: "10",
              price: "1300",
              valueInr: "13000.00",
              costInr: null,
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
            },
            snapshots: [
              {
                id: 3,
                asOf: "2026-11-30",
                units: "10",
                price: "1300",
                value: "13000",
                currency: "INR",
                valueInr: "13000.00",
                costInr: null,
                unrealisedGainInr: null,
                origin: "statement",
                documentId: 2,
              },
            ],
            sips: [],
            matchedSipLines: [],
          });
        }

        if (url.endsWith("/api/sips") && method === "POST") {
          const bodyText =
            typeof init?.body === "string"
              ? init.body
              : input instanceof Request
                ? await input.clone().text()
                : "{}";
          const payload = JSON.parse(bodyText);
          createdSips.push(payload);
          return jsonResponse({ id: 2, ...payload, instrumentName: "Axis ELSS Direct Growth", sourceAccountName: null, matchedLinesCount: 0 }, 201);
        }

        throw new Error(`Unexpected fetch: ${method} ${url}`);
      }),
    );

    render(
      <QueryClientProvider client={createAppQueryClient()}>
        <MemoryRouter>
          <InvestmentsPage />
        </MemoryRouter>
      </QueryClientProvider>,
    );

    expect(await screen.findByText("ACH/ICCL MUTUAL FUND SIP")).toBeInTheDocument();
    expect(screen.getByText("Matched SIP statement lines (1)")).toBeInTheDocument();

    // Open Add SIP form and submit a new SIP.
    fireEvent.click(screen.getByRole("button", { name: "Add SIP" }));
    fireEvent.change(screen.getByLabelText("Statement text to match"), { target: { value: "AXISMF" } });
    fireEvent.change(screen.getByLabelText("SIP amount (₹)"), { target: { value: "2500" } });
    fireEvent.click(screen.getByRole("button", { name: "Save SIP" }));

    await waitFor(() => expect(createdSips.length).toBe(1));
    expect(createdSips[0]).toMatchObject({
      instrumentId: 1,
      labelPattern: "AXISMF",
      amount: "2500.00",
      matchExactAmount: true,
    });

    // Switch to Stocks & ETFs tab -> snapshot only, no SIP section.
    fireEvent.click(screen.getByRole("tab", { name: /Stocks & ETFs/i }));
    expect(
      await screen.findByText(/Statement holding snapshot only/i),
    ).toBeInTheDocument();
    expect(screen.queryByText("SIPs & linked statement lines")).not.toBeInTheDocument();
  });

  it("renders portfolio mix, multi-snapshot valuation trajectory, search/sort filtering, USD price formatting, and empty state mascot", async () => {
    vi.stubGlobal(
      "fetch",
      vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
        const url = typeof input === "string" ? input : input instanceof Request ? input.url : String(input);
        const method = init?.method ?? (input instanceof Request ? input.method : "GET");

        if (url.endsWith("/api/investments") && method === "GET") {
          return jsonResponse([
            {
              instrumentId: 11,
              kind: "mf",
              symbol: "PPFCF",
              isin: "INF879O01027",
              name: "Parag Parikh Flexi Cap Direct Growth",
              currency: "INR",
              accountId: 10,
              accountName: "CDSL Demat",
              asOf: "2026-12-10",
              units: "1234.5678",
              price: "85.5",
              valueInr: "105555.55",
              costInr: "90000.00",
              unrealisedGainInr: "15555.55",
              unrealisedGainPercent: 17.28,
              origin: "statement",
              previousAsOf: "2026-11-10",
              previousValueInr: "95000.00",
              valueChangeInr: "10555.55",
              priceChange: "3.2",
              unitChange: "100",
              activeSipCount: 0,
              monthlySipTotal: "0.00",
              historyCount: 2,
            },
            {
              instrumentId: 12,
              kind: "mf",
              symbol: "HDFCMID",
              isin: "INF179K01XQ0",
              name: "HDFC Mid-Cap Opportunities Direct Growth",
              currency: "INR",
              accountId: 10,
              accountName: "CDSL Demat",
              asOf: "2026-12-10",
              units: "500",
              price: "220",
              valueInr: "110000.00",
              costInr: "80000.00",
              unrealisedGainInr: "30000.00",
              unrealisedGainPercent: 37.5,
              origin: "statement",
              previousAsOf: null,
              previousValueInr: null,
              valueChangeInr: null,
              priceChange: null,
              unitChange: null,
              activeSipCount: 1,
              monthlySipTotal: "10000.00",
              historyCount: 1,
            },
            {
              instrumentId: 13,
              kind: "stock_us",
              symbol: "MSFT",
              isin: null,
              name: "Microsoft Corp",
              currency: "USD",
              accountId: 15,
              accountName: "INDmoney US",
              asOf: "2026-12-10",
              units: "4",
              price: "420.5",
              valueInr: "142000.00",
              costInr: null,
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
            },
          ]);
        }

        if (url.endsWith("/api/accounts?includeArchived=true") && method === "GET") {
          return jsonResponse([]);
        }

        if (url.endsWith("/api/investments/12") && method === "GET") {
          return jsonResponse({
            holding: {
              instrumentId: 12,
              kind: "mf",
              symbol: "HDFCMID",
              isin: "INF179K01XQ0",
              name: "HDFC Mid-Cap Opportunities Direct Growth",
              currency: "INR",
              accountId: 10,
              accountName: "CDSL Demat",
              asOf: "2026-12-10",
              units: "500",
              price: "220",
              valueInr: "110000.00",
              costInr: "80000.00",
              unrealisedGainInr: "30000.00",
              unrealisedGainPercent: 37.5,
              origin: "statement",
              previousAsOf: null,
              previousValueInr: null,
              valueChangeInr: null,
              priceChange: null,
              unitChange: null,
              activeSipCount: 1,
              monthlySipTotal: "10000.00",
              historyCount: 1,
            },
            snapshots: [
              {
                id: 21,
                asOf: "2026-12-10",
                units: "500",
                price: "220",
                value: "110000",
                currency: "INR",
                valueInr: "110000.00",
                costInr: "80000.00",
                unrealisedGainInr: "30000.00",
                origin: "statement",
                documentId: 9,
              },
            ],
            sips: [],
            matchedSipLines: [],
          });
        }

        if (url.endsWith("/api/investments/11") && method === "GET") {
          return jsonResponse({
            holding: {
              instrumentId: 11,
              kind: "mf",
              symbol: "PPFCF",
              isin: "INF879O01027",
              name: "Parag Parikh Flexi Cap Direct Growth",
              currency: "INR",
              accountId: 10,
              accountName: "CDSL Demat",
              asOf: "2026-12-10",
              units: "1234.5678",
              price: "85.5",
              valueInr: "105555.55",
              costInr: "90000.00",
              unrealisedGainInr: "15555.55",
              unrealisedGainPercent: 17.28,
              origin: "statement",
              previousAsOf: "2026-11-10",
              previousValueInr: "95000.00",
              valueChangeInr: "10555.55",
              priceChange: "3.2",
              unitChange: "100",
              activeSipCount: 0,
              monthlySipTotal: "0.00",
              historyCount: 2,
            },
            snapshots: [
              {
                id: 31,
                asOf: "2026-11-10",
                units: "1134.5678",
                price: "83.73",
                value: "95000",
                currency: "INR",
                valueInr: "95000.00",
                costInr: "85000.00",
                unrealisedGainInr: "10000.00",
                origin: "statement",
                documentId: 8,
              },
              {
                id: 32,
                asOf: "2026-12-10",
                units: "1234.5678",
                price: "85.5",
                value: "105555.55",
                currency: "INR",
                valueInr: "105555.55",
                costInr: "90000.00",
                unrealisedGainInr: "15555.55",
                origin: "statement",
                documentId: 9,
              },
            ],
            sips: [],
            matchedSipLines: [],
          });
        }

        if (url.endsWith("/api/investments/13") && method === "GET") {
          return jsonResponse({
            holding: {
              instrumentId: 13,
              kind: "stock_us",
              symbol: "MSFT",
              isin: null,
              name: "Microsoft Corp",
              currency: "USD",
              accountId: 15,
              accountName: "INDmoney US",
              asOf: "2026-12-10",
              units: "4",
              price: "420.5",
              valueInr: "142000.00",
              costInr: null,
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
            },
            snapshots: [
              {
                id: 41,
                asOf: "2026-12-10",
                units: "4",
                price: "420.5",
                value: "1682.00",
                currency: "USD",
                valueInr: "142000.00",
                costInr: null,
                unrealisedGainInr: null,
                origin: "statement",
                documentId: 10,
              },
            ],
            sips: [],
            matchedSipLines: [],
          });
        }

        throw new Error(`Unexpected fetch: ${method} ${url}`);
      }),
    );

    render(
      <QueryClientProvider client={createAppQueryClient()}>
        <MemoryRouter>
          <InvestmentsPage />
        </MemoryRouter>
      </QueryClientProvider>,
    );

    // Total portfolio sum uses exact BigInt arithmetic: 105555.55 + 110000.00 + 142000.00 = 357555.55.
    expect(await screen.findByText("₹3,57,555.55")).toBeInTheDocument();
    expect(screen.getByText(/Unrealised gain \(2 of 3 with cost\)/)).toBeInTheDocument();

    // Selecting Parag Parikh displays multi-snapshot @visx Valuation trajectory chart.
    fireEvent.click(screen.getByRole("button", { name: /Parag Parikh Flexi Cap Direct Growth/i }));
    expect(await screen.findByText("Valuation trajectory")).toBeInTheDocument();
    expect(screen.getByRole("img", { name: /Valuation chart across 2 statement snapshots/i })).toBeInTheDocument();

    // Search narrows the Holdings list to matching fund/ISIN.
    fireEvent.change(screen.getByLabelText("Search holdings"), { target: { value: "HDFC" } });
    expect(screen.getByText("1 of 2 · ₹2,15,555.55")).toBeInTheDocument();
    fireEvent.click(screen.getByRole("button", { name: "Clear search" }));
    expect(screen.getByText("2 of 2 · ₹2,15,555.55")).toBeInTheDocument();

    // Switch to US stocks -> formats unit price in USD ($420.5) cleanly.
    fireEvent.click(screen.getByRole("tab", { name: /US stocks/i }));
    expect(await screen.findByText(/At \$420\.5/i)).toBeInTheDocument();

    // Switch to empty Bonds tab -> calm EmptyState.
    fireEvent.click(screen.getByRole("tab", { name: /Bonds/i }));
    expect(await screen.findByText("No bonds imported yet")).toBeInTheDocument();
  });
});
