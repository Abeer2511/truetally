import { QueryClientProvider } from "@tanstack/react-query";
import { fireEvent, render, screen, waitFor } from "@testing-library/react";
import { MemoryRouter } from "react-router";
import { describe, expect, it, vi } from "vitest";
import { createAppQueryClient } from "@/app/App";
import { TransfersPanel } from "./TransfersPanel";

function jsonResponse(body: unknown, status = 200): Response {
  return new Response(JSON.stringify(body), {
    status,
    headers: { "Content-Type": "application/json" },
  });
}

describe("TransfersPanel", () => {
  it("confirms suggested transfers, displays open loans, and pairs partial loan settlements", async () => {
    const keyOut = "b".repeat(64);
    const keyIn = "c".repeat(64);
    const keyLoanOut = "d".repeat(64);
    const keyLoanIn = "e".repeat(64);

    let transferState: "suggested" | "confirmed" = "suggested";
    let createdLinkBody: Record<string, unknown> | null = null;

    const makeLine = (
      accountId: number,
      lineKey: string,
      date: string,
      amount: string,
      direction: "D" | "C",
      description: string,
      splits: Array<{ categoryId: number | null; accountId: number | null; amount: string; bucket: string | null }> = [],
    ) => ({
      accountId,
      lineKey,
      postingDate: date,
      amount,
      direction,
      reference: "1001",
      description,
      runningBalance: "5000.00",
      channel: "upi",
      upiKind: "P2A",
      counterpartyName: "Peer",
      counterpartyVpa: "peer@oksbi",
      labelSource: "manual",
      ruleId: null,
      entryKind: splits.length > 0 ? "spend" : "transfer",
      counterpartyId: null,
      categoryId: null,
      bucket: null,
      note: null,
      decideLater: false,
      splits,
      entryId: 201,
      transferState: null,
    });

    const outLine = makeLine(10, keyOut, "2026-11-05", "5000.00", "D", "NEFT SELF MOVE");
    const inLine = makeLine(11, keyIn, "2026-11-06", "5000.00", "C", "NEFT RECEIVED");
    const loanSplitLine = makeLine(10, keyLoanOut, "2026-11-08", "1200.00", "D", "DINNER SPLIT", [
      { categoryId: 22, accountId: null, amount: "800.00", bucket: "want" },
      { categoryId: null, accountId: 12, amount: "400.00", bucket: null },
    ]);
    const repayLine = makeLine(11, keyLoanIn, "2026-11-10", "250.00", "C", "UPI FRIEND REPAY");

    const fetchMock = vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
      const url = typeof input === "string" ? input : input instanceof Request ? input.url : String(input);
      const method = (init?.method ?? (input instanceof Request ? input.method : "GET")).toUpperCase();

      if (url.includes("/api/transfers") && method === "GET") {
        return jsonResponse([
          {
            id: 7,
            kind: "own_account",
            state: transferState,
            matchedOn: "window",
            matchedAmount: null,
            from: outLine,
            to: inLine,
            waitingDays: null,
          },
        ]);
      }

      if (url.endsWith("/api/transfers/7/confirm") && method === "POST") {
        transferState = "confirmed";
        return jsonResponse({
          id: 7,
          kind: "own_account",
          state: "confirmed",
          matchedOn: "window",
          matchedAmount: null,
          from: outLine,
          to: inLine,
          waitingDays: null,
        });
      }

      if (url.endsWith("/api/transfers") && method === "POST") {
        const rawBody = input instanceof Request ? await input.clone().text() : String(init?.body ?? "{}");
        createdLinkBody = JSON.parse(rawBody);
        return jsonResponse(
          {
            id: 8,
            kind: "loan_given",
            state: "confirmed",
            matchedOn: "manual",
            matchedAmount: "250.00",
            from: loanSplitLine,
            to: repayLine,
            waitingDays: null,
          },
          201,
        );
      }

      if (url.includes("/api/accounts") && method === "GET") {
        return jsonResponse([
          {
            id: 10,
            kind: "savings",
            name: "SBI Main",
            institution: "sbi",
            maskedIdentifier: "5951",
            currency: "INR",
            openingDate: "2026-04-01",
            openingBalance: "10000.00",
            balance: "10000.00",
            balanceAsOf: "2026-11-10",
            isSpendingAccount: true,
            statementDueDay: null,
            coveredTo: "2026-11-30",
            archived: false,
          },
          {
            id: 11,
            kind: "savings",
            name: "Axis Main",
            institution: "axis",
            maskedIdentifier: "4762",
            currency: "INR",
            openingDate: "2026-04-01",
            openingBalance: "5000.00",
            balance: "10250.00",
            balanceAsOf: "2026-11-10",
            isSpendingAccount: true,
            statementDueDay: null,
            coveredTo: "2026-11-30",
            archived: false,
          },
          {
            id: 12,
            kind: "money_lent",
            name: "Rahul (Loans)",
            institution: "self",
            maskedIdentifier: null,
            currency: "INR",
            openingDate: "2026-04-01",
            openingBalance: "0.00",
            balance: "400.00",
            balanceAsOf: "2026-11-08",
            isSpendingAccount: false,
            statementDueDay: null,
            coveredTo: null,
            archived: false,
          },
        ]);
      }

      if (url.includes("/api/lines") && method === "GET") {
        return jsonResponse({ items: [outLine, inLine, loanSplitLine, repayLine], nextCursor: null });
      }

      if (url.includes("/api/entries") && method === "GET") {
        return jsonResponse({ items: [], nextCursor: null });
      }

      throw new Error(`Unexpected request: ${method} ${url}`);
    });

    vi.stubGlobal("fetch", fetchMock);

    render(
      <QueryClientProvider client={createAppQueryClient()}>
        <MemoryRouter>
          <TransfersPanel />
        </MemoryRouter>
      </QueryClientProvider>,
    );

    expect(await screen.findByText("Rahul (Loans)")).toBeInTheDocument();
    expect(await screen.findByText(/NEFT SELF MOVE/)).toBeInTheDocument();

    // Unsettled loan advances can be collapsed and expanded cleanly.
    const advancesToggle = screen.getByRole("button", { name: /Unsettled loan advances \(1\)/i });
    expect(advancesToggle).toHaveAttribute("aria-expanded", "true");
    expect(screen.getByText(/DINNER SPLIT/)).toBeInTheDocument();
    fireEvent.click(advancesToggle);
    expect(advancesToggle).toHaveAttribute("aria-expanded", "false");
    await waitFor(() => {
      expect(screen.queryByText(/DINNER SPLIT/)).not.toBeInTheDocument();
    });
    fireEvent.click(advancesToggle);
    expect(advancesToggle).toHaveAttribute("aria-expanded", "true");
    expect(await screen.findByText(/DINNER SPLIT/)).toBeInTheDocument();

    fireEvent.click(screen.getByRole("button", { name: "Confirm" }));
    expect(await screen.findByText(/Transfer confirmed/)).toBeInTheDocument();

    fireEvent.click(screen.getByRole("button", { name: "Settle" }));
    fireEvent.change(screen.getByLabelText("Search inflow lines"), {
      target: { value: "FRIEND" },
    });
    await waitFor(() => {
      const searched = fetchMock.mock.calls.some(([u]) => {
        const s = typeof u === "string" ? u : u instanceof Request ? u.url : String(u);
        return s.includes("/api/lines?") && s.includes("direction=C") && s.includes("search=FRIEND");
      });
      expect(searched).toBe(true);
    });
    fireEvent.change(screen.getByLabelText("Inflow line (Credit)"), {
      target: { value: `11:${keyLoanIn}` },
    });
    fireEvent.change(screen.getByLabelText("Matched amount (optional partial settlement)"), {
      target: { value: "250.00" },
    });
    fireEvent.click(screen.getByRole("button", { name: "Confirm link" }));

    await waitFor(() => {
      expect(createdLinkBody).toMatchObject({
        kind: "loan_given",
        matchedAmount: "250.00",
      });
    });
  });
});
