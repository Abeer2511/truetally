import { QueryClientProvider } from "@tanstack/react-query";
import { fireEvent, render, screen, waitFor, within } from "@testing-library/react";
import { MemoryRouter } from "react-router";
import { describe, expect, it, vi } from "vitest";
import { createAppQueryClient } from "@/app/App";
import { LedgerFilterProvider } from "@/app/LedgerFilterContext";
import { LinesPage } from "./LinesPage";

function jsonResponse(body: unknown, status = 200): Response {
  return new Response(JSON.stringify(body), {
    status,
    headers: { "Content-Type": "application/json" },
  });
}

describe("LinesPage", () => {
  it("filters lines, labels a single line, saves splits, bulk labels, and clears a manual label", async () => {
    const key1 = "1".repeat(64);
    const key2 = "2".repeat(64);

    let line1State = {
      accountId: 10,
      lineKey: key1,
      postingDate: "2026-10-10",
      amount: "1000.00",
      direction: "D" as const,
      reference: "1001",
      description: "UPI/DR/1001/MART/Groceries",
      runningBalance: "9000.00",
      channel: "upi" as const,
      upiKind: "P2M" as const,
      counterpartyName: "MART",
      counterpartyVpa: "mart@oksbi",
      labelSource: "none" as "none" | "manual",
      ruleId: null,
      entryKind: "unclassified" as "unclassified" | "spend",
      counterpartyId: null,
      categoryId: null as number | null,
      bucket: null as "need" | "want" | null,
      note: null as string | null,
      decideLater: false,
      splits: [] as Array<{ categoryId: number | null; accountId: number | null; amount: string; bucket: string | null }>,
      entryId: 501,
      transferState: null,
    };

    const line2State = {
      accountId: 10,
      lineKey: key2,
      postingDate: "2026-10-12",
      amount: "450.00",
      direction: "D" as const,
      reference: "1002",
      description: "UPI/DR/1002/CAFE/Lunch",
      runningBalance: "8550.00",
      channel: "upi" as const,
      upiKind: "P2M" as const,
      counterpartyName: "CAFE",
      counterpartyVpa: "cafe@oksbi",
      labelSource: "none" as "none" | "manual",
      ruleId: null,
      entryKind: "unclassified" as "unclassified" | "spend",
      counterpartyId: null,
      categoryId: null as number | null,
      bucket: null as "need" | "want" | null,
      note: null as string | null,
      decideLater: false,
      splits: [],
      entryId: 502,
      transferState: null,
    };

    let lastSetPayload: Record<string, unknown> | null = null;
    let lastBulkPayload: Record<string, unknown> | null = null;

    const fetchMock = vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
      const url = typeof input === "string" ? input : input instanceof Request ? input.url : String(input);
      const method = (init?.method ?? (input instanceof Request ? input.method : "GET")).toUpperCase();

      if (url.includes("/api/accounts") && method === "GET") {
        return jsonResponse([
          {
            id: 10,
            kind: "savings",
            name: "SBI Savings",
            institution: "sbi",
            maskedIdentifier: "5951",
            currency: "INR",
            openingDate: "2026-04-01",
            openingBalance: "10000.00",
            balance: "8550.00",
            balanceAsOf: "2026-10-31",
            coveredTo: "2026-10-31",
            isSpendingAccount: true,
            statementDueDay: null,
            archived: false,
          },
          {
            id: 14,
            kind: "money_lent",
            name: "Friend Split",
            institution: "self",
            maskedIdentifier: null,
            currency: "INR",
            openingDate: "2026-04-01",
            openingBalance: "0.00",
            balance: "0.00",
            balanceAsOf: null,
            coveredTo: null,
            isSpendingAccount: false,
            statementDueDay: null,
            archived: false,
          },
        ]);
      }

      if (url.endsWith("/api/categories") && method === "GET") {
        return jsonResponse([
          { id: 11, kind: "expense", name: "Groceries", parentId: null, defaultBucket: "need", isSystem: false, archived: false },
          { id: 22, kind: "expense", name: "Dining out", parentId: null, defaultBucket: "want", isSystem: false, archived: false },
        ]);
      }

      if (url.includes("/api/lines?") && method === "GET") {
        const items = url.includes("labelState=unlabelled")
          ? [line1State, line2State].filter((l) => l.labelSource === "none")
          : [line1State, line2State];
        return jsonResponse({ items, nextCursor: null });
      }

      if (url.endsWith(`/api/lines/10/${key1}/label`) && method === "PUT") {
        const bodyText = typeof init?.body === "string" ? init.body : await (input as Request).text();
        const parsed = JSON.parse(bodyText) as Record<string, unknown>;
        lastSetPayload = parsed;
        line1State = {
          ...line1State,
          labelSource: "manual",
          entryKind: "spend",
          categoryId: (parsed.categoryId as number | null) ?? null,
          bucket: (parsed.bucket as "need" | "want" | null) ?? null,
          splits: (parsed.splits as typeof line1State.splits) ?? [],
        };
        return jsonResponse(line1State);
      }

      if (url.endsWith(`/api/lines/10/${key1}/label`) && method === "DELETE") {
        line1State = {
          ...line1State,
          labelSource: "none",
          entryKind: "unclassified",
          categoryId: null,
          bucket: null,
          splits: [],
        };
        return jsonResponse(line1State);
      }

      if (url.endsWith("/api/labels/bulk") && method === "POST") {
        const bodyText = typeof init?.body === "string" ? init.body : await (input as Request).text();
        lastBulkPayload = JSON.parse(bodyText);
        line2State.labelSource = "manual";
        line2State.entryKind = "spend";
        line2State.categoryId = 22;
        return jsonResponse({ updated: 1 });
      }

      throw new Error(`Unexpected request: ${method} ${url}`);
    });

    vi.stubGlobal("fetch", fetchMock);

    render(
      <QueryClientProvider client={createAppQueryClient()}>
        <MemoryRouter>
          <LinesPage />
        </MemoryRouter>
      </QueryClientProvider>,
    );

    expect(await screen.findByText("UPI/DR/1001/MART/Groceries")).toBeInTheDocument();
    expect(screen.getByText("-₹1,000.00")).toBeInTheDocument();

    // Open row 2's label editor inline directly below row 2, then close it.
    const row2 = screen.getByText("UPI/DR/1002/CAFE/Lunch").closest("tr")!;
    const labelButtons = screen.getAllByRole("button", { name: "Label" });
    fireEvent.click(labelButtons[1]);

    const editorRegion = screen.getByRole("region", { name: "Edit line label" });
    expect(row2.nextElementSibling).toContainElement(editorRegion);

    // Single-label Transfer lets user pick a Target account (e.g. money_lent) directly.
    fireEvent.change(screen.getByLabelText("Entry kind"), { target: { value: "transfer" } });
    fireEvent.change(screen.getByLabelText("Target account (optional)"), { target: { value: "14" } });
    expect((screen.getByLabelText("Target account (optional)") as HTMLSelectElement).value).toBe("14");
    fireEvent.click(screen.getByRole("button", { name: "Cancel" }));

    // Open row 1 inline -> switch to split -> verify sum enforcement + save splits.
    fireEvent.click(screen.getAllByRole("button", { name: "Label" })[0]);

    fireEvent.click(screen.getByRole("button", { name: "Split line" }));
    const amount1 = screen.getByLabelText("Split 1 amount");
    const amount2 = screen.getByLabelText("Split 2 amount");
    const category2 = screen.getByLabelText("Split 2 category");

    fireEvent.change(amount1, { target: { value: "600.00" } });
    fireEvent.change(category2, { target: { value: "22" } });
    fireEvent.change(amount2, { target: { value: "300.00" } });

    expect(screen.getByRole("button", { name: "Save splits" })).toBeDisabled();

    fireEvent.change(amount2, { target: { value: "400.00" } });
    expect(screen.getByRole("button", { name: "Save splits" })).toBeEnabled();
    fireEvent.click(screen.getByRole("button", { name: "Save splits" }));

    await waitFor(() => {
      expect(lastSetPayload).not.toBeNull();
    });
    expect(lastSetPayload!.splits).toHaveLength(2);
    expect(await screen.findByText("Split (2)")).toBeInTheDocument();

    // Select second line and apply bulk label.
    const checkbox2 = screen.getByLabelText("Select line UPI/DR/1002/CAFE/Lunch");
    fireEvent.click(checkbox2);
    fireEvent.click(screen.getByRole("button", { name: "Apply to selected" }));
    await waitFor(() => {
      expect(lastBulkPayload).not.toBeNull();
    });
    expect(await screen.findByText("Updated 1 line(s).")).toBeInTheDocument();

    // Unlabel manual label on line 1.
    const unlabelButtons = screen.getAllByRole("button", { name: "Unlabel" });
    fireEvent.click(unlabelButtons[0]);
    expect(await screen.findByText(/Cleared manual label/)).toBeInTheDocument();

    // Multi-account, polarity, amount range, sorting, and chained && / || search filters update query params.
    fireEvent.click(screen.getByRole("button", { name: "Filter accounts" }));
    fireEvent.click(screen.getByLabelText("SBI Savings"));
    fireEvent.change(screen.getByLabelText("Polarity"), { target: { value: "D" } });
    fireEvent.change(screen.getByLabelText("Min amount"), { target: { value: "100" } });
    fireEvent.change(screen.getByLabelText("Max amount"), { target: { value: "1500.00" } });
    fireEvent.change(screen.getByLabelText("Search narration or VPA"), { target: { value: "MART" } });
    fireEvent.click(screen.getByRole("button", { name: "Add contains term" }));
    fireEvent.change(screen.getByLabelText("Chain operator 1"), { target: { value: "or" } });
    fireEvent.change(screen.getByLabelText("Search term 2"), { target: { value: "CAFE" } });
    fireEvent.click(screen.getByRole("button", { name: "Sort by Amount" }));

    await waitFor(() => {
      const lineUrls = fetchMock.mock.calls
        .map(([u]) => (typeof u === "string" ? u : u instanceof Request ? u.url : String(u)))
        .filter((u) => u.includes("/api/lines?"));
      const lastUrl = decodeURIComponent(lineUrls[lineUrls.length - 1] ?? "");
      expect(lastUrl).toContain("accountIds=10");
      expect(lastUrl).toContain("direction=D");
      expect(lastUrl).toContain("minAmount=100.00");
      expect(lastUrl).toContain("maxAmount=1500.00");
      expect(lastUrl).toContain("sortBy=amount");
      expect(lastUrl).toContain("sortDir=desc");
      expect(lastUrl).toContain('"term":"MART"');
      expect(lastUrl).toContain('"term":"CAFE","join":"or"');
    });
  });

  it("stages 1 split loan debit and 3 partial repayments across filters and confirms all links", async () => {
    const tripKey = "a".repeat(64);
    const repay1Key = "b".repeat(64);
    const repay2Key = "c".repeat(64);
    const repay3Key = "d".repeat(64);
    const unclassifiedKey = "e".repeat(64);
    const createdLinks: Array<Record<string, unknown>> = [];
    let paired = false;

    const makeLine = (
      lineKey: string,
      postingDate: string,
      amount: string,
      direction: "D" | "C",
      description: string,
      splits: Array<{ categoryId: number | null; accountId: number | null; amount: string; bucket: string | null }> = [],
      entryKind: "spend" | "transfer" | "unclassified" = splits.length > 0 ? "spend" : "transfer",
    ) => ({
      accountId: 10,
      lineKey,
      postingDate,
      amount,
      direction,
      reference: "TRIP1",
      description,
      runningBalance: "10000.00",
      channel: "upi",
      upiKind: "P2A",
      counterpartyName: "Trip",
      counterpartyVpa: "trip@okaxis",
      labelSource: entryKind === "unclassified" ? "none" : "manual",
      ruleId: null,
      entryKind,
      counterpartyId: null,
      categoryId: null,
      bucket: null,
      note: null,
      decideLater: false,
      splits,
      entryId: 901,
      transferState: paired && entryKind !== "unclassified" ? "confirmed" : null,
    });

    const tripLine = () =>
      makeLine(tripKey, "2026-10-05", "84000.00", "D", "GROUP TRIP BOOKING", [
        { categoryId: 22, accountId: null, amount: "21000.00", bucket: "want" },
        { categoryId: null, accountId: 14, amount: "63000.00", bucket: null },
      ]);
    const repay1 = () => makeLine(repay1Key, "2026-11-02", "21000.00", "C", "FRIEND 1 REPAY");
    const repay2 = () => makeLine(repay2Key, "2026-11-05", "21000.00", "C", "FRIEND 2 REPAY");
    const repay3 = () => makeLine(repay3Key, "2026-11-12", "21000.00", "C", "FRIEND 3 REPAY");
    const unclassifiedCredit = () =>
      makeLine(unclassifiedKey, "2026-11-15", "500.00", "C", "UNKNOWN CREDIT", [], "unclassified");

    const fetchMock = vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
      const url = typeof input === "string" ? input : input instanceof Request ? input.url : String(input);
      const method = (init?.method ?? (input instanceof Request ? input.method : "GET")).toUpperCase();

      if (url.includes("/api/accounts") && method === "GET") {
        return jsonResponse([
          {
            id: 10,
            kind: "savings",
            name: "SBI Savings",
            institution: "sbi",
            maskedIdentifier: "5951",
            currency: "INR",
            openingDate: "2026-04-01",
            openingBalance: "100000.00",
            balance: "79000.00",
            balanceAsOf: "2026-11-30",
            coveredTo: "2026-11-30",
            isSpendingAccount: true,
            statementDueDay: null,
            archived: false,
          },
          {
            id: 14,
            kind: "money_lent",
            name: "Trip Loans",
            institution: "self",
            maskedIdentifier: null,
            currency: "INR",
            openingDate: "2026-04-01",
            openingBalance: "0.00",
            balance: "63000.00",
            balanceAsOf: "2026-10-05",
            coveredTo: null,
            isSpendingAccount: false,
            statementDueDay: null,
            archived: false,
          },
        ]);
      }

      if (url.endsWith("/api/categories") && method === "GET") {
        return jsonResponse([
          { id: 22, kind: "expense", name: "Travel", parentId: null, defaultBucket: "want", isSystem: false, archived: false },
        ]);
      }

      if (url.includes("/api/lines?") && method === "GET") {
        if (url.includes("direction=C")) {
          return jsonResponse({
            items: [repay1(), repay2(), repay3(), unclassifiedCredit()],
            nextCursor: null,
          });
        }
        return jsonResponse({ items: [tripLine()], nextCursor: null });
      }

      if (url.endsWith("/api/transfers") && method === "POST") {
        const bodyText = typeof init?.body === "string" ? init.body : await (input as Request).text();
        createdLinks.push(JSON.parse(bodyText));
        paired = true;
        return jsonResponse(
          {
            id: createdLinks.length,
            kind: "loan_given",
            state: "confirmed",
            matchedOn: "manual",
            matchedAmount: "21000.00",
            from: tripLine(),
            to: repay1(),
            waitingDays: null,
          },
          201,
        );
      }

      throw new Error(`Unexpected request: ${method} ${url}`);
    });

    vi.stubGlobal("fetch", fetchMock);

    render(
      <QueryClientProvider client={createAppQueryClient()}>
        <MemoryRouter>
          <LedgerFilterProvider>
            <LinesPage />
          </LedgerFilterProvider>
        </MemoryRouter>
      </QueryClientProvider>,
    );

    // Stage the 84k split debit first.
    expect(await screen.findByText("GROUP TRIP BOOKING")).toBeInTheDocument();
    fireEvent.click(screen.getByRole("button", { name: "Pair" }));
    expect(await screen.findByText(/Pair \/ settle staged lines \(1\)/)).toBeInTheDocument();

    // Filter to Credits -> unclassified credit cannot be paired (disabled); classified credits can.
    fireEvent.change(screen.getByLabelText("Polarity"), { target: { value: "C" } });
    expect(await screen.findByText("FRIEND 1 REPAY")).toBeInTheDocument();

    const pairButtons = screen.getAllByRole("button", { name: "Pair" });
    expect(pairButtons).toHaveLength(4);
    expect(pairButtons[3]).toBeDisabled();

    for (let i = 0; i < 3; i += 1) {
      fireEvent.click(pairButtons[i]);
    }

    expect(screen.getByText(/Total matched: ₹63,000\.00/)).toBeInTheDocument();
    fireEvent.click(screen.getByRole("button", { name: "Confirm pairing (3)" }));

    await waitFor(() => {
      expect(createdLinks.length).toBe(3);
    });
    expect(createdLinks[0]).toMatchObject({
      kind: "loan_given",
      from: { accountId: 10, lineKey: tripKey },
      to: { accountId: 10, lineKey: repay1Key },
      matchedAmount: "21000.00",
    });
    expect(createdLinks[2]).toMatchObject({
      kind: "loan_given",
      from: { accountId: 10, lineKey: tripKey },
      to: { accountId: 10, lineKey: repay3Key },
      matchedAmount: "21000.00",
    });

    // Paired lines now display 'paired' badge and 'Paired' button (disabled on 1-to-1 credits).
    const pairedButtons = await screen.findAllByRole("button", { name: "Paired" });
    expect(pairedButtons).toHaveLength(3);
    expect(pairedButtons[0]).toBeDisabled();
    expect(screen.getAllByText("paired").length).toBe(3);

    // Partial loan split debit shows 'Paired (+)' and stays enabled for extra repayments.
    fireEvent.change(screen.getByLabelText("Polarity"), { target: { value: "D" } });
    expect(await screen.findByRole("button", { name: "Paired (+)" })).toBeEnabled();
  });

  it("hides Spend for credit lines in the label editor and explains bulk direction mismatches clearly", async () => {
    const creditKey = "f".repeat(64);
    const creditLine = {
      accountId: 10,
      lineKey: creditKey,
      postingDate: "2026-12-03",
      amount: "5000.00",
      direction: "C" as const,
      reference: "CR1",
      description: "UPI/P2A/CR1/FRIEND",
      runningBalance: "15000.00",
      channel: "upi" as const,
      upiKind: "P2A" as const,
      counterpartyName: "FRIEND",
      counterpartyVpa: null,
      labelSource: "none" as const,
      ruleId: null,
      entryKind: "unclassified" as const,
      counterpartyId: null,
      categoryId: null,
      bucket: null,
      note: null,
      decideLater: false,
      splits: [],
      entryId: 910,
      transferState: null,
    };

    let bulkCalled = false;
    vi.stubGlobal(
      "fetch",
      vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
        const url = typeof input === "string" ? input : input instanceof Request ? input.url : String(input);
        const method = (init?.method ?? (input instanceof Request ? input.method : "GET")).toUpperCase();

        if (url.includes("/api/accounts") && method === "GET") {
          return jsonResponse([
            {
              id: 10,
              kind: "savings",
              name: "Axis Savings",
              institution: "axis",
              maskedIdentifier: "3811",
              currency: "INR",
              openingDate: "2026-04-01",
              openingBalance: "10000.00",
              balance: "15000.00",
              balanceAsOf: "2026-12-03",
              coveredTo: "2026-12-31",
              isSpendingAccount: true,
              statementDueDay: null,
              archived: false,
            },
          ]);
        }

        if (url.endsWith("/api/categories") && method === "GET") {
          return jsonResponse([
            { id: 21, kind: "expense", name: "Family support", parentId: null, defaultBucket: "need", isSystem: false, archived: false },
            { id: 4, kind: "income", name: "Interest", parentId: null, defaultBucket: "none", isSystem: false, archived: false },
          ]);
        }

        if (url.includes("/api/lines?") && method === "GET") {
          return jsonResponse({ items: [creditLine], nextCursor: null });
        }

        if (url.endsWith("/api/labels/bulk") && method === "POST") {
          bulkCalled = true;
          return jsonResponse({ updated: 1 });
        }

        throw new Error(`Unexpected request: ${method} ${url}`);
      }),
    );

    render(
      <QueryClientProvider client={createAppQueryClient()}>
        <MemoryRouter>
          <LedgerFilterProvider>
            <LinesPage />
          </LedgerFilterProvider>
        </MemoryRouter>
      </QueryClientProvider>,
    );

    expect(await screen.findByText("UPI/P2A/CR1/FRIEND")).toBeInTheDocument();

    // Open single-line editor on the credit row: Spend is omitted and Income is defaulted.
    fireEvent.click(screen.getByRole("button", { name: "Label" }));
    const entryKindSelect = screen.getByLabelText("Entry kind") as HTMLSelectElement;
    const optionValues = Array.from(entryKindSelect.options).map((o) => o.value);
    expect(optionValues).not.toContain("spend");
    expect(optionValues).toContain("income");
    expect(optionValues).toContain("refund");
    expect(optionValues).toContain("transfer");
    expect(entryKindSelect.value).toBe("income");
    fireEvent.click(screen.getByRole("button", { name: "Cancel" }));

    // Bulk apply default "spend" to the selected credit row -> blocked client-side with clear message.
    fireEvent.click(screen.getByLabelText("Select line UPI/P2A/CR1/FRIEND"));
    fireEvent.click(screen.getByRole("button", { name: "Apply to selected" }));

    expect(await screen.findByRole("alert")).toHaveTextContent(
      "Money coming in (+) cannot be labelled as Spend",
    );
    expect(bulkCalled).toBe(false);
  });

  it("offers income categories on credit Transfer splits, none on debit Transfer splits, and keeps selected archived targets", async () => {
    const creditKey = "8".repeat(64);
    const debitKey = "9".repeat(64);

    const lines = [
      {
        accountId: 10,
        lineKey: creditKey,
        postingDate: "2026-10-01",
        amount: "53000.00",
        direction: "C" as const,
        reference: "RD-MAT",
        description: "RD MATURITY CREDIT",
        runningBalance: "153000.00",
        channel: "neft" as const,
        upiKind: null,
        counterpartyName: null,
        counterpartyVpa: null,
        labelSource: "none" as const,
        ruleId: null,
        entryKind: "unclassified" as const,
        counterpartyId: null,
        categoryId: null,
        bucket: null,
        note: null,
        decideLater: false,
        splits: [],
        entryId: 920,
        transferState: null,
      },
      {
        accountId: 10,
        lineKey: debitKey,
        postingDate: "2026-09-01",
        amount: "5000.00",
        direction: "D" as const,
        reference: "RD-INST",
        description: "RD INSTALMENT",
        runningBalance: "100000.00",
        channel: "neft" as const,
        upiKind: null,
        counterpartyName: null,
        counterpartyVpa: null,
        labelSource: "manual" as const,
        ruleId: null,
        entryKind: "transfer" as const,
        counterpartyId: null,
        categoryId: null,
        bucket: null,
        note: "Monthly instalment",
        decideLater: false,
        splits: [{ categoryId: null, accountId: 15, amount: "5000.00", bucket: null }],
        entryId: 921,
        transferState: null,
      },
    ];

    vi.stubGlobal(
      "fetch",
      vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
        const url = typeof input === "string" ? input : input instanceof Request ? input.url : String(input);
        const method = (init?.method ?? (input instanceof Request ? input.method : "GET")).toUpperCase();

        if (url.includes("/api/accounts") && method === "GET") {
          return jsonResponse([
            {
              id: 10,
              kind: "savings",
              name: "SBI Savings",
              institution: "sbi",
              maskedIdentifier: "5951",
              currency: "INR",
              openingDate: "2025-10-01",
              openingBalance: "100000.00",
              maturityDate: null,
              matured: false,
              readyToArchive: false,
              balance: "153000.00",
              balanceAsOf: "2026-10-01",
              coveredTo: "2026-10-31",
              isSpendingAccount: true,
              statementDueDay: null,
              archived: false,
            },
            {
              id: 15,
              kind: "rd",
              name: "Axis RD Old",
              institution: "axis",
              maskedIdentifier: null,
              currency: "INR",
              openingDate: "2025-10-01",
              openingBalance: "0.00",
              maturityDate: "2026-10-01",
              matured: false,
              readyToArchive: false,
              balance: "0.00",
              balanceAsOf: "2026-10-01",
              coveredTo: null,
              isSpendingAccount: false,
              statementDueDay: null,
              archived: true,
            },
          ]);
        }

        if (url.endsWith("/api/categories") && method === "GET") {
          return jsonResponse([
            { id: 4, kind: "income", name: "Interest", parentId: null, defaultBucket: "none", isSystem: false, archived: false },
            { id: 11, kind: "expense", name: "Groceries", parentId: null, defaultBucket: "need", isSystem: false, archived: false },
          ]);
        }

        if (url.includes("/api/lines?") && method === "GET") {
          return jsonResponse({ items: lines, nextCursor: null });
        }

        throw new Error(`Unexpected request: ${method} ${url}`);
      }),
    );

    render(
      <QueryClientProvider client={createAppQueryClient()}>
        <MemoryRouter>
          <LedgerFilterProvider>
            <LinesPage />
          </LedgerFilterProvider>
        </MemoryRouter>
      </QueryClientProvider>,
    );

    expect(await screen.findByText("RD MATURITY CREDIT")).toBeInTheDocument();

    // Credit Transfer split lists income categories (Interest), not expense categories (Groceries).
    const labelButtons = screen.getAllByRole("button", { name: "Label" });
    fireEvent.click(labelButtons[0]);
    fireEvent.change(screen.getByLabelText("Entry kind"), { target: { value: "transfer" } });
    fireEvent.click(screen.getByRole("button", { name: "Split line" }));

    const creditCatSelect = screen.getByLabelText("Split 1 category") as HTMLSelectElement;
    const creditCatLabels = Array.from(creditCatSelect.options).map((o) => o.text);
    expect(creditCatLabels).toContain("Interest");
    expect(creditCatLabels).not.toContain("Groceries");

    // On credit line, the archived RD is NOT selected so it is excluded from target accounts.
    fireEvent.change(screen.getByLabelText("Split 1 target type"), { target: { value: "account" } });
    const creditAccSelect = screen.getByLabelText("Split 1 account") as HTMLSelectElement;
    expect(Array.from(creditAccSelect.options).map((o) => o.text)).not.toContain("Axis RD Old (archived)");

    fireEvent.click(screen.getByRole("button", { name: "Cancel" }));

    // Debit Transfer already targeting archived RD: keeps "Axis RD Old (archived)", and split category picker lists none.
    fireEvent.click(screen.getByRole("button", { name: "Edit label" }));
    const singleTargetSelect = screen.getByLabelText("Target account (optional)") as HTMLSelectElement;
    expect(Array.from(singleTargetSelect.options).map((o) => o.text)).toContain("Axis RD Old (archived)");

    fireEvent.click(screen.getByRole("button", { name: "Split line" }));
    fireEvent.click(screen.getByRole("button", { name: "Add split row" }));
    const debitCatSelect = screen.getByLabelText("Split 2 category") as HTMLSelectElement;
    expect(Array.from(debitCatSelect.options).map((o) => o.text)).toEqual(["Select category..."]);
  });

  it("hides FDs outside +/-7 days of opening and before maturity while always showing RDs and a Show all accounts link", async () => {
    const lineMidYear = "a".repeat(64);
    const lineNearOpen = "b".repeat(64);
    const lineAtMaturity = "c".repeat(64);

    const makeLine = (lineKey: string, postingDate: string, description: string) => ({
      accountId: 10,
      lineKey,
      postingDate,
      amount: "10000.00",
      direction: "D" as const,
      reference: "TX1",
      description,
      runningBalance: "90000.00",
      channel: "neft" as const,
      upiKind: null,
      counterpartyName: null,
      counterpartyVpa: null,
      labelSource: "none" as const,
      ruleId: null,
      entryKind: "unclassified" as const,
      counterpartyId: null,
      categoryId: null,
      bucket: null,
      note: null,
      decideLater: false,
      splits: [],
      entryId: null,
      transferState: null,
    });

    vi.stubGlobal(
      "fetch",
      vi.fn(async (input: RequestInfo | URL) => {
        const url = typeof input === "string" ? input : input instanceof Request ? input.url : String(input);

        if (url.includes("/api/accounts")) {
          return jsonResponse([
            {
              id: 10,
              kind: "savings",
              name: "SBI Savings",
              institution: "sbi",
              maskedIdentifier: "5951",
              currency: "INR",
              openingDate: "2026-01-01",
              openingBalance: "100000.00",
              maturityDate: null,
              matured: false,
              readyToArchive: false,
              balance: "100000.00",
              balanceAsOf: "2026-06-01",
              coveredTo: "2026-10-31",
              isSpendingAccount: true,
              statementDueDay: null,
              archived: false,
            },
            {
              id: 21,
              kind: "rd",
              name: "Monthly RD",
              institution: "axis",
              maskedIdentifier: null,
              currency: "INR",
              openingDate: "2026-01-01",
              openingBalance: "0.00",
              maturityDate: "2027-01-01",
              matured: false,
              readyToArchive: false,
              balance: "0.00",
              balanceAsOf: null,
              coveredTo: null,
              isSpendingAccount: false,
              statementDueDay: null,
              archived: false,
            },
            {
              id: 22,
              kind: "fd",
              name: "One-Year FD",
              institution: "sbi",
              maskedIdentifier: null,
              currency: "INR",
              openingDate: "2026-04-01",
              openingBalance: "0.00",
              maturityDate: "2027-04-01",
              matured: false,
              readyToArchive: false,
              balance: "0.00",
              balanceAsOf: null,
              coveredTo: null,
              isSpendingAccount: false,
              statementDueDay: null,
              archived: false,
            },
          ]);
        }

        if (url.endsWith("/api/categories")) {
          return jsonResponse([
            { id: 1, kind: "expense", name: "Groceries", parentId: null, defaultBucket: "need", isSystem: false, archived: false },
          ]);
        }

        if (url.includes("/api/lines?")) {
          return jsonResponse({
            items: [
              makeLine(lineMidYear, "2026-06-15", "MID-YEAR LINE"),
              makeLine(lineNearOpen, "2026-04-05", "NEAR-OPEN LINE"),
              makeLine(lineAtMaturity, "2027-04-01", "AT-MATURITY LINE"),
            ],
            nextCursor: null,
          });
        }

        throw new Error(`Unexpected request: ${url}`);
      }),
    );

    render(
      <QueryClientProvider client={createAppQueryClient()}>
        <MemoryRouter>
          <LedgerFilterProvider>
            <LinesPage />
          </LedgerFilterProvider>
        </MemoryRouter>
      </QueryClientProvider>,
    );

    expect(await screen.findByText("MID-YEAR LINE")).toBeInTheDocument();

    // Filter bar hides both deposits until Show all accounts is clicked.
    fireEvent.click(screen.getByRole("button", { name: "Filter accounts" }));
    const dialog = screen.getByRole("dialog", { name: "Select accounts" });
    expect(within(dialog).getByText("SBI Savings")).toBeInTheDocument();
    expect(within(dialog).queryByText("Monthly RD")).not.toBeInTheDocument();
    expect(within(dialog).queryByText("One-Year FD")).not.toBeInTheDocument();
    fireEvent.click(within(dialog).getByRole("button", { name: "Show all accounts" }));
    expect(within(dialog).getByText("Monthly RD")).toBeInTheDocument();
    expect(within(dialog).getByText("One-Year FD")).toBeInTheDocument();
    fireEvent.click(screen.getByRole("button", { name: "Filter accounts" }));

    // Mid-year transfer line (2026-06-15): Monthly RD shown, One-Year FD hidden until Show all accounts.
    const labelButtons = screen.getAllByRole("button", { name: "Label" });
    fireEvent.click(labelButtons[0]);
    fireEvent.change(screen.getByLabelText("Entry kind"), { target: { value: "transfer" } });
    const targetSelect = screen.getByLabelText("Target account (optional)") as HTMLSelectElement;
    expect(Array.from(targetSelect.options).map((o) => o.text)).toContain("Monthly RD (rd)");
    expect(Array.from(targetSelect.options).map((o) => o.text)).not.toContain("One-Year FD (fd)");
    fireEvent.click(screen.getByRole("button", { name: "Show all accounts" }));
    expect(Array.from(targetSelect.options).map((o) => o.text)).toContain("One-Year FD (fd)");
    fireEvent.click(screen.getByRole("button", { name: "Cancel" }));

    // Line within +/-7 days of FD openingDate (2026-04-05): One-Year FD IS shown automatically.
    fireEvent.click(screen.getAllByRole("button", { name: "Label" })[1]);
    fireEvent.change(screen.getByLabelText("Entry kind"), { target: { value: "transfer" } });
    expect(
      Array.from((screen.getByLabelText("Target account (optional)") as HTMLSelectElement).options).map((o) => o.text),
    ).toContain("One-Year FD (fd)");
    fireEvent.click(screen.getByRole("button", { name: "Cancel" }));

    // Line on/after FD maturityDate (2027-04-01): One-Year FD IS shown automatically.
    fireEvent.click(screen.getAllByRole("button", { name: "Label" })[2]);
    fireEvent.change(screen.getByLabelText("Entry kind"), { target: { value: "transfer" } });
    expect(
      Array.from((screen.getByLabelText("Target account (optional)") as HTMLSelectElement).options).map((o) => o.text),
    ).toContain("One-Year FD (fd)");
  });

  it("allows choosing Target account in bulk Transfer labelling and blocks self-account conflicts", async () => {
    const key1 = "1".repeat(64);
    const key2 = "2".repeat(64);
    let lastBulkBody: Record<string, unknown> | null = null;

    const makeLine = (
      accountId: number,
      lineKey: string,
      postingDate: string,
      amount: string,
      description: string,
    ) => ({
      accountId,
      lineKey,
      postingDate,
      amount,
      direction: "D" as const,
      reference: "TX",
      description,
      runningBalance: "9000.00",
      channel: "neft" as const,
      upiKind: null,
      counterpartyName: null,
      counterpartyVpa: null,
      labelSource: "none" as const,
      ruleId: null,
      entryKind: "unclassified" as const,
      counterpartyId: null,
      categoryId: null,
      bucket: null,
      note: null,
      decideLater: false,
      splits: [],
      entryId: 100,
      transferState: null,
    });

    vi.stubGlobal(
      "fetch",
      vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
        const url = typeof input === "string" ? input : input instanceof Request ? input.url : String(input);
        const method = (init?.method ?? (input instanceof Request ? input.method : "GET")).toUpperCase();

        if (url.includes("/api/accounts")) {
          return jsonResponse([
            {
              id: 10,
              kind: "savings",
              name: "SBI Savings",
              institution: "sbi",
              maskedIdentifier: "5951",
              currency: "INR",
              openingDate: "2026-01-01",
              openingBalance: "10000.00",
              maturityDate: null,
              matured: false,
              readyToArchive: false,
              balance: "10000.00",
              balanceAsOf: "2026-06-01",
              coveredTo: "2026-10-31",
              isSpendingAccount: true,
              statementDueDay: null,
              archived: false,
            },
            {
              id: 11,
              kind: "savings",
              name: "Axis Savings",
              institution: "axis",
              maskedIdentifier: "3811",
              currency: "INR",
              openingDate: "2026-01-01",
              openingBalance: "5000.00",
              maturityDate: null,
              matured: false,
              readyToArchive: false,
              balance: "5000.00",
              balanceAsOf: "2026-06-01",
              coveredTo: "2026-10-31",
              isSpendingAccount: true,
              statementDueDay: null,
              archived: false,
            },
            {
              id: 21,
              kind: "rd",
              name: "Monthly RD",
              institution: "axis",
              maskedIdentifier: "9001",
              currency: "INR",
              openingDate: "2026-01-01",
              openingBalance: "0.00",
              maturityDate: "2027-01-01",
              matured: false,
              readyToArchive: false,
              balance: "0.00",
              balanceAsOf: null,
              coveredTo: null,
              isSpendingAccount: false,
              statementDueDay: null,
              archived: false,
            },
          ]);
        }

        if (url.endsWith("/api/categories")) {
          return jsonResponse([
            { id: 1, kind: "expense", name: "Groceries", parentId: null, defaultBucket: "need", isSystem: false, archived: false },
          ]);
        }

        if (url.includes("/api/lines?")) {
          return jsonResponse({
            items: [
              makeLine(10, key1, "2026-10-05", "1000.00", "RD INSTALMENT OCT"),
              makeLine(11, key2, "2026-11-05", "2500.00", "RD INSTALMENT NOV"),
            ],
            nextCursor: null,
          });
        }

        if (url.endsWith("/api/labels/bulk") && method === "POST") {
          const bodyText = typeof init?.body === "string" ? init.body : await (input as Request).text();
          lastBulkBody = JSON.parse(bodyText);
          return jsonResponse({ updated: 2, items: [] });
        }

        throw new Error(`Unexpected request: ${method} ${url}`);
      }),
    );

    render(
      <QueryClientProvider client={createAppQueryClient()}>
        <MemoryRouter>
          <LedgerFilterProvider>
            <LinesPage />
          </LedgerFilterProvider>
        </MemoryRouter>
      </QueryClientProvider>,
    );

    expect(await screen.findByText("RD INSTALMENT OCT")).toBeInTheDocument();

    // Selecting only line 1 (SBI Savings) hides SBI Savings from Target account options.
    fireEvent.click(screen.getByLabelText("Select line RD INSTALMENT OCT"));
    fireEvent.change(screen.getByLabelText("Entry kind"), { target: { value: "transfer" } });
    const targetSelect = screen.getByLabelText("Target account (optional)") as HTMLSelectElement;
    expect(Array.from(targetSelect.options).map((o) => o.text)).toContain("Monthly RD (rd)");
    expect(Array.from(targetSelect.options).map((o) => o.text)).not.toContain("SBI Savings (savings)");

    // Also select line 2 (Axis Savings) -> picking SBI Savings as target triggers self-account validation error.
    fireEvent.click(screen.getByLabelText("Select line RD INSTALMENT NOV"));
    fireEvent.change(targetSelect, { target: { value: "10" } });
    fireEvent.click(screen.getByRole("button", { name: "Apply to selected" }));
    expect(await screen.findByRole("alert")).toHaveTextContent(
      "Target account cannot be the same as a selected transaction's own account",
    );
    expect(lastBulkBody).toBeNull();

    // Picking Monthly RD and applying sends targetAccountId: 21.
    fireEvent.change(targetSelect, { target: { value: "21" } });
    fireEvent.click(screen.getByRole("button", { name: "Apply to selected" }));
    await waitFor(() => {
      expect(lastBulkBody).not.toBeNull();
    });
    expect(lastBulkBody).toMatchObject({
      lines: [
        { accountId: 10, lineKey: key1 },
        { accountId: 11, lineKey: key2 },
      ],
      label: {
        entryKind: "transfer",
        categoryId: null,
        targetAccountId: 21,
      },
    });
  });

  it("supports Apply & stage to pair on Unlabelled, offers post-apply Stage to pair / Show in Any, and keeps selection on Any", async () => {
    const outKey = "a".repeat(64);
    const inKey = "b".repeat(64);
    const outKey2 = "c".repeat(64);
    const inKey2 = "d".repeat(64);

    type MutableLine = {
      accountId: number;
      lineKey: string;
      postingDate: string;
      amount: string;
      direction: "D" | "C";
      reference: string;
      description: string;
      runningBalance: string;
      channel: "upi";
      upiKind: "P2A";
      counterpartyName: string;
      counterpartyVpa: string;
      labelSource: "none" | "manual";
      ruleId: null;
      entryKind: "unclassified" | "transfer";
      counterpartyId: null;
      categoryId: null;
      bucket: null;
      note: null;
      decideLater: false;
      splits: [];
      entryId: number;
      transferState: "confirmed" | null;
    };

    const store: MutableLine[] = [
      {
        accountId: 10,
        lineKey: outKey,
        postingDate: "2026-10-10",
        amount: "5000.00",
        direction: "D",
        reference: "T1",
        description: "OUTFLOW PAIR 1",
        runningBalance: "5000.00",
        channel: "upi",
        upiKind: "P2A",
        counterpartyName: "SELF",
        counterpartyVpa: "self@okaxis",
        labelSource: "none",
        ruleId: null,
        entryKind: "unclassified",
        counterpartyId: null,
        categoryId: null,
        bucket: null,
        note: null,
        decideLater: false,
        splits: [],
        entryId: 1,
        transferState: null,
      },
      {
        accountId: 11,
        lineKey: inKey,
        postingDate: "2026-10-10",
        amount: "5000.00",
        direction: "C",
        reference: "T1",
        description: "INFLOW PAIR 1",
        runningBalance: "10000.00",
        channel: "upi",
        upiKind: "P2A",
        counterpartyName: "SELF",
        counterpartyVpa: "self@oksbi",
        labelSource: "none",
        ruleId: null,
        entryKind: "unclassified",
        counterpartyId: null,
        categoryId: null,
        bucket: null,
        note: null,
        decideLater: false,
        splits: [],
        entryId: 2,
        transferState: null,
      },
      {
        accountId: 10,
        lineKey: outKey2,
        postingDate: "2026-10-12",
        amount: "2000.00",
        direction: "D",
        reference: "T2",
        description: "OUTFLOW PAIR 2",
        runningBalance: "3000.00",
        channel: "upi",
        upiKind: "P2A",
        counterpartyName: "SELF",
        counterpartyVpa: "self@okaxis",
        labelSource: "none",
        ruleId: null,
        entryKind: "unclassified",
        counterpartyId: null,
        categoryId: null,
        bucket: null,
        note: null,
        decideLater: false,
        splits: [],
        entryId: 3,
        transferState: null,
      },
      {
        accountId: 11,
        lineKey: inKey2,
        postingDate: "2026-10-12",
        amount: "2000.00",
        direction: "C",
        reference: "T2",
        description: "INFLOW PAIR 2",
        runningBalance: "12000.00",
        channel: "upi",
        upiKind: "P2A",
        counterpartyName: "SELF",
        counterpartyVpa: "self@oksbi",
        labelSource: "none",
        ruleId: null,
        entryKind: "unclassified",
        counterpartyId: null,
        categoryId: null,
        bucket: null,
        note: null,
        decideLater: false,
        splits: [],
        entryId: 4,
        transferState: null,
      },
    ];

    vi.stubGlobal(
      "fetch",
      vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
        const url = typeof input === "string" ? input : input instanceof Request ? input.url : String(input);
        const method = (init?.method ?? (input instanceof Request ? input.method : "GET")).toUpperCase();

        if (url.includes("/api/accounts")) {
          return jsonResponse([
            {
              id: 10,
              kind: "savings",
              name: "SBI Savings",
              institution: "sbi",
              maskedIdentifier: "5951",
              currency: "INR",
              openingDate: "2026-01-01",
              openingBalance: "10000.00",
              maturityDate: null,
              matured: false,
              readyToArchive: false,
              balance: "3000.00",
              balanceAsOf: "2026-10-12",
              coveredTo: "2026-10-31",
              isSpendingAccount: true,
              statementDueDay: null,
              archived: false,
            },
            {
              id: 11,
              kind: "savings",
              name: "Axis Savings",
              institution: "axis",
              maskedIdentifier: "3811",
              currency: "INR",
              openingDate: "2026-01-01",
              openingBalance: "5000.00",
              maturityDate: null,
              matured: false,
              readyToArchive: false,
              balance: "12000.00",
              balanceAsOf: "2026-10-12",
              coveredTo: "2026-10-31",
              isSpendingAccount: true,
              statementDueDay: null,
              archived: false,
            },
          ]);
        }

        if (url.endsWith("/api/categories")) {
          return jsonResponse([
            { id: 1, kind: "expense", name: "Groceries", parentId: null, defaultBucket: "need", isSystem: false, archived: false },
          ]);
        }

        if (url.includes("/api/lines?")) {
          const isUnlabelled = url.includes("labelState=unlabelled");
          const items = isUnlabelled
            ? store.filter((l) => l.labelSource === "none")
            : store;
          return jsonResponse({ items, nextCursor: null });
        }

        if (url.endsWith("/api/labels/bulk") && method === "POST") {
          const bodyText = typeof init?.body === "string" ? init.body : await (input as Request).text();
          const parsed = JSON.parse(bodyText) as {
            lines: Array<{ accountId: number; lineKey: string }>;
            label: { entryKind: "transfer" };
          };
          const updatedItems: MutableLine[] = [];
          for (const ref of parsed.lines) {
            const match = store.find(
              (l) => l.accountId === ref.accountId && l.lineKey === ref.lineKey,
            );
            if (match) {
              match.labelSource = "manual";
              match.entryKind = parsed.label.entryKind;
              updatedItems.push({ ...match });
            }
          }
          return jsonResponse({ updated: updatedItems.length, items: updatedItems });
        }

        throw new Error(`Unexpected request: ${method} ${url}`);
      }),
    );

    render(
      <QueryClientProvider client={createAppQueryClient()}>
        <MemoryRouter>
          <LedgerFilterProvider>
            <LinesPage initialLabelState="unlabelled" />
          </LedgerFilterProvider>
        </MemoryRouter>
      </QueryClientProvider>,
    );

    // 1. Select pair 1 on Unlabelled, set Transfer, and click "Apply & stage to pair".
    expect(await screen.findByText("OUTFLOW PAIR 1")).toBeInTheDocument();
    fireEvent.click(screen.getByLabelText("Select line OUTFLOW PAIR 1"));
    fireEvent.click(screen.getByLabelText("Select line INFLOW PAIR 1"));
    fireEvent.change(screen.getByLabelText("Entry kind"), { target: { value: "transfer" } });
    fireEvent.click(screen.getByRole("button", { name: "Apply & stage to pair" }));

    // Even though they vanish from Unlabelled table, they are immediately staged in the pairing tray!
    const tray = await screen.findByRole("region", { name: "Pair or settle staged lines" });
    expect(within(tray).getByText(/Pair \/ settle staged lines \(2\)/)).toBeInTheDocument();
    expect(within(tray).getByText("OUTFLOW PAIR 1")).toBeInTheDocument();
    expect(within(tray).getByRole("button", { name: "Confirm pairing (1)" })).toBeEnabled();
    await waitFor(() => {
      expect(within(screen.getByRole("table")).queryByText("OUTFLOW PAIR 1")).not.toBeInTheDocument();
    });
    fireEvent.click(screen.getByRole("button", { name: "Clear tray" }));

    // 2. Select pair 2 on Unlabelled and click "Apply to selected" -> offers "Stage to pair" and "Show in Any".
    fireEvent.click(screen.getByLabelText("Select line OUTFLOW PAIR 2"));
    fireEvent.click(screen.getByLabelText("Select line INFLOW PAIR 2"));
    fireEvent.click(screen.getByRole("button", { name: "Apply to selected" }));

    const statusBanner = await screen.findByRole("status");
    expect(within(statusBanner).getByText("Updated 2 line(s).")).toBeInTheDocument();
    expect(within(statusBanner).getByRole("button", { name: "Stage to pair" })).toBeInTheDocument();

    // Clicking "Show in Any" switches filter to Any AND restores selection on those 2 rows.
    fireEvent.click(within(statusBanner).getByRole("button", { name: "Show in Any" }));
    expect(await screen.findByText("OUTFLOW PAIR 2")).toBeInTheDocument();
    expect(screen.getByText("2 selected")).toBeInTheDocument();
    expect((screen.getByLabelText("Select line OUTFLOW PAIR 2") as HTMLInputElement).checked).toBe(true);
    expect((screen.getByLabelText("Select line INFLOW PAIR 2") as HTMLInputElement).checked).toBe(true);

    // Clicking "Apply to selected" while on Any preserves selection so Stage to pair works directly.
    fireEvent.click(screen.getByRole("button", { name: "Apply to selected" }));
    await waitFor(() => {
      expect(screen.getByText("Updated 2 line(s).")).toBeInTheDocument();
    });
    expect(screen.getByText("2 selected")).toBeInTheDocument();
    expect((screen.getByLabelText("Select line OUTFLOW PAIR 2") as HTMLInputElement).checked).toBe(true);
  });

  it("hides loan parties from Filter accounts and groups them by loanGroup in Target account dropdown", async () => {
    const lineKey = "f".repeat(64);
    vi.stubGlobal(
      "fetch",
      vi.fn(async (input: RequestInfo | URL) => {
        const url = typeof input === "string" ? input : input instanceof Request ? input.url : String(input);
        if (url.includes("/api/accounts")) {
          return jsonResponse([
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
              balance: "10000.00",
              balanceAsOf: "2026-10-01",
              coveredTo: "2026-10-31",
              isSpendingAccount: true,
              statementDueDay: null,
              archived: false,
            },
            {
              id: 15,
              kind: "money_lent",
              name: "Rahul",
              loanGroup: "Friend loan",
              institution: "self",
              maskedIdentifier: null,
              currency: "INR",
              openingDate: "2026-04-01",
              openingBalance: "0.00",
              balance: "0.00",
              balanceAsOf: null,
              coveredTo: null,
              isSpendingAccount: false,
              statementDueDay: null,
              archived: false,
            },
          ]);
        }
        if (url.endsWith("/api/categories")) {
          return jsonResponse([
            { id: 22, kind: "expense", name: "Dining out", parentId: null, defaultBucket: "want", isSystem: false, archived: false },
          ]);
        }
        if (url.includes("/api/lines?")) {
          return jsonResponse({
            items: [
              {
                accountId: 10,
                lineKey,
                postingDate: "2026-10-15",
                amount: "500.00",
                direction: "D",
                reference: "123456",
                description: "UPI/DR/123456/RAHUL",
                runningBalance: "9500.00",
                channel: "upi",
                upiKind: "P2A",
                counterpartyName: "Rahul",
                counterpartyVpa: "rahul@oksbi",
                labelSource: "none",
                ruleId: null,
                entryKind: "unclassified",
                counterpartyId: null,
                categoryId: null,
                bucket: null,
                note: null,
                decideLater: false,
                splits: [],
                entryId: 1001,
                transferState: null,
                sourceDocumentId: null,
                sourceFilename: null,
              },
            ],
            nextCursor: null,
          });
        }
        throw new Error(`Unexpected request: ${url}`);
      }),
    );

    render(
      <QueryClientProvider client={createAppQueryClient()}>
        <MemoryRouter>
          <LedgerFilterProvider>
            <LinesPage />
          </LedgerFilterProvider>
        </MemoryRouter>
      </QueryClientProvider>,
    );

    expect(await screen.findByText("UPI/DR/123456/RAHUL")).toBeInTheDocument();

    // Filter accounts hides Rahul by default until Show all accounts is clicked.
    fireEvent.click(screen.getByRole("button", { name: "Filter accounts" }));
    const dialog = screen.getByRole("dialog", { name: "Select accounts" });
    expect(within(dialog).getByLabelText("SBI Savings")).toBeInTheDocument();
    expect(within(dialog).queryByLabelText("Rahul")).not.toBeInTheDocument();
    fireEvent.click(within(dialog).getByRole("button", { name: "Show all accounts" }));
    expect(within(dialog).getByLabelText("Rahul")).toBeInTheDocument();

    // Target account dropdown groups Rahul inside "Loan parties — Friend loan".
    fireEvent.click(screen.getByRole("button", { name: "Label" }));
    fireEvent.change(screen.getByLabelText("Entry kind"), { target: { value: "transfer" } });
    const targetSelect = screen.getByLabelText("Target account (optional)");
    const optgroup = targetSelect.querySelector('optgroup[label="Loan parties — Friend loan"]');
    expect(optgroup).not.toBeNull();
    expect(within(optgroup as HTMLElement).getByRole("option", { name: "Rahul" })).toBeInTheDocument();
  });

  it("supports classification filters and numbered page pagination", async () => {
    const lineKey = "c".repeat(64);
    const seenUrls: string[] = [];

    vi.stubGlobal(
      "fetch",
      vi.fn(async (input: RequestInfo | URL) => {
        const url = typeof input === "string" ? input : input instanceof Request ? input.url : String(input);
        if (url.includes("/api/accounts")) {
          return jsonResponse([
            {
              id: 10,
              kind: "savings",
              name: "SBI Savings",
              institution: "sbi",
              maskedIdentifier: "5951",
              currency: "INR",
              openingDate: "2026-04-01",
              openingBalance: "10000.00",
              balance: "9500.00",
              balanceAsOf: "2026-10-31",
              coveredTo: "2026-10-31",
              isSpendingAccount: true,
              statementDueDay: null,
              archived: false,
            },
          ]);
        }
        if (url.endsWith("/api/categories")) {
          return jsonResponse([
            { id: 11, kind: "expense", name: "Groceries", parentId: null, defaultBucket: "need", isSystem: false, archived: false },
            { id: 22, kind: "expense", name: "Dining out", parentId: null, defaultBucket: "want", isSystem: false, archived: false },
          ]);
        }
        if (url.includes("/api/lines?")) {
          seenUrls.push(url);
          const parsed = new URL(url, "http://localhost");
          const requestedPage = Number(parsed.searchParams.get("page") ?? "1");
          const requestedLimit = Number(parsed.searchParams.get("limit") ?? "25");
          const entryKind = parsed.searchParams.get("entryKind");
          const categoryId = parsed.searchParams.get("categoryId");

          const makeItem = (idx: number, kind: "unclassified" | "spend") => ({
            accountId: 10,
            lineKey: `${idx}`.padStart(64, "0"),
            postingDate: "2026-10-15",
            amount: "120.00",
            direction: "D" as const,
            reference: `REF${idx}`,
            description: kind === "spend" ? `CAFE ITEM ${idx}` : `UNKNOWN ITEM ${idx}`,
            runningBalance: "9500.00",
            channel: "upi" as const,
            upiKind: "P2M" as const,
            counterpartyName: "Merchant",
            counterpartyVpa: "merchant@oksbi",
            labelSource: kind === "spend" ? ("manual" as const) : ("none" as const),
            ruleId: null,
            entryKind: kind,
            counterpartyId: null,
            categoryId: kind === "spend" ? (categoryId ? Number(categoryId) : 22) : null,
            bucket: kind === "spend" ? ("want" as const) : null,
            note: null,
            decideLater: false,
            splits: [],
            entryId: 2000 + idx,
            transferState: null,
            sourceDocumentId: null,
            sourceFilename: null,
          });

          if (entryKind === "spend") {
            return jsonResponse({
              items: [makeItem(99, "spend")],
              nextCursor: null,
              totalCount: 1,
              page: 1,
              pageSize: requestedLimit,
            });
          }

          const total = 30;
          const startIdx = (requestedPage - 1) * requestedLimit;
          const countOnPage = Math.max(0, Math.min(requestedLimit, total - startIdx));
          const items = Array.from({ length: countOnPage }, (_, i) =>
            makeItem(startIdx + i + 1, "unclassified"),
          );
          if (requestedPage === 1 && items.length > 0) {
            items[0].lineKey = lineKey;
          }
          return jsonResponse({
            items,
            nextCursor: startIdx + countOnPage < total ? "next" : null,
            totalCount: total,
            page: requestedPage,
            pageSize: requestedLimit,
          });
        }
        throw new Error(`Unexpected request: ${url}`);
      }),
    );

    render(
      <QueryClientProvider client={createAppQueryClient()}>
        <MemoryRouter>
          <LedgerFilterProvider>
            <LinesPage initialLabelState="unlabelled" />
          </LedgerFilterProvider>
        </MemoryRouter>
      </QueryClientProvider>,
    );

    expect(await screen.findByText("Showing 1–25 of 30 lines")).toBeInTheDocument();
    expect(screen.getByText("Page 1 of 2")).toBeInTheDocument();
    expect(screen.getByText("UNKNOWN ITEM 1")).toBeInTheDocument();

    // Navigate to page 2
    fireEvent.click(screen.getByRole("button", { name: "Next page" }));
    expect(await screen.findByText("UNKNOWN ITEM 26")).toBeInTheDocument();
    expect(screen.getByText("Showing 26–30 of 30 lines")).toBeInTheDocument();
    expect(screen.getByText("Page 2 of 2")).toBeInTheDocument();
    expect(seenUrls[seenUrls.length - 1]).toContain("page=2");

    // Verify category and bucket filters are removed while Classification type remains.
    expect(screen.queryByLabelText("Category filter")).not.toBeInTheDocument();
    expect(screen.queryByLabelText("Bucket filter")).not.toBeInTheDocument();

    // Dragging Min/Max sliders updates Indian-formatted amount range and synchronized inputs.
    fireEvent.change(screen.getByLabelText("Minimum amount slider"), { target: { value: "5000" } });
    fireEvent.change(screen.getByLabelText("Maximum amount slider"), { target: { value: "25000" } });
    expect((screen.getByLabelText("Min amount") as HTMLInputElement).value).toBe("5,000");
    expect((screen.getByLabelText("Max amount") as HTMLInputElement).value).toBe("25,000");
    expect(screen.getByText("₹5,000 – ₹25,000")).toBeInTheDocument();

    // Selecting Spend automatically switches Label state from unlabelled -> any, resets page=1, and passes entryKind filter.
    fireEvent.change(screen.getByLabelText("Classification type"), { target: { value: "spend" } });

    expect(await screen.findByText("CAFE ITEM 99")).toBeInTheDocument();
    expect((screen.getByLabelText("Label state") as HTMLSelectElement).value).toBe("any");
    const lastUrl = seenUrls[seenUrls.length - 1];
    expect(lastUrl).toContain("entryKind=spend");
    expect(lastUrl).toContain("minAmount=5000.00");
    expect(lastUrl).toContain("maxAmount=25000.00");
    expect(lastUrl).toContain("labelState=any");
    expect(lastUrl).toContain("page=1");

    // Reset clears filters, sliders, and restores initial unlabelled state.
    fireEvent.click(screen.getByRole("button", { name: "Reset" }));
    await waitFor(() => {
      expect((screen.getByLabelText("Label state") as HTMLSelectElement).value).toBe("unlabelled");
      expect((screen.getByLabelText("Classification type") as HTMLSelectElement).value).toBe("");
      expect((screen.getByLabelText("Min amount") as HTMLInputElement).value).toBe("");
      expect((screen.getByLabelText("Max amount") as HTMLInputElement).value).toBe("");
    });
  });

  it("ports the bulk selection bar outside the table flow and supports clearing and dismissing toasts", async () => {
    const lk1 = "a".repeat(64);
    const lk2 = "b".repeat(64);
    const dockItems = [
      {
        accountId: 10,
        accountName: "SBI Savings",
        lineKey: lk1,
        postingDate: "2026-10-15",
        amount: "250.00",
        direction: "D" as const,
        reference: "9001",
        description: "DOCK TEST ONE",
        runningBalance: "9750.00",
        channel: "upi" as const,
        upiKind: "P2M" as const,
        counterpartyName: null,
        counterpartyVpa: null,
        labelSource: "none" as const,
        ruleId: null,
        entryKind: "unclassified" as const,
        counterpartyId: null,
        categoryId: null,
        bucket: null,
        note: null,
        decideLater: false,
        splits: [],
        entryId: null,
        transferState: null,
        sourceDocumentId: 1,
        sourceFilename: "stmt.pdf",
      },
      {
        accountId: 10,
        accountName: "SBI Savings",
        lineKey: lk2,
        postingDate: "2026-10-14",
        amount: "150.00",
        direction: "D" as const,
        reference: "9002",
        description: "DOCK TEST TWO",
        runningBalance: "9600.00",
        channel: "upi" as const,
        upiKind: "P2M" as const,
        counterpartyName: null,
        counterpartyVpa: null,
        labelSource: "none" as const,
        ruleId: null,
        entryKind: "unclassified" as const,
        counterpartyId: null,
        categoryId: null,
        bucket: null,
        note: null,
        decideLater: false,
        splits: [],
        entryId: null,
        transferState: null,
        sourceDocumentId: 1,
        sourceFilename: "stmt.pdf",
      },
    ];
    vi.stubGlobal(
      "fetch",
      vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
        const url = typeof input === "string" ? input : input instanceof Request ? input.url : String(input);
        const method = (init?.method ?? (input instanceof Request ? input.method : "GET")).toUpperCase();
        if (url.includes("/api/accounts")) {
          return jsonResponse([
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
              balance: "10000.00",
              balanceAsOf: "2026-10-01",
              coveredTo: "2026-10-31",
              isSpendingAccount: true,
              statementDueDay: null,
              archived: false,
            },
          ]);
        }
        if (url.endsWith("/api/categories")) {
          return jsonResponse([
            { id: 22, kind: "expense", name: "Dining out", parentId: null, defaultBucket: "want", isSystem: false, archived: false },
          ]);
        }
        if (url.endsWith("/api/labels/bulk") && method === "POST") {
          return jsonResponse({ updated: 1, items: [{ ...dockItems[0], labelSource: "manual", entryKind: "spend", categoryId: 22 }] });
        }
        if (url.includes("/api/lines")) {
          return jsonResponse({
            items: dockItems,
            nextCursor: null,
            totalCount: 2,
            page: 1,
            pageSize: 25,
          });
        }
        throw new Error(`Unexpected request: ${method} ${url}`);
      }),
    );

    const { container } = render(
      <QueryClientProvider client={createAppQueryClient()}>
        <MemoryRouter>
          <LedgerFilterProvider>
            <LinesPage initialLabelState="unlabelled" />
          </LedgerFilterProvider>
        </MemoryRouter>
      </QueryClientProvider>,
    );

    expect(await screen.findByText("DOCK TEST ONE")).toBeInTheDocument();
    expect(screen.queryByRole("region", { name: "Bulk label selected lines" })).not.toBeInTheDocument();

    fireEvent.click(screen.getByLabelText("Select line DOCK TEST ONE"));
    fireEvent.click(screen.getByLabelText("Select line DOCK TEST TWO"));

    const bulkDock = await screen.findByRole("region", { name: "Bulk label selected lines" });
    expect(within(bulkDock).getByText("2 selected")).toBeInTheDocument();
    expect(within(bulkDock).getByText("Total ₹400.00")).toBeInTheDocument();

    // Floating dock portals to document.body outside the LinesPage render tree so table rows never shift.
    expect(container.contains(bulkDock)).toBe(false);
    expect(document.body.contains(bulkDock)).toBe(true);

    // Clear selection dismisses the bulk dock and unchecks rows.
    fireEvent.click(within(bulkDock).getByRole("button", { name: "Clear selection" }));
    await waitFor(() => {
      expect(screen.queryByRole("region", { name: "Bulk label selected lines" })).not.toBeInTheDocument();
    });
    expect((screen.getByLabelText("Select line DOCK TEST ONE") as HTMLInputElement).checked).toBe(false);

    // Apply single item then close floating status toast via X button.
    fireEvent.click(screen.getByLabelText("Select line DOCK TEST ONE"));
    const reopenedDock = await screen.findByRole("region", { name: "Bulk label selected lines" });
    fireEvent.click(within(reopenedDock).getByRole("button", { name: "Apply to selected" }));

    const toast = await screen.findByRole("status");
    expect(within(toast).getByText("Updated 1 line(s).")).toBeInTheDocument();
    fireEvent.click(within(toast).getByRole("button", { name: "Dismiss notification" }));
    await waitFor(() => {
      expect(screen.queryByRole("status")).not.toBeInTheDocument();
    });
  });
});
