import { QueryClientProvider } from "@tanstack/react-query";
import { fireEvent, render, screen, waitFor } from "@testing-library/react";
import { MemoryRouter, Route, Routes } from "react-router";
import { describe, expect, it, vi } from "vitest";
import { createAppQueryClient } from "@/app/App";
import { LedgerFilterProvider } from "@/app/LedgerFilterContext";
import { LedgerPage } from "@/features/ledger/LedgerPage";
import { AccountsPage } from "./AccountsPage";

function jsonResponse(body: unknown, status = 200): Response {
  return new Response(JSON.stringify(body), {
    status,
    headers: { "Content-Type": "application/json" },
  });
}

describe("AccountsPage create and edit", () => {
  it("creates an account and edits its opening balance and last 4 digits", async () => {
    const accounts: Array<Record<string, unknown>> = [
      {
        id: 1,
        kind: "clearing",
        name: "Salary clearing",
        institution: "self",
        maskedIdentifier: null,
        currency: "INR",
        openingDate: "2026-01-01",
        openingBalance: "0.00",
        balance: "0.00",
        balanceAsOf: null,
        isSpendingAccount: false,
        statementDueDay: null,
        coveredTo: null,
        archived: false,
      },
    ];

    let createdPayload: Record<string, unknown> | null = null;
    let patchedPayload: Record<string, unknown> | null = null;

    const fetchMock = vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
      const url = typeof input === "string" ? input : input instanceof Request ? input.url : String(input);
      const method = (init?.method ?? (input instanceof Request ? input.method : "GET")).toUpperCase();

      if (url.includes("/api/accounts") && method === "GET") {
        return jsonResponse(accounts);
      }

      if (
        (url.endsWith("/api/fixed-deposits")
          || url.endsWith("/api/insurance-policies")
          || url.endsWith("/api/loans")
          || url.includes("/api/valuations"))
        && method === "GET"
      ) {
        return jsonResponse([]);
      }

      if (url.endsWith("/api/accounts") && method === "POST") {
        const bodyText = typeof init?.body === "string" ? init.body : await (input as Request).text();
        createdPayload = JSON.parse(bodyText) as Record<string, unknown>;
        const next = {
          id: 4,
          kind: createdPayload.kind,
          name: createdPayload.name,
          institution: createdPayload.institution,
          maskedIdentifier: createdPayload.maskedIdentifier ?? null,
          currency: createdPayload.currency ?? "INR",
          openingDate: createdPayload.openingDate,
          openingBalance: createdPayload.openingBalance,
          balance: createdPayload.openingBalance,
          balanceAsOf: createdPayload.openingDate,
          isSpendingAccount: true,
          statementDueDay: null,
          coveredTo: null,
          archived: false,
        };
        accounts.push(next);
        return jsonResponse(next, 201);
      }

      if (url.endsWith("/api/accounts/4") && method === "PATCH") {
        const bodyText = typeof init?.body === "string" ? init.body : await (input as Request).text();
        patchedPayload = JSON.parse(bodyText) as Record<string, unknown>;
        const target = accounts.find((a) => a.id === 4)!;
        target.openingBalance = patchedPayload.openingBalance;
        target.balance = patchedPayload.openingBalance;
        target.maskedIdentifier = patchedPayload.maskedIdentifier ?? target.maskedIdentifier;
        return jsonResponse(target);
      }

      throw new Error(`Unexpected request: ${method} ${url}`);
    });

    vi.stubGlobal("fetch", fetchMock);

    render(
      <QueryClientProvider client={createAppQueryClient()}>
        <MemoryRouter>
          <AccountsPage />
        </MemoryRouter>
      </QueryClientProvider>,
    );

    expect(await screen.findByText(/No personal accounts yet/i)).toBeInTheDocument();

    fireEvent.click(screen.getByRole("button", { name: "Add account" }));
    fireEvent.change(screen.getByLabelText("Account name"), { target: { value: "SBI Savings" } });
    fireEvent.change(screen.getByLabelText("Last 4 digits (optional)"), { target: { value: "5951" } });
    fireEvent.change(screen.getByLabelText(/Opening balance/), { target: { value: "22592.51" } });
    fireEvent.click(screen.getByRole("button", { name: "Save account" }));

    await waitFor(() => {
      expect(createdPayload).not.toBeNull();
    });
    expect(createdPayload).toMatchObject({
      name: "SBI Savings",
      kind: "savings",
      institution: "sbi",
      maskedIdentifier: "5951",
      openingBalance: "22592.51",
    });

    expect(await screen.findByText("SBI Savings")).toBeInTheDocument();
    expect(screen.getByText("₹22,592.51")).toBeInTheDocument();

    fireEvent.click(screen.getByRole("button", { name: "Edit" }));
    fireEvent.change(screen.getByLabelText("Opening balance"), { target: { value: "25000.00" } });
    fireEvent.click(screen.getByRole("button", { name: "Update account" }));

    await waitFor(() => {
      expect(patchedPayload).not.toBeNull();
    });
    expect(await screen.findByText("₹25,000.00")).toBeInTheDocument();
  });

  it("opens Ledger filtered to the clicked account while Edit stays on Accounts", async () => {
    const accounts = [
      {
        id: 14,
        kind: "rd",
        name: "AXIS RD",
        institution: "axis",
        maskedIdentifier: null,
        currency: "INR",
        openingDate: "2026-01-01",
        openingBalance: "0.00",
        balance: "150000.00",
        balanceAsOf: "2026-11-06",
        isSpendingAccount: false,
        statementDueDay: null,
        coveredTo: null,
        archived: false,
      },
    ];

    const entryQueries: string[] = [];

    const fetchMock = vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
      const url = typeof input === "string" ? input : input instanceof Request ? input.url : String(input);
      const method = (init?.method ?? (input instanceof Request ? input.method : "GET")).toUpperCase();

      if (url.includes("/api/accounts") && method === "GET") {
        return jsonResponse(accounts);
      }

      if (
        (url.endsWith("/api/fixed-deposits")
          || url.endsWith("/api/insurance-policies")
          || url.endsWith("/api/loans")
          || url.includes("/api/valuations"))
        && method === "GET"
      ) {
        return jsonResponse([]);
      }

      if (url.includes("/api/categories") && method === "GET") {
        return jsonResponse([]);
      }

      if (url.includes("/api/entries") && method === "GET") {
        entryQueries.push(url);
        return jsonResponse({
          items: [
            {
              id: 201,
              entryDate: "2026-11-06",
              kind: "transfer",
              origin: "derived",
              description: "RD maturity leg",
              source: null,
              documentId: null,
              reversesEntryId: null,
              postings: [
                {
                  id: 1,
                  accountId: 14,
                  categoryId: null,
                  amount: "-150000.00",
                  originalAmount: null,
                  originalCurrency: null,
                  fxRate: null,
                  bucket: "none",
                  memo: null,
                },
              ],
            },
          ],
          nextCursor: null,
        });
      }

      throw new Error(`Unexpected request: ${method} ${url}`);
    });

    vi.stubGlobal("fetch", fetchMock);

    render(
      <QueryClientProvider client={createAppQueryClient()}>
        <LedgerFilterProvider>
          <MemoryRouter initialEntries={["/accounts"]}>
            <Routes>
              <Route path="/accounts" element={<AccountsPage />} />
              <Route path="/ledger" element={<LedgerPage />} />
            </Routes>
          </MemoryRouter>
        </LedgerFilterProvider>
      </QueryClientProvider>,
    );

    const accountLink = await screen.findByRole("link", { name: "AXIS RD" });

    // Edit must not trigger navigation to Ledger.
    fireEvent.click(screen.getByRole("button", { name: "Edit" }));
    expect(screen.getByRole("heading", { name: /Edit AXIS RD/i })).toBeInTheDocument();
    fireEvent.click(screen.getByRole("button", { name: "Cancel" }));

    // Clicking the account opens Ledger filtered to that account.
    fireEvent.click(accountLink);
    expect(await screen.findByText("RD maturity leg")).toBeInTheDocument();
    expect((screen.getByLabelText("Account") as HTMLSelectElement).value).toBe("14");
    expect(entryQueries.some((u) => u.includes("accountId=14"))).toBe(true);
  });

  it("creates fixed deposit, insurance policy, and manual valuation on Accounts", async () => {
    const accounts = [
      {
        id: 10,
        kind: "fd",
        name: "SBI FD",
        institution: "sbi",
        maskedIdentifier: null,
        currency: "INR",
        openingDate: "2026-04-01",
        openingBalance: "100000.00",
        balance: "100000.00",
        balanceAsOf: "2026-04-01",
        isSpendingAccount: false,
        statementDueDay: null,
        coveredTo: null,
        archived: false,
      },
    ];
    const fds: Array<Record<string, unknown>> = [];
    const policies: Array<Record<string, unknown>> = [];
    const valuations: Array<Record<string, unknown>> = [];

    const fetchMock = vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
      const url = typeof input === "string" ? input : input instanceof Request ? input.url : String(input);
      const method = (init?.method ?? (input instanceof Request ? input.method : "GET")).toUpperCase();

      if (url.includes("/api/accounts") && method === "GET") {
        return jsonResponse(accounts);
      }
      if (url.endsWith("/api/fixed-deposits") && method === "GET") {
        return jsonResponse(fds);
      }
      if (url.endsWith("/api/fixed-deposits") && method === "POST") {
        const body = JSON.parse(typeof init?.body === "string" ? init.body : await (input as Request).text()) as Record<string, unknown>;
        const item = { id: 1, ...body, createdAt: "2026-12-11T00:00:00Z", updatedAt: "2026-12-11T00:00:00Z" };
        fds.push(item);
        return jsonResponse(item, 201);
      }
      if (url.endsWith("/api/insurance-policies") && method === "GET") {
        return jsonResponse(policies);
      }
      if (url.endsWith("/api/insurance-policies") && method === "POST") {
        const body = JSON.parse(typeof init?.body === "string" ? init.body : await (input as Request).text()) as Record<string, unknown>;
        const item = { id: 2, ...body, renewalDate: null, createdAt: "2026-12-11T00:00:00Z", updatedAt: "2026-12-11T00:00:00Z" };
        policies.push(item);
        return jsonResponse(item, 201);
      }
      if (url.endsWith("/api/loans") && method === "GET") {
        return jsonResponse([]);
      }
      if (url.includes("/api/valuations") && method === "GET") {
        return jsonResponse(valuations);
      }
      if (url.endsWith("/api/valuations") && method === "POST") {
        const body = JSON.parse(typeof init?.body === "string" ? init.body : await (input as Request).text()) as Record<string, unknown>;
        const item = {
          id: 3,
          accountId: body.accountId,
          instrumentId: null,
          instrumentName: body.instrumentName ?? null,
          instrumentKind: null,
          isin: null,
          symbol: null,
          asOf: body.asOf,
          units: null,
          price: null,
          value: body.valueInr,
          currency: "INR",
          valueInr: body.valueInr,
          fxRate: null,
          fxSource: null,
          costInr: body.costInr ?? null,
          unrealisedGainInr: "5000.00",
          origin: "manual",
          documentId: null,
          ageDays: 10,
        };
        valuations.push(item);
        return jsonResponse(item, 201);
      }

      throw new Error(`Unexpected request: ${method} ${url}`);
    });

    vi.stubGlobal("fetch", fetchMock);

    render(
      <QueryClientProvider client={createAppQueryClient()}>
        <LedgerFilterProvider>
          <MemoryRouter>
            <AccountsPage />
          </MemoryRouter>
        </LedgerFilterProvider>
      </QueryClientProvider>,
    );

    expect(await screen.findByText("SBI FD")).toBeInTheDocument();

    fireEvent.click(screen.getByRole("button", { name: "Add FD / RD" }));
    fireEvent.change(screen.getByLabelText("Account"), { target: { value: "10" } });
    fireEvent.change(screen.getByLabelText(/Principal/), { target: { value: "100000" } });
    fireEvent.click(screen.getByRole("button", { name: "Save deposit" }));
    expect(await screen.findByText("7.00%")).toBeInTheDocument();

    fireEvent.click(screen.getByRole("button", { name: "Add policy" }));
    fireEvent.change(screen.getByLabelText("Policy name"), { target: { value: "Life Shield" } });
    fireEvent.change(screen.getByLabelText("Insurer"), { target: { value: "HDFC Life" } });
    fireEvent.change(screen.getByLabelText("Sum assured"), { target: { value: "10000000" } });
    fireEvent.change(screen.getByLabelText("Premium"), { target: { value: "25000" } });
    fireEvent.click(screen.getByRole("button", { name: "Save policy" }));
    expect(await screen.findByText("Life Shield")).toBeInTheDocument();

    fireEvent.click(screen.getByRole("button", { name: "Record valuation" }));
    fireEvent.change(screen.getByLabelText("Account"), { target: { value: "10" } });
    fireEvent.change(screen.getByLabelText(/Current value/), { target: { value: "105000" } });
    fireEvent.change(screen.getByLabelText(/Cost basis/), { target: { value: "100000" } });
    fireEvent.click(screen.getByRole("button", { name: "Save valuation" }));
    expect(await screen.findByText("₹1,05,000.00")).toBeInTheDocument();
  });
});
