import { QueryClientProvider } from "@tanstack/react-query";
import { fireEvent, render, screen, waitFor, within } from "@testing-library/react";
import { MemoryRouter, Route, Routes } from "react-router";
import { describe, expect, it, vi } from "vitest";
import { createAppQueryClient } from "@/app/App";
import { LedgerFilterProvider } from "@/app/LedgerFilterContext";
import { LedgerPage } from "@/features/ledger/LedgerPage";
import { LoanPartiesPage } from "./LoanPartiesPage";

function jsonResponse(body: unknown, status = 200): Response {
  return new Response(JSON.stringify(body), {
    status,
    headers: { "Content-Type": "application/json" },
  });
}

describe("LoanPartiesPage", () => {
  it("groups loan parties, renders per-person passbook ledger, supports quick repayment & archive at zero", async () => {
    interface MockAccount {
      id: number;
      kind: string;
      name: string;
      loanGroup: string | null;
      institution: string;
      maskedIdentifier: string | null;
      currency: string;
      openingDate: string;
      openingBalance: string;
      maturityDate: string | null;
      annualRatePercent: string | null;
      principalOrInstalment: string | null;
      maturityAmount: string | null;
      matured: boolean;
      readyToArchive: boolean;
      balance: string;
      balanceAsOf: string | null;
      isSpendingAccount: boolean;
      statementDueDay: number | null;
      coveredTo: string | null;
      archived: boolean;
      canDelete: boolean;
    }

    const accounts: MockAccount[] = [
      {
        id: 1,
        kind: "clearing",
        name: "Transfers in transit",
        loanGroup: null,
        institution: "self",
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
        balance: "0.00",
        balanceAsOf: null,
        isSpendingAccount: false,
        statementDueDay: null,
        coveredTo: null,
        archived: false,
        canDelete: false,
      },
      {
        id: 10,
        kind: "cash",
        name: "Wallet Cash",
        loanGroup: null,
        institution: "self",
        maskedIdentifier: null,
        currency: "INR",
        openingDate: "2026-04-01",
        openingBalance: "5000.00",
        maturityDate: null,
        annualRatePercent: null,
        principalOrInstalment: null,
        maturityAmount: null,
        matured: false,
        readyToArchive: false,
        balance: "5000.00",
        balanceAsOf: "2026-04-01",
        isSpendingAccount: false,
        statementDueDay: null,
        coveredTo: null,
        archived: false,
        canDelete: false,
      },
      {
        id: 21,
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

    const entriesByAccount: Record<number, Array<Record<string, unknown>>> = {
      21: [
        {
          id: 501,
          entryDate: "2026-04-01",
          kind: "opening_balance",
          origin: "manual",
          description: "Opening balance",
          source: null,
          documentId: null,
          reversesEntryId: null,
          postings: [
            {
              id: 1,
              accountId: 21,
              categoryId: null,
              amount: "2500.00",
              originalAmount: null,
              originalCurrency: null,
              fxRate: null,
              bucket: "none",
              memo: null,
            },
            {
              id: 2,
              accountId: null,
              categoryId: 2,
              amount: "-2500.00",
              originalAmount: null,
              originalCurrency: null,
              fxRate: null,
              bucket: "none",
              memo: null,
            },
          ],
        },
      ],
    };

    let nextId = 30;
    let nextEntryId = 600;
    const createdPayloads: Array<Record<string, unknown>> = [];
    const patchedPayloads: Array<{ id: number; body: Record<string, unknown> }> = [];
    let deletedId: number | null = null;

    const fetchMock = vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
      const url = typeof input === "string" ? input : input instanceof Request ? input.url : String(input);
      const method = (init?.method ?? (input instanceof Request ? input.method : "GET")).toUpperCase();

      if (url.includes("/api/accounts") && method === "GET") {
        const includeArchived = url.includes("includeArchived=true");
        return jsonResponse(
          includeArchived ? accounts : accounts.filter((a) => !a.archived),
        );
      }

      if (url.endsWith("/api/categories") && method === "GET") {
        return jsonResponse([
          { id: 2, kind: "equity", name: "Opening balance", parentId: null, defaultBucket: "none", isSystem: true, archived: false },
          { id: 25, kind: "expense", name: "Gifts", parentId: null, defaultBucket: "want", isSystem: false, archived: false },
        ]);
      }

      if (url.includes("/api/entries") && method === "GET") {
        const match = /accountId=(\d+)/.exec(url);
        const accId = match ? Number(match[1]) : 0;
        return jsonResponse({ items: entriesByAccount[accId] ?? [], nextCursor: null });
      }

      if (url.endsWith("/api/accounts") && method === "POST") {
        const body = JSON.parse(
          typeof init?.body === "string" ? init.body : await (input as Request).text(),
        ) as Record<string, unknown>;
        createdPayloads.push(body);
        const created: MockAccount = {
          id: ++nextId,
          kind: String(body.kind),
          name: String(body.name),
          loanGroup: (body.loanGroup as string | null) ?? null,
          institution: String(body.institution),
          maskedIdentifier: null,
          currency: "INR",
          openingDate: String(body.openingDate),
          openingBalance: String(body.openingBalance),
          maturityDate: null,
          annualRatePercent: null,
          principalOrInstalment: null,
          maturityAmount: null,
          matured: false,
          readyToArchive: false,
          balance: String(body.openingBalance),
          balanceAsOf: String(body.openingDate),
          isSpendingAccount: false,
          statementDueDay: null,
          coveredTo: null,
          archived: false,
          canDelete: true,
        };
        accounts.push(created);
        entriesByAccount[created.id] = [];
        return jsonResponse(created, 201);
      }

      if (url.includes("/api/accounts/") && method === "PATCH") {
        const id = Number(url.split("/").pop());
        const body = JSON.parse(
          typeof init?.body === "string" ? init.body : await (input as Request).text(),
        ) as Record<string, unknown>;
        patchedPayloads.push({ id, body });
        const target = accounts.find((a) => a.id === id)!;
        if ("archived" in body) {
          target.archived = Boolean(body.archived);
        }
        if ("loanGroup" in body) {
          target.loanGroup = (body.loanGroup as string | null) ?? null;
        }
        if ("name" in body) {
          target.name = String(body.name);
        }
        return jsonResponse(target);
      }

      if (url.includes("/api/accounts/") && method === "DELETE") {
        deletedId = Number(url.split("/").pop());
        const idx = accounts.findIndex((a) => a.id === deletedId);
        if (idx >= 0) {
          accounts.splice(idx, 1);
        }
        return new Response(null, { status: 204 });
      }

      if (url.endsWith("/api/entries") && method === "POST") {
        const body = JSON.parse(
          typeof init?.body === "string" ? init.body : await (input as Request).text(),
        ) as {
          entryDate: string;
          kind: string;
          description: string;
          postings: Array<{ accountId?: number; categoryId?: number; amount: string }>;
        };
        const createdEntry = {
          id: ++nextEntryId,
          entryDate: body.entryDate,
          kind: body.kind,
          origin: "manual",
          description: body.description,
          source: null,
          documentId: null,
          reversesEntryId: null,
          postings: body.postings.map((p, idx) => ({
            id: 900 + idx,
            accountId: p.accountId ?? null,
            categoryId: p.categoryId ?? null,
            amount: p.amount,
            originalAmount: null,
            originalCurrency: null,
            fxRate: null,
            bucket: "none",
            memo: null,
          })),
        };
        for (const p of body.postings) {
          if (typeof p.accountId === "number") {
            entriesByAccount[p.accountId] = [createdEntry, ...(entriesByAccount[p.accountId] ?? [])];
            const acc = accounts.find((a) => a.id === p.accountId);
            if (acc) {
              const nextBal = Number(acc.balance) + Number(p.amount);
              acc.balance = nextBal.toFixed(2);
              acc.balanceAsOf = body.entryDate;
            }
          }
        }
        return jsonResponse(createdEntry, 201);
      }

      throw new Error(`Unexpected request: ${method} ${url}`);
    });

    vi.stubGlobal("fetch", fetchMock);

    render(
      <QueryClientProvider client={createAppQueryClient()}>
        <LedgerFilterProvider>
          <MemoryRouter initialEntries={["/loans"]}>
            <Routes>
              <Route path="/loans" element={<LoanPartiesPage />} />
              <Route path="/ledger" element={<LedgerPage />} />
            </Routes>
          </MemoryRouter>
        </LedgerFilterProvider>
      </QueryClientProvider>,
    );

    // Groups Friend loan and Family loan render, with Uncle under Family loan.
    const familySection = await screen.findByRole("region", { name: "Loan group Family loan" });
    expect(within(familySection).getByText("Uncle")).toBeInTheDocument();
    expect(within(familySection).getAllByText("₹2,500.00")).toHaveLength(2);

    // Archive is disabled for Uncle while balance is non-zero.
    const uncleRow = within(familySection).getByText("Uncle").closest("tr")!;
    expect(within(uncleRow).getByText("₹2,500.00")).toBeInTheDocument();
    expect(within(uncleRow).getByRole("button", { name: "Archive" })).toBeDisabled();

    // Add a custom group ("Colleagues") and add a person ("Rahul") under "Friend loan".
    fireEvent.click(screen.getByRole("button", { name: "Add group" }));
    fireEvent.change(screen.getByLabelText("Group name"), { target: { value: "Colleagues" } });
    fireEvent.click(screen.getByRole("button", { name: "Save group" }));
    expect(await screen.findByRole("region", { name: "Loan group Colleagues" })).toBeInTheDocument();

    const friendSection = screen.getByRole("region", { name: "Loan group Friend loan" });
    fireEvent.click(within(friendSection).getByRole("button", { name: "Add person" }));
    fireEvent.change(screen.getByLabelText("Person name"), { target: { value: "Rahul" } });
    fireEvent.click(screen.getByRole("button", { name: "Save person" }));

    await waitFor(() => {
      expect(createdPayloads).toContainEqual(
        expect.objectContaining({
          kind: "money_lent",
          name: "Rahul",
          loanGroup: "Friend loan",
          institution: "self",
        }),
      );
    });
    expect(await screen.findByRole("region", { name: "Ledger for Rahul" })).toBeInTheDocument();

    // Delete unused Rahul via More actions menu.
    const rahulRow = within(screen.getByRole("region", { name: "Loan group Friend loan" }))
      .getByText("Rahul")
      .closest("tr")!;
    fireEvent.click(within(rahulRow).getByRole("button", { name: "More actions for Rahul" }));
    fireEvent.click(screen.getByRole("menuitem", { name: "Delete" }));
    fireEvent.click(within(screen.getByRole("dialog")).getByRole("button", { name: "Delete person" }));
    await waitFor(() => {
      expect(deletedId).toBe(31);
    });

    // Open Uncle's ledger, record full cash repayment (2500.00) -> balance becomes 0.00 -> Archive succeeds.
    fireEvent.click(within(familySection).getByRole("button", { name: "Ledger" }));
    const uncleLedger = await screen.findByRole("region", { name: "Ledger for Uncle" });
    expect(await within(uncleLedger).findAllByText("Opening balance")).toHaveLength(2);
    expect(within(uncleLedger).getByText("+₹2,500.00")).toBeInTheDocument();

    fireEvent.click(within(uncleLedger).getByRole("button", { name: "Record cash / manual entry" }));
    fireEvent.change(screen.getByLabelText("Amount (₹)"), { target: { value: "2500.00" } });
    fireEvent.click(screen.getByRole("button", { name: "Post entry" }));

    await waitFor(() => {
      expect(within(uncleLedger).getByText("Settled")).toBeInTheDocument();
    });
    expect(await within(uncleLedger).findByText("Loan repaid by Uncle")).toBeInTheDocument();
    expect(within(uncleLedger).getByText("-₹2,500.00")).toBeInTheDocument();

    // Now Uncle's Archive button is enabled; click to archive.
    const updatedUncleRow = within(screen.getByRole("region", { name: "Loan group Family loan" }))
      .getByText("Uncle")
      .closest("tr")!;
    const archiveBtn = within(updatedUncleRow).getByRole("button", { name: "Archive" });
    expect(archiveBtn).toBeEnabled();
    fireEvent.click(archiveBtn);
    fireEvent.click(within(screen.getByRole("dialog")).getByRole("button", { name: "Archive" }));

    await waitFor(() => {
      expect(patchedPayloads).toContainEqual({ id: 21, body: { archived: true } });
    });

    // Uncle disappears until Show archived is toggled.
    expect(
      within(screen.getByRole("region", { name: "Loan group Family loan" })).queryByText("Uncle"),
    ).not.toBeInTheDocument();

    fireEvent.click(screen.getByLabelText("Show archived"));
    const familyAfterToggle = await screen.findByRole("region", { name: "Loan group Family loan" });
    expect(await within(familyAfterToggle).findByText("Uncle")).toBeInTheDocument();

    // Clicking Open in full Ledger navigates to /ledger filtered to Uncle.
    fireEvent.click(within(screen.getByRole("region", { name: "Loan group Family loan" })).getByRole("button", { name: "Ledger" }));
    fireEvent.click(await screen.findByRole("button", { name: "Open in full Ledger →" }));
    expect(await screen.findByRole("heading", { name: "Ledger" })).toBeInTheDocument();
  });
});
