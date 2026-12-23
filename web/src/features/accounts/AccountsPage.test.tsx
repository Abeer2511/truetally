import { QueryClientProvider } from "@tanstack/react-query";
import { fireEvent, render, screen, waitFor, within } from "@testing-library/react";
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
    fireEvent.change(screen.getByLabelText("Last 4 digits"), { target: { value: "5951" } });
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

  it("does not render Fixed & recurring deposits and still renders insurance and manual valuations", async () => {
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
        maturityDate: "2027-04-01",
        matured: false,
        readyToArchive: false,
        balance: "100000.00",
        balanceAsOf: "2026-04-01",
        isSpendingAccount: false,
        statementDueDay: null,
        coveredTo: null,
        archived: false,
      },
    ];
    const policies: Array<Record<string, unknown>> = [];
    const valuations: Array<Record<string, unknown>> = [];

    const fetchMock = vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
      const url = typeof input === "string" ? input : input instanceof Request ? input.url : String(input);
      const method = (init?.method ?? (input instanceof Request ? input.method : "GET")).toUpperCase();

      if (url.includes("/api/accounts") && method === "GET") {
        return jsonResponse(accounts);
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
    expect(screen.queryByText(/Fixed & recurring deposits/i)).not.toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Add FD / RD" })).not.toBeInTheDocument();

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

  it("shows required maturity date for RD and hides it for savings", async () => {
    vi.stubGlobal(
      "fetch",
      vi.fn(async (input: RequestInfo | URL) => {
        const url = typeof input === "string" ? input : input instanceof Request ? input.url : String(input);
        if (url.includes("/api/accounts")) {
          return jsonResponse([]);
        }
        if (
          url.endsWith("/api/insurance-policies")
          || url.endsWith("/api/loans")
          || url.includes("/api/valuations")
        ) {
          return jsonResponse([]);
        }
        throw new Error(`Unexpected request: ${url}`);
      }),
    );

    render(
      <QueryClientProvider client={createAppQueryClient()}>
        <LedgerFilterProvider>
          <MemoryRouter>
            <AccountsPage />
          </MemoryRouter>
        </LedgerFilterProvider>
      </QueryClientProvider>,
    );

    fireEvent.click(await screen.findByRole("button", { name: "Add account" }));
    expect(screen.queryByLabelText("Maturity date")).not.toBeInTheDocument();

    fireEvent.change(screen.getByLabelText("Kind"), { target: { value: "rd" } });
    const maturityInput = screen.getByLabelText("Maturity date") as HTMLInputElement;
    expect(maturityInput).toBeInTheDocument();
    expect(maturityInput).toBeRequired();
    expect(screen.getByText(/A renewed deposit is a new account/i)).toBeInTheDocument();

    fireEvent.change(screen.getByLabelText("Kind"), { target: { value: "savings" } });
    expect(screen.queryByLabelText("Maturity date")).not.toBeInTheDocument();
  });

  it("renders maturity badges, confirms archiving, handles 409 balance error, and toggles Show archived", async () => {
    const activeAccounts = [
      {
        id: 21,
        kind: "rd",
        name: "Ready RD",
        institution: "axis",
        maskedIdentifier: null,
        currency: "INR",
        openingDate: "2025-10-01",
        openingBalance: "0.00",
        maturityDate: "2026-10-01",
        matured: true,
        readyToArchive: true,
        balance: "0.00",
        balanceAsOf: "2026-10-01",
        isSpendingAccount: false,
        statementDueDay: null,
        coveredTo: null,
        archived: false,
      },
      {
        id: 22,
        kind: "fd",
        name: "Matured FD",
        institution: "sbi",
        maskedIdentifier: null,
        currency: "INR",
        openingDate: "2025-10-01",
        openingBalance: "50000.00",
        maturityDate: "2026-10-01",
        matured: true,
        readyToArchive: false,
        balance: "50000.00",
        balanceAsOf: "2025-10-01",
        isSpendingAccount: false,
        statementDueDay: null,
        coveredTo: null,
        archived: false,
      },
    ];
    const archivedAccount = {
      id: 23,
      kind: "rd",
      name: "Old RD",
      institution: "axis",
      maskedIdentifier: null,
      currency: "INR",
      openingDate: "2024-01-01",
      openingBalance: "0.00",
      maturityDate: "2025-01-01",
      matured: false,
      readyToArchive: false,
      balance: "0.00",
      balanceAsOf: "2025-01-01",
      isSpendingAccount: false,
      statementDueDay: null,
      coveredTo: null,
      archived: true,
    };

    const getUrls: string[] = [];
    const patchCalls: Array<{ id: number; body: Record<string, unknown> }> = [];

    const fetchMock = vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
      const url = typeof input === "string" ? input : input instanceof Request ? input.url : String(input);
      const method = (init?.method ?? (input instanceof Request ? input.method : "GET")).toUpperCase();

      if (url.includes("/api/accounts") && method === "GET") {
        getUrls.push(url);
        return jsonResponse(
          url.includes("includeArchived=true") ? [...activeAccounts, archivedAccount] : activeAccounts,
        );
      }

      if (
        (url.endsWith("/api/insurance-policies")
          || url.endsWith("/api/loans")
          || url.includes("/api/valuations"))
        && method === "GET"
      ) {
        return jsonResponse([]);
      }

      if (url.includes("/api/accounts/") && method === "PATCH") {
        const id = Number(url.split("/").pop());
        const body = JSON.parse(typeof init?.body === "string" ? init.body : await (input as Request).text()) as Record<string, unknown>;
        patchCalls.push({ id, body });

        if (id === 22 && body.archived === true) {
          return jsonResponse(
            {
              type: "about:blank",
              title: "Balance is not zero",
              status: 409,
              code: "account_balance_not_zero",
              detail: "This account still has money in it. Label the transactions that empty it (for a matured deposit, split the maturity credit between this account and Interest), then archive it.",
            },
            409,
          );
        }

        const target = activeAccounts.find((a) => a.id === id)!;
        const updated = { ...target, archived: Boolean(body.archived) };
        return jsonResponse(updated, 200);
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

    expect(await screen.findByText("Ready to archive")).toBeInTheDocument();
    expect(screen.getByText("Matured, balance left")).toBeInTheDocument();
    expect(screen.getByText("Label the maturity credit first")).toBeInTheDocument();

    // Turning toggle on opens confirmation dialog; Cancel sends no PATCH.
    const editButtons = screen.getAllByRole("button", { name: "Edit" });
    fireEvent.click(editButtons[0]);
    const archiveSwitch = screen.getByRole("switch", { name: "Archived" }) as HTMLInputElement;
    expect(archiveSwitch.checked).toBe(false);
    fireEvent.click(archiveSwitch);

    expect(screen.getByRole("dialog")).toHaveTextContent("Archive Ready RD?");
    fireEvent.click(within(screen.getByRole("dialog")).getByRole("button", { name: "Cancel" }));
    expect(screen.queryByRole("dialog")).not.toBeInTheDocument();
    expect(patchCalls.length).toBe(0);

    // Confirming Archive sends PATCH { archived: true }.
    fireEvent.click(screen.getByRole("switch", { name: "Archived" }));
    fireEvent.click(screen.getByRole("button", { name: "Archive" }));
    await waitFor(() => {
      expect(patchCalls).toContainEqual({ id: 21, body: { archived: true } });
    });

    // 409 on non-zero balance shows detail and leaves toggle off.
    fireEvent.click(screen.getAllByRole("button", { name: "Edit" })[1]);
    fireEvent.click(screen.getByRole("switch", { name: "Archived" }));
    fireEvent.click(screen.getByRole("button", { name: "Archive" }));

    expect(await screen.findByRole("alert")).toHaveTextContent(
      "This account still has money in it.",
    );
    expect((screen.getByRole("switch", { name: "Archived" }) as HTMLInputElement).checked).toBe(false);

    // Toggling Show archived re-queries with includeArchived=true and shows Archived badge.
    fireEvent.click(screen.getByLabelText("Show archived"));
    await waitFor(() => {
      expect(getUrls.some((u) => u.includes("includeArchived=true"))).toBe(true);
    });
    const oldRdHeading = await screen.findByText("Old RD");
    const oldRdRow = oldRdHeading.closest("tr")!;
    expect(within(oldRdRow).getByText("Archived")).toBeInTheDocument();
  });

  it("supports card-first add form, Deposits grouping, Status column, row Archive menu, and deposit Roll over", async () => {
    const createdPayloads: Record<string, unknown>[] = [];
    const archivedPayloads: Array<{ id: number; body: Record<string, unknown> }> = [];

    const seededAccounts = [
      {
        id: 1,
        kind: "savings",
        name: "SBI Main",
        institution: "sbi",
        maskedIdentifier: "5951",
        currency: "INR",
        openingDate: "2026-04-01",
        maturityDate: null,
        annualRatePercent: null,
        principalOrInstalment: null,
        maturityAmount: null,
        matured: false,
        readyToArchive: false,
        openingBalance: "25000.00",
        balance: "25000.00",
        balanceAsOf: "2026-10-31",
        coveredTo: "2026-10-31",
        isSpendingAccount: true,
        statementDueDay: null,
        archived: false,
      },
      {
        id: 2,
        kind: "fd",
        name: "HDFC FD",
        institution: "sbi",
        maskedIdentifier: null,
        currency: "INR",
        openingDate: "2026-04-01",
        maturityDate: "2027-04-01",
        annualRatePercent: "7.2500",
        principalOrInstalment: "100000.00",
        maturityAmount: "107449.00",
        matured: false,
        readyToArchive: false,
        openingBalance: "0.00",
        balance: "100000.00",
        balanceAsOf: "2026-10-31",
        coveredTo: null,
        isSpendingAccount: false,
        statementDueDay: null,
        archived: false,
      },
    ];

    vi.stubGlobal(
      "fetch",
      vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
        const url = typeof input === "string" ? input : input instanceof Request ? input.url : String(input);
        const method = (init?.method ?? (input instanceof Request ? input.method : "GET")).toUpperCase();

        if (url.includes("/api/accounts") && method === "GET") {
          return jsonResponse(seededAccounts);
        }

        if (
          (url.includes("/api/fixed-deposits")
            || url.includes("/api/insurance-policies")
            || url.includes("/api/loans")
            || url.includes("/api/valuations"))
          && method === "GET"
        ) {
          return jsonResponse([]);
        }

        if (url.endsWith("/api/accounts") && method === "POST") {
          const text = typeof init?.body === "string" ? init.body : await (input as Request).text();
          const body = JSON.parse(text) as Record<string, unknown>;
          createdPayloads.push(body);
          return jsonResponse(
            {
              id: 99,
              kind: body.kind,
              name: body.name,
              institution: body.institution,
              maskedIdentifier: body.maskedIdentifier ?? null,
              currency: body.currency ?? "INR",
              openingDate: body.openingDate,
              maturityDate: body.maturityDate ?? null,
              annualRatePercent: body.annualRatePercent ?? null,
              principalOrInstalment: body.principalOrInstalment ?? null,
              maturityAmount: body.maturityAmount ?? null,
              matured: false,
              readyToArchive: false,
              openingBalance: body.openingBalance,
              balance: body.openingBalance,
              balanceAsOf: null,
              coveredTo: null,
              isSpendingAccount: body.kind === "credit_card",
              statementDueDay: body.statementDueDay ?? null,
              archived: false,
            },
            201,
          );
        }

        if (url.includes("/api/accounts/") && method === "PATCH") {
          const id = Number(url.split("/").pop());
          const text = typeof init?.body === "string" ? init.body : await (input as Request).text();
          const body = JSON.parse(text) as Record<string, unknown>;
          archivedPayloads.push({ id, body });
          return jsonResponse({ ...seededAccounts[0], archived: Boolean(body.archived) });
        }

        throw new Error(`Unexpected request: ${method} ${url}`);
      }),
    );

    render(
      <QueryClientProvider client={createAppQueryClient()}>
        <LedgerFilterProvider>
          <MemoryRouter>
            <AccountsPage />
          </MemoryRouter>
        </LedgerFilterProvider>
      </QueryClientProvider>,
    );

    // Deposits section is grouped separately below main accounts.
    expect(await screen.findByRole("heading", { name: "Deposits" })).toBeInTheDocument();
    expect(screen.getByText(/7\.2500% p\.a\./)).toBeInTheDocument();

    // Row actions menu triggers Archive confirmation directly without entering Edit.
    fireEvent.click(screen.getByRole("button", { name: "Actions for SBI Main" }));
    fireEvent.click(screen.getByRole("menuitem", { name: "Archive" }));
    expect(screen.getByRole("dialog")).toHaveTextContent("Archive SBI Main?");
    fireEvent.click(within(screen.getByRole("dialog")).getByRole("button", { name: "Archive" }));
    await waitFor(() => {
      expect(archivedPayloads).toContainEqual({ id: 1, body: { archived: true } });
    });

    // Roll over on HDFC FD pre-fills a new renewed deposit with 0.00 openingBalance and copied rate/maturityAmount.
    fireEvent.click(screen.getByRole("button", { name: "Actions for HDFC FD" }));
    fireEvent.click(screen.getByRole("menuitem", { name: "Roll over" }));
    expect((screen.getByLabelText("Account name") as HTMLInputElement).value).toBe("HDFC FD (renewed)");
    expect((screen.getByLabelText("Opening date") as HTMLInputElement).value).toBe("2027-04-01");
    expect((screen.getByLabelText(/Opening balance/) as HTMLInputElement).value).toBe("0");
    expect((document.getElementById("acc-opening-balance-paisa") as HTMLInputElement).value).toBe("00");
    expect((screen.getByLabelText(/Annual interest rate/) as HTMLInputElement).value).toBe("7.2500");
    expect((screen.getByLabelText(/Principal/) as HTMLInputElement).value).toBe("1,07,449");
    expect((document.getElementById("acc-principal-paisa") as HTMLInputElement).value).toBe("00");
    fireEvent.click(screen.getByRole("button", { name: "Cancel" }));

    // Card-first add form computes negative openingBalance from You owe and openingDate = firstStatementStartsOn - 1 day.
    fireEvent.click(screen.getByRole("button", { name: "Add account" }));
    fireEvent.change(screen.getByLabelText("Account name"), { target: { value: "SBI Pulse" } });
    fireEvent.change(screen.getByLabelText("Kind"), { target: { value: "credit_card" } });
    fireEvent.change(screen.getByLabelText("Institution"), { target: { value: "sbi_card" } });
    fireEvent.change(screen.getByLabelText("Last 4 digits"), { target: { value: "7732" } });
    fireEvent.change(screen.getByLabelText("First statement starts on"), {
      target: { value: "2026-07-09" },
    });
    fireEvent.change(screen.getByLabelText("You owe (₹)"), { target: { value: "9782.51" } });
    fireEvent.click(screen.getByRole("button", { name: "Save account" }));

    await waitFor(() => {
      expect(createdPayloads.length).toBe(1);
    });
    expect(createdPayloads[0]).toMatchObject({
      kind: "credit_card",
      name: "SBI Pulse",
      institution: "sbi_card",
      maskedIdentifier: "7732",
      openingDate: "2026-07-08",
      openingBalance: "-9782.51",
    });
  });

  it("edits opening start date and setup fields on unused accounts, deletes unused accounts, and locks used setup fields", async () => {
    let deletedAccountId: number | null = null;
    const patchedCalls: Array<{ id: number; body: Record<string, unknown> }> = [];
    const accounts: Array<Record<string, unknown>> = [
      {
        id: 20,
        kind: "savings",
        name: "Wrong Mistake Account",
        institution: "sbi",
        maskedIdentifier: "1234",
        currency: "INR",
        openingDate: "2026-11-01",
        openingBalance: "5000.00",
        maturityDate: null,
        annualRatePercent: null,
        principalOrInstalment: null,
        maturityAmount: null,
        matured: false,
        readyToArchive: false,
        balance: "5000.00",
        balanceAsOf: "2026-11-01",
        isSpendingAccount: true,
        statementDueDay: null,
        coveredTo: null,
        archived: false,
        canDelete: true,
      },
      {
        id: 21,
        kind: "savings",
        name: "Used Account",
        institution: "axis",
        maskedIdentifier: "5678",
        currency: "INR",
        openingDate: "2026-04-01",
        openingBalance: "1000.00",
        maturityDate: null,
        annualRatePercent: null,
        principalOrInstalment: null,
        maturityAmount: null,
        matured: false,
        readyToArchive: false,
        balance: "900.00",
        balanceAsOf: "2026-10-05",
        isSpendingAccount: true,
        statementDueDay: null,
        coveredTo: "2026-10-31",
        archived: false,
        canDelete: false,
      },
    ];

    vi.stubGlobal(
      "fetch",
      vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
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

        if (url.includes("/api/accounts/") && method === "PATCH") {
          const id = Number(url.split("/").pop());
          const body = JSON.parse(
            typeof init?.body === "string" ? init.body : await (input as Request).text(),
          ) as Record<string, unknown>;
          patchedCalls.push({ id, body });
          const target = accounts.find((a) => a.id === id)!;
          Object.assign(target, body, {
            maskedIdentifier: body.maskedIdentifier === "" ? null : (body.maskedIdentifier ?? target.maskedIdentifier),
          });
          return jsonResponse(target);
        }

        if (url.endsWith("/api/accounts/20") && method === "DELETE") {
          deletedAccountId = 20;
          const idx = accounts.findIndex((a) => a.id === 20);
          if (idx >= 0) {
            accounts.splice(idx, 1);
          }
          return new Response(null, { status: 204 });
        }

        throw new Error(`Unexpected request: ${method} ${url}`);
      }),
    );

    render(
      <QueryClientProvider client={createAppQueryClient()}>
        <LedgerFilterProvider>
          <MemoryRouter>
            <AccountsPage />
          </MemoryRouter>
        </LedgerFilterProvider>
      </QueryClientProvider>,
    );

    expect(await screen.findByText("Wrong Mistake Account")).toBeInTheDocument();
    expect(screen.getByText("Used Account")).toBeInTheDocument();

    // Used account: Kind/Institution/Currency are disabled, no Delete action, Opening date IS editable.
    const usedRow = screen.getByText("Used Account").closest("tr")!;
    fireEvent.click(within(usedRow).getByRole("button", { name: "Edit" }));
    expect(screen.getByLabelText("Kind")).toBeDisabled();
    expect(screen.getByLabelText("Institution")).toBeDisabled();
    expect(screen.getByLabelText("Currency")).toBeDisabled();
    expect(screen.queryByRole("button", { name: "Delete account" })).not.toBeInTheDocument();
    fireEvent.change(screen.getByLabelText("Opening date"), { target: { value: "2026-03-15" } });
    fireEvent.click(screen.getByRole("button", { name: "Update account" }));
    await waitFor(() => {
      expect(patchedCalls).toContainEqual(
        expect.objectContaining({
          id: 21,
          body: expect.objectContaining({ openingDate: "2026-03-15" }),
        }),
      );
    });

    // Unused account: setup fields are editable, last 4 cannot be cleared on required kinds, and Delete removes the account.
    const unusedRow = screen.getByText("Wrong Mistake Account").closest("tr")!;
    fireEvent.click(within(unusedRow).getByRole("button", { name: "Edit" }));
    expect(screen.getByLabelText("Kind")).not.toBeDisabled();
    fireEvent.change(screen.getByLabelText("Account name"), { target: { value: "Fixed Mistake Card" } });
    fireEvent.change(screen.getByLabelText("Kind"), { target: { value: "credit_card" } });
    fireEvent.change(screen.getByLabelText("Institution"), { target: { value: "sbi_card" } });
    fireEvent.change(screen.getByLabelText("Last 4 digits"), { target: { value: "" } });
    fireEvent.change(screen.getByLabelText("First statement starts on"), {
      target: { value: "2026-10-06" },
    });
    fireEvent.change(screen.getByLabelText(/Amount owed before first statement/), {
      target: { value: "1200.00" },
    });
    const editForm = screen.getByLabelText("Edit account").querySelector("form")!;
    fireEvent.submit(editForm);
    expect(
      await screen.findByText(/Last 4 digits are required for savings, credit card, FD, RD, and loan accounts\./i),
    ).toBeInTheDocument();

    fireEvent.change(screen.getByLabelText("Last 4 digits"), { target: { value: "4321" } });
    fireEvent.click(screen.getByRole("button", { name: "Update account" }));

    await waitFor(() => {
      expect(patchedCalls).toContainEqual({
        id: 20,
        body: {
          name: "Fixed Mistake Card",
          kind: "credit_card",
          institution: "sbi_card",
          maskedIdentifier: "4321",
          openingDate: "2026-10-05",
          openingBalance: "-1200.00",
          statementDueDay: null,
        },
      });
    });

    fireEvent.click(await screen.findByRole("button", { name: "Actions for Fixed Mistake Card" }));
    fireEvent.click(screen.getByRole("menuitem", { name: "Delete" }));
    expect(screen.getByRole("dialog")).toHaveTextContent("Delete Fixed Mistake Card?");
    fireEvent.click(within(screen.getByRole("dialog")).getByRole("button", { name: "Delete account" }));

    await waitFor(() => {
      expect(deletedAccountId).toBe(20);
    });
    await waitFor(() => {
      expect(screen.queryByText("Fixed Mistake Card")).not.toBeInTheDocument();
    });
  });

  it("requires last 4 digits for savings/card/fd/rd/loan and leaves it optional for cash, surfacing duplicate 409 errors", async () => {
    const accounts: Array<Record<string, unknown>> = [];

    vi.stubGlobal(
      "fetch",
      vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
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
          const body = JSON.parse(
            typeof init?.body === "string" ? init.body : await (input as Request).text(),
          ) as Record<string, unknown>;
          if (body.institution === "sbi" && body.maskedIdentifier === "1234") {
            return new Response(
              JSON.stringify({
                title: "Duplicate last 4 digits",
                detail:
                  'An archived SBI account ("SBI Old") already uses last 4 digits 1234. Unarchive it instead of creating a duplicate.',
                code: "conflict",
              }),
              { status: 409, headers: { "Content-Type": "application/problem+json" } },
            );
          }
          const created = {
            id: 50,
            kind: body.kind,
            name: body.name,
            institution: body.institution,
            maskedIdentifier: body.maskedIdentifier ?? null,
            currency: body.currency ?? "INR",
            openingDate: body.openingDate,
            openingBalance: body.openingBalance,
            maturityDate: null,
            annualRatePercent: null,
            principalOrInstalment: null,
            maturityAmount: null,
            matured: false,
            readyToArchive: false,
            balance: body.openingBalance,
            balanceAsOf: body.openingDate,
            isSpendingAccount: false,
            statementDueDay: null,
            coveredTo: null,
            archived: false,
            canDelete: true,
          };
          accounts.push(created);
          return jsonResponse(created, 201);
        }

        throw new Error(`Unexpected request: ${method} ${url}`);
      }),
    );

    render(
      <QueryClientProvider client={createAppQueryClient()}>
        <LedgerFilterProvider>
          <MemoryRouter>
            <AccountsPage />
          </MemoryRouter>
        </LedgerFilterProvider>
      </QueryClientProvider>,
    );

    expect(await screen.findByText(/No personal accounts yet/i)).toBeInTheDocument();
    fireEvent.click(screen.getByRole("button", { name: "Add account" }));

    // Savings requires Last 4 digits (no "(optional)" label, blocks submit when blank).
    fireEvent.change(screen.getByLabelText("Account name"), { target: { value: "SBI Savings Dup" } });
    const addForm = screen.getByLabelText("Add account").querySelector("form")!;
    fireEvent.submit(addForm);
    expect(
      await screen.findByText(/Last 4 digits are required for savings, credit card, FD, RD, and loan accounts\./i),
    ).toBeInTheDocument();

    // Entering colliding digits surfaces the API's 409 archived-account hint.
    fireEvent.change(screen.getByLabelText("Last 4 digits"), { target: { value: "1234" } });
    fireEvent.submit(addForm);
    expect(
      await screen.findByText(/An archived SBI account \("SBI Old"\) already uses last 4 digits 1234\./i),
    ).toBeInTheDocument();

    // Cash keeps Last 4 digits optional and succeeds without them.
    fireEvent.change(screen.getByLabelText("Kind"), { target: { value: "cash" } });
    fireEvent.change(screen.getByLabelText("Account name"), { target: { value: "Home Cash" } });
    fireEvent.change(screen.getByLabelText("Last 4 digits (optional)"), { target: { value: "" } });
    fireEvent.submit(addForm);
    expect(await screen.findByText("Home Cash")).toBeInTheDocument();
  });

  it("excludes money_lent accounts from the main Accounts table and shows a compact Loan parties summary link", async () => {
    const accounts = [
      {
        id: 10,
        kind: "savings",
        name: "SBI Savings",
        loanGroup: null,
        institution: "sbi",
        maskedIdentifier: "5951",
        currency: "INR",
        openingDate: "2026-04-01",
        openingBalance: "10000.00",
        maturityDate: null,
        annualRatePercent: null,
        principalOrInstalment: null,
        maturityAmount: null,
        matured: false,
        readyToArchive: false,
        balance: "10000.00",
        balanceAsOf: "2026-10-01",
        isSpendingAccount: true,
        statementDueDay: null,
        coveredTo: "2026-10-31",
        archived: false,
        canDelete: false,
      },
      {
        id: 21,
        kind: "money_lent",
        name: "Rahul",
        loanGroup: "Friend loan",
        institution: "self",
        maskedIdentifier: null,
        currency: "INR",
        openingDate: "2026-04-01",
        openingBalance: "1500.00",
        maturityDate: null,
        annualRatePercent: null,
        principalOrInstalment: null,
        maturityAmount: null,
        matured: false,
        readyToArchive: false,
        balance: "1500.00",
        balanceAsOf: "2026-04-01",
        isSpendingAccount: false,
        statementDueDay: null,
        coveredTo: null,
        archived: false,
        canDelete: false,
      },
      {
        id: 22,
        kind: "money_lent",
        name: "Uncle",
        loanGroup: "Family loan",
        institution: "self",
        maskedIdentifier: null,
        currency: "INR",
        openingDate: "2026-04-01",
        openingBalance: "2500.00",
        maturityDate: null,
        annualRatePercent: null,
        principalOrInstalment: null,
        maturityAmount: null,
        matured: false,
        readyToArchive: false,
        balance: "2500.00",
        balanceAsOf: "2026-04-01",
        isSpendingAccount: false,
        statementDueDay: null,
        coveredTo: null,
        archived: false,
        canDelete: false,
      },
    ];

    vi.stubGlobal(
      "fetch",
      vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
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
        throw new Error(`Unexpected request: ${method} ${url}`);
      }),
    );

    render(
      <QueryClientProvider client={createAppQueryClient()}>
        <LedgerFilterProvider>
          <MemoryRouter>
            <AccountsPage />
          </MemoryRouter>
        </LedgerFilterProvider>
      </QueryClientProvider>,
    );

    expect(await screen.findByText("SBI Savings")).toBeInTheDocument();
    expect(screen.queryByText("Rahul")).not.toBeInTheDocument();
    expect(screen.queryByText("Uncle")).not.toBeInTheDocument();
    expect(screen.getByText("Loan parties")).toBeInTheDocument();
    expect(screen.getByText(/2 active people/i)).toBeInTheDocument();
    expect(screen.getByText("₹4,000.00")).toBeInTheDocument();
    expect(screen.getByRole("link", { name: /Manage loan parties/i })).toHaveAttribute("href", "/loans");
  });
});
