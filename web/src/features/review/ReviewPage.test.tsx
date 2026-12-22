import { QueryClientProvider } from "@tanstack/react-query";
import { fireEvent, render, screen, waitFor } from "@testing-library/react";
import { MemoryRouter } from "react-router";
import { describe, expect, it, vi } from "vitest";
import { createAppQueryClient } from "@/app/App";
import { LedgerFilterProvider } from "@/app/LedgerFilterContext";
import { ReviewPage } from "./ReviewPage";

function jsonResponse(body: unknown, status = 200): Response {
  return new Response(JSON.stringify(body), {
    status,
    headers: { "Content-Type": "application/json" },
  });
}

describe("ReviewPage", () => {
  it("lists unknown payees, previews impact, creates counterparty and rule, and switches tabs", async () => {
    const key1 = "a".repeat(64);
    let ruleSaved = false;
    let previewPayload: Record<string, unknown> | null = null;
    let createRulePayload: Record<string, unknown> | null = null;

    const sampleLine = {
      accountId: 10,
      lineKey: key1,
      postingDate: "2026-11-05",
      amount: "550.00",
      direction: "D",
      reference: "100000000001",
      description: "UPI/DR/100000000001/SWIGGY/ICIC/swiggy@icici/Lunch",
      runningBalance: "9450.00",
      channel: "upi",
      upiKind: "DR",
      counterpartyName: "SWIGGY",
      counterpartyVpa: "swiggy@icici",
      labelSource: "none",
      ruleId: null,
      entryKind: "unclassified",
      counterpartyId: null,
      categoryId: null,
      bucket: null,
      note: null,
      decideLater: false,
      splits: [],
      entryId: 101,
      transferState: null,
    };

    const fetchMock = vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
      const url = typeof input === "string" ? input : input instanceof Request ? input.url : String(input);
      const method = (init?.method ?? (input instanceof Request ? input.method : "GET")).toUpperCase();

      if (url.includes("/api/review/unknown-payees") && method === "GET") {
        return jsonResponse(
          ruleSaved
            ? []
            : [
                {
                  groupKey: "vpa:swiggy@",
                  matchField: "vpa_prefix",
                  pattern: "swiggy@",
                  displayGuess: "SWIGGY",
                  lineCount: 2,
                  totalOut: "1100.00",
                  totalIn: "0.00",
                  upiKind: "DR",
                  suggestedCounterpartyId: null,
                  sample: [sampleLine],
                },
              ],
        );
      }

      if (url.endsWith("/api/counterparties") && method === "GET") {
        return jsonResponse([
          {
            id: 1,
            displayName: "ATM",
            kind: "other",
            ownAccountId: null,
            defaultCategoryId: 30,
            defaultBucket: null,
            defaultEntryKind: "spend",
            archived: false,
          },
        ]);
      }

      if (url.endsWith("/api/counterparties") && method === "POST") {
        return jsonResponse(
          {
            id: 10,
            displayName: "Swiggy",
            kind: "merchant",
            ownAccountId: null,
            defaultCategoryId: 23,
            defaultBucket: "want",
            defaultEntryKind: "spend",
            archived: false,
          },
          201,
        );
      }

      if (url.includes("/api/counterparty-rules/preview") && method === "POST") {
        const rawBody = input instanceof Request ? await input.clone().text() : String(init?.body ?? "{}");
        previewPayload = JSON.parse(rawBody);
        return jsonResponse({
          matchedLines: 2,
          matchedAmount: "1100.00",
          overriddenByManual: 0,
          sample: [sampleLine],
        });
      }

      if (url.endsWith("/api/counterparty-rules") && method === "GET") {
        return jsonResponse([]);
      }

      if (url.endsWith("/api/counterparty-rules") && method === "POST") {
        const rawBody = input instanceof Request ? await input.clone().text() : String(init?.body ?? "{}");
        createRulePayload = JSON.parse(rawBody);
        ruleSaved = true;
        return jsonResponse(
          {
            id: 50,
            counterpartyId: 10,
            matchField: "vpa_prefix",
            pattern: "swiggy@",
            accountId: null,
            direction: null,
            amount: "550.00",
            priority: 100,
            effectiveFrom: null,
            retired: false,
            isSystem: false,
          },
          201,
        );
      }

      if (url.includes("/api/categories") && method === "GET") {
        return jsonResponse([
          { id: 23, kind: "expense", name: "Food delivery", parentId: null, defaultBucket: "want", isSystem: false, archived: false },
        ]);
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
            balance: "9450.00",
            balanceAsOf: "2026-11-05",
            isSpendingAccount: true,
            statementDueDay: null,
            coveredTo: "2026-11-30",
            archived: false,
          },
        ]);
      }

      if (url.includes("/api/lines") && method === "GET") {
        return jsonResponse({ items: [], nextCursor: null });
      }

      throw new Error(`Unexpected request: ${method} ${url}`);
    });

    vi.stubGlobal("fetch", fetchMock);

    render(
      <QueryClientProvider client={createAppQueryClient()}>
        <MemoryRouter>
          <ReviewPage />
        </MemoryRouter>
      </QueryClientProvider>,
    );

    expect(await screen.findByText("SWIGGY")).toBeInTheDocument();
    fireEvent.click(screen.getByRole("button", { name: "Create rule" }));
    fireEvent.change(screen.getByLabelText("Exact amount (optional)"), { target: { value: "550" } });

    fireEvent.click(screen.getByRole("button", { name: "Preview impact" }));
    expect(await screen.findByText(/Preview: matches 2 lines/)).toBeInTheDocument();
    expect(previewPayload).toMatchObject({ matchField: "vpa_prefix", pattern: "swiggy@", amount: "550.00" });

    fireEvent.click(screen.getByRole("button", { name: "Save rule" }));

    await waitFor(() => {
      expect(screen.getByText(/Rule saved and matching lines re-derived/)).toBeInTheDocument();
    });
    expect(createRulePayload).toMatchObject({
      counterpartyId: 10,
      matchField: "vpa_prefix",
      pattern: "swiggy@",
      amount: "550.00",
      appliesFrom: null,
    });

    fireEvent.click(screen.getByRole("button", { name: "Decide later" }));
    expect(await screen.findByLabelText("Filter statement lines")).toBeInTheDocument();
  });

  it("allows creating a rule in Rules & counterparties when no unknown payees exist and bulk-updating preview matches", async () => {
    const key1 = "b".repeat(64);
    let bulkCalled = false;
    let bulkPayload: Record<string, unknown> | null = null;
    let currentLine: Record<string, unknown> = {
      accountId: 10,
      lineKey: key1,
      postingDate: "2026-11-12",
      amount: "1200.00",
      direction: "D",
      reference: "200000000001",
      description: "NEFT ACME RENT",
      runningBalance: "8800.00",
      channel: "neft",
      upiKind: null,
      counterpartyName: "ACME",
      counterpartyVpa: null,
      labelSource: "none",
      ruleId: null,
      entryKind: "unclassified",
      counterpartyId: null,
      categoryId: null,
      bucket: null,
      note: null,
      decideLater: false,
      splits: [],
      entryId: 201,
      transferState: null,
    };

    const fetchMock = vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
      const url = typeof input === "string" ? input : input instanceof Request ? input.url : String(input);
      const method = (init?.method ?? (input instanceof Request ? input.method : "GET")).toUpperCase();

      if (url.includes("/api/review/unknown-payees") && method === "GET") {
        return jsonResponse([]);
      }

      if (url.endsWith("/api/counterparties") && method === "GET") {
        return jsonResponse([
          {
            id: 1,
            displayName: "ATM",
            kind: "other",
            ownAccountId: null,
            defaultCategoryId: 30,
            defaultBucket: null,
            defaultEntryKind: "spend",
            archived: false,
          },
        ]);
      }

      if (url.endsWith("/api/counterparty-rules") && method === "GET") {
        return jsonResponse([]);
      }

      if (url.includes("/api/counterparty-rules/preview") && method === "POST") {
        return jsonResponse({
          matchedLines: 1,
          matchedAmount: "1200.00",
          overriddenByManual: bulkCalled ? 1 : 0,
          sample: [currentLine],
        });
      }

      if (url.endsWith("/api/labels/bulk") && method === "POST") {
        const rawBody = input instanceof Request ? await input.clone().text() : String(init?.body ?? "{}");
        bulkPayload = JSON.parse(rawBody);
        bulkCalled = true;
        currentLine = {
          ...currentLine,
          labelSource: "manual",
          entryKind: "spend",
          categoryId: 24,
        };
        return jsonResponse({ updated: 1 });
      }

      if (url.includes("/api/categories") && method === "GET") {
        return jsonResponse([
          { id: 19, kind: "expense", name: "Income tax", parentId: null, defaultBucket: "none", isSystem: false, archived: false },
          { id: 24, kind: "expense", name: "Rent", parentId: null, defaultBucket: "need", isSystem: false, archived: false },
        ]);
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
            balance: "8800.00",
            balanceAsOf: "2026-11-12",
            isSpendingAccount: true,
            statementDueDay: null,
            coveredTo: "2026-11-30",
            archived: false,
          },
        ]);
      }

      if (url.includes("/api/lines") && method === "GET") {
        return jsonResponse({ items: [], nextCursor: null });
      }

      throw new Error(`Unexpected request: ${method} ${url}`);
    });

    vi.stubGlobal("fetch", fetchMock);

    render(
      <QueryClientProvider client={createAppQueryClient()}>
        <MemoryRouter>
          <ReviewPage />
        </MemoryRouter>
      </QueryClientProvider>,
    );

    expect(await screen.findByText(/No unknown payee groups right now/)).toBeInTheDocument();

    // Switch to Rules & counterparties and open standalone rule builder.
    fireEvent.click(screen.getByRole("button", { name: /Rules & counterparties/ }));
    fireEvent.click(screen.getByRole("button", { name: "Create rule" }));

    // Choose Rent (id 24) as Default category in the rule form.
    fireEvent.change(screen.getByLabelText("Default category"), { target: { value: "24" } });
    fireEvent.change(screen.getByLabelText("Pattern"), { target: { value: "ACME RENT" } });
    fireEvent.click(screen.getByRole("button", { name: "Preview impact" }));

    expect(await screen.findByText("NEFT ACME RENT")).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Label" })).toBeInTheDocument();

    // Select matched line: bulk bar should inherit Rent (24) from the rule selection.
    fireEvent.click(screen.getByLabelText("Select line NEFT ACME RENT"));
    expect((screen.getByLabelText("Category") as HTMLSelectElement).value).toBe("24");
    fireEvent.click(screen.getByRole("button", { name: "Apply to selected" }));

    await waitFor(() => {
      expect(bulkCalled).toBe(true);
    });
    expect(bulkPayload).toMatchObject({
      lines: [{ accountId: 10, lineKey: key1 }],
      label: { entryKind: "spend", categoryId: 24 },
    });
    await waitFor(() => {
      expect(screen.getByText(/1 manual label will still win/)).toBeInTheDocument();
    });
    expect(screen.getByRole("button", { name: "Edit label" })).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Unlabel" })).toBeInTheDocument();
  });

  it("keeps the rule builder open when bulk-applying preview lines clears the unknown payee group", async () => {
    const key1 = "c".repeat(64);
    let groupCleared = false;
    let currentLine: Record<string, unknown> = {
      accountId: 10,
      lineKey: key1,
      postingDate: "2026-11-27",
      amount: "499.00",
      direction: "D",
      reference: "300000000001",
      description: "UPI/P2M/300000000001/NETFLIX C",
      runningBalance: "9501.00",
      channel: "upi",
      upiKind: "P2M",
      counterpartyName: "NETFLIX C",
      counterpartyVpa: null,
      labelSource: "none",
      ruleId: null,
      entryKind: "unclassified",
      counterpartyId: null,
      categoryId: null,
      bucket: null,
      note: null,
      decideLater: false,
      splits: [],
      entryId: 301,
      transferState: null,
    };

    const fetchMock = vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
      const url = typeof input === "string" ? input : input instanceof Request ? input.url : String(input);
      const method = (init?.method ?? (input instanceof Request ? input.method : "GET")).toUpperCase();

      if (url.includes("/api/review/unknown-payees") && method === "GET") {
        return jsonResponse(
          groupCleared
            ? []
            : [
                {
                  groupKey: "name:NETFLIX C",
                  matchField: "name_prefix",
                  pattern: "NETFLIX C",
                  displayGuess: "NETFLIX C",
                  lineCount: 1,
                  totalOut: "499.00",
                  totalIn: "0.00",
                  upiKind: "P2M",
                  suggestedCounterpartyId: null,
                  sample: [currentLine],
                },
              ],
        );
      }

      if (url.endsWith("/api/counterparties") && method === "GET") {
        return jsonResponse([
          {
            id: 1,
            displayName: "ATM",
            kind: "other",
            ownAccountId: null,
            defaultCategoryId: 30,
            defaultBucket: null,
            defaultEntryKind: "spend",
            archived: false,
          },
        ]);
      }

      if (url.endsWith("/api/counterparty-rules") && method === "GET") {
        return jsonResponse([]);
      }

      if (url.includes("/api/counterparty-rules/preview") && method === "POST") {
        return jsonResponse({
          matchedLines: 1,
          matchedAmount: "499.00",
          overriddenByManual: groupCleared ? 1 : 0,
          sample: [currentLine],
        });
      }

      if (url.endsWith("/api/labels/bulk") && method === "POST") {
        groupCleared = true;
        currentLine = {
          ...currentLine,
          labelSource: "manual",
          entryKind: "spend",
          categoryId: 25,
        };
        return jsonResponse({ updated: 1 });
      }

      if (url.includes("/api/categories") && method === "GET") {
        return jsonResponse([
          { id: 25, kind: "expense", name: "Subscriptions", parentId: null, defaultBucket: "want", isSystem: false, archived: false },
        ]);
      }

      if (url.includes("/api/accounts") && method === "GET") {
        return jsonResponse([
          {
            id: 10,
            kind: "savings",
            name: "AXIS",
            institution: "axis",
            maskedIdentifier: "1234",
            currency: "INR",
            openingDate: "2026-04-01",
            openingBalance: "10000.00",
            balance: "9501.00",
            balanceAsOf: "2026-11-27",
            isSpendingAccount: true,
            statementDueDay: null,
            coveredTo: "2026-11-30",
            archived: false,
          },
        ]);
      }

      if (url.includes("/api/lines") && method === "GET") {
        return jsonResponse({ items: [], nextCursor: null });
      }

      throw new Error(`Unexpected request: ${method} ${url}`);
    });

    vi.stubGlobal("fetch", fetchMock);

    render(
      <QueryClientProvider client={createAppQueryClient()}>
        <MemoryRouter>
          <ReviewPage />
        </MemoryRouter>
      </QueryClientProvider>,
    );

    expect(await screen.findByText("NETFLIX C")).toBeInTheDocument();
    fireEvent.click(screen.getByRole("button", { name: "Create rule" }));
    fireEvent.click(screen.getByRole("button", { name: "Preview impact" }));
    expect(await screen.findByText("UPI/P2M/300000000001/NETFLIX C")).toBeInTheDocument();

    fireEvent.click(screen.getByLabelText("Select line UPI/P2M/300000000001/NETFLIX C"));
    fireEvent.click(screen.getByRole("button", { name: "Apply to selected" }));

    expect(await screen.findByText("All lines labelled")).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Save rule" })).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Close rule" })).toHaveAttribute("data-variant", "outline");
  });

  it("persists from/to dates across Review views and sends multi-account, polarity, and chained search on unknown payees", async () => {
    const fetchMock = vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
      const url = typeof input === "string" ? input : input instanceof Request ? input.url : String(input);
      const method = (init?.method ?? (input instanceof Request ? input.method : "GET")).toUpperCase();

      if (url.includes("/api/review/unknown-payees") && method === "GET") {
        return jsonResponse([]);
      }
      if (url.endsWith("/api/counterparties") && method === "GET") {
        return jsonResponse([]);
      }
      if (url.endsWith("/api/counterparty-rules") && method === "GET") {
        return jsonResponse([]);
      }
      if (url.includes("/api/categories") && method === "GET") {
        return jsonResponse([]);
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
            balanceAsOf: "2026-11-27",
            isSpendingAccount: true,
            statementDueDay: null,
            coveredTo: "2026-11-30",
            archived: false,
          },
          {
            id: 11,
            kind: "savings",
            name: "AXIS",
            institution: "axis",
            maskedIdentifier: "1234",
            currency: "INR",
            openingDate: "2026-04-01",
            openingBalance: "10000.00",
            balance: "10000.00",
            balanceAsOf: "2026-11-27",
            isSpendingAccount: true,
            statementDueDay: null,
            coveredTo: "2026-11-30",
            archived: false,
          },
        ]);
      }
      if (url.includes("/api/lines") && method === "GET") {
        return jsonResponse({ items: [], nextCursor: null });
      }

      throw new Error(`Unexpected request: ${method} ${url}`);
    });

    vi.stubGlobal("fetch", fetchMock);

    render(
      <QueryClientProvider client={createAppQueryClient()}>
        <MemoryRouter>
          <LedgerFilterProvider>
            <ReviewPage />
          </LedgerFilterProvider>
        </MemoryRouter>
      </QueryClientProvider>,
    );

    expect(await screen.findByLabelText("Filter unknown payees")).toBeInTheDocument();

    // Set From/To dates, multi-account, polarity, and chained search on Unknown payees.
    fireEvent.change(screen.getByLabelText("From date"), { target: { value: "2026-11-01" } });
    fireEvent.change(screen.getByLabelText("To date"), { target: { value: "2026-11-30" } });
    fireEvent.change(screen.getByLabelText("Min amount"), { target: { value: "400" } });
    fireEvent.change(screen.getByLabelText("Max amount"), { target: { value: "1000.00" } });
    fireEvent.click(screen.getByRole("button", { name: "Filter accounts" }));
    fireEvent.click(screen.getByLabelText("SBI Main"));
    fireEvent.click(screen.getByLabelText("AXIS"));
    fireEvent.change(screen.getByLabelText("Polarity"), { target: { value: "C" } });
    fireEvent.change(screen.getByLabelText("Search narration or VPA"), { target: { value: "SALARY" } });

    await waitFor(() => {
      const unknownUrls = fetchMock.mock.calls
        .map(([u]) => (typeof u === "string" ? u : u instanceof Request ? u.url : String(u)))
        .filter((u) => u.includes("/api/review/unknown-payees"));
      const lastUrl = decodeURIComponent(unknownUrls[unknownUrls.length - 1] ?? "");
      expect(lastUrl).toContain("accountIds=10,11");
      expect(lastUrl).toContain("from=2026-11-01");
      expect(lastUrl).toContain("to=2026-11-30");
      expect(lastUrl).toContain("minAmount=400.00");
      expect(lastUrl).toContain("maxAmount=1000.00");
      expect(lastUrl).toContain("direction=C");
      expect(lastUrl).toContain('"term":"SALARY"');
    });

    // Switch to All lines: defaults label state to Unlabelled while keeping From/To dates and other filters fixed.
    fireEvent.click(screen.getByRole("button", { name: "All lines" }));
    expect(await screen.findByLabelText("Filter statement lines")).toBeInTheDocument();
    expect((screen.getByLabelText("Label state") as HTMLSelectElement).value).toBe("unlabelled");
    expect((screen.getByLabelText("From date") as HTMLInputElement).value).toBe("2026-11-01");
    expect((screen.getByLabelText("To date") as HTMLInputElement).value).toBe("2026-11-30");
    expect((screen.getByLabelText("Polarity") as HTMLSelectElement).value).toBe("C");

    await waitFor(() => {
      const lineUrls = fetchMock.mock.calls
        .map(([u]) => (typeof u === "string" ? u : u instanceof Request ? u.url : String(u)))
        .filter((u) => u.includes("/api/lines"));
      const lastLineUrl = lineUrls[lineUrls.length - 1] ?? "";
      expect(lastLineUrl).toContain("labelState=unlabelled");
    });
  });

  it("moves retired rules into a collapsed Retired rules section and hides retired-only counterparties", async () => {
    vi.stubGlobal(
      "fetch",
      vi.fn(async (input: RequestInfo | URL) => {
        const url = typeof input === "string" ? input : input instanceof Request ? input.url : String(input);

        if (url.includes("/api/review/unknown-payees")) return jsonResponse([]);
        if (url.includes("/api/categories")) return jsonResponse([]);
        if (url.includes("/api/accounts")) return jsonResponse([]);
        if (url.includes("/api/counterparties")) {
          return jsonResponse([
            {
              id: 1,
              displayName: "Active Merchant",
              kind: "merchant",
              ownAccountId: null,
              defaultCategoryId: null,
              defaultBucket: null,
              defaultEntryKind: "spend",
              archived: false,
            },
            {
              id: 2,
              displayName: "Retired Duplicate",
              kind: "merchant",
              ownAccountId: null,
              defaultCategoryId: null,
              defaultBucket: null,
              defaultEntryKind: "spend",
              archived: false,
            },
          ]);
        }
        if (url.includes("/api/counterparty-rules")) {
          return jsonResponse([
            {
              id: 10,
              counterpartyId: 1,
              matchField: "descriptor_contains",
              pattern: "ACTIVE",
              accountId: null,
              direction: "D",
              amount: "100.00",
              priority: 100,
              effectiveFrom: null,
              retired: false,
              isSystem: false,
              splitMode: null,
              splits: [],
            },
            {
              id: 11,
              counterpartyId: 2,
              matchField: "descriptor_contains",
              pattern: "OLD",
              accountId: null,
              direction: "D",
              amount: "200.00",
              priority: 100,
              effectiveFrom: null,
              retired: true,
              isSystem: false,
              splitMode: null,
              splits: [],
            },
          ]);
        }
        throw new Error(`Unexpected URL: ${url}`);
      }),
    );

    render(
      <QueryClientProvider client={createAppQueryClient()}>
        <MemoryRouter initialEntries={["/review?tab=rules"]}>
          <LedgerFilterProvider>
            <ReviewPage />
          </LedgerFilterProvider>
        </MemoryRouter>
      </QueryClientProvider>,
    );

    expect((await screen.findAllByText("Active Merchant")).length).toBe(2);
    // Counterparties shows only the active one (no retired-only duplicate).
    expect(screen.getByText("Counterparties (1)")).toBeInTheDocument();
    expect(screen.queryByText("Retired Duplicate")).not.toBeInTheDocument();

    // Retired rules section is collapsed by default.
    const toggle = screen.getByRole("button", { name: /Retired rules \(1\)/i });
    expect(toggle).toHaveAttribute("aria-expanded", "false");
    expect(screen.queryByText("OLD")).not.toBeInTheDocument();

    // Expanding shows the retired rule.
    fireEvent.click(toggle);
    expect(toggle).toHaveAttribute("aria-expanded", "true");
    expect(await screen.findByText("OLD")).toBeInTheDocument();
  });
});
