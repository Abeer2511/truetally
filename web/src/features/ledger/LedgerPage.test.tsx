import { QueryClientProvider } from "@tanstack/react-query";
import { fireEvent, render, screen, waitFor } from "@testing-library/react";
import { Link, MemoryRouter, Route, Routes } from "react-router";
import { describe, expect, it, vi } from "vitest";
import { createAppQueryClient } from "@/app/App";
import { LedgerFilterProvider } from "@/app/LedgerFilterContext";
import type { EntryItem } from "@/api/client";
import { LedgerPage } from "./LedgerPage";

function jsonResponse(body: unknown, status = 200): Response {
  return new Response(JSON.stringify(body), {
    status,
    headers: { "Content-Type": "application/json" },
  });
}

describe("LedgerPage", () => {
  it("lists entries with postings, posts a balanced manual adjustment, and supports entry reversal", async () => {
    let createdPayload: Record<string, unknown> | null = null;

    const entryList: EntryItem[] = [
      {
        id: 101,
        entryDate: "2026-12-05",
        kind: "spend",
        origin: "derived",
        description: "Groceries order",
        source: { accountId: 10, lineKey: "a".repeat(64) },
        documentId: null,
        reversesEntryId: null,
        postings: [
          {
            id: 1,
            accountId: 10,
            categoryId: null,
            amount: "-400.00",
            originalAmount: null,
            originalCurrency: null,
            fxRate: null,
            bucket: "none",
            memo: null,
          },
          {
            id: 2,
            accountId: null,
            categoryId: 11,
            amount: "400.00",
            originalAmount: null,
            originalCurrency: null,
            fxRate: null,
            bucket: "need",
            memo: null,
          },
        ],
      },
    ];

    const fetchMock = vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
      const url = typeof input === "string" ? input : input instanceof Request ? input.url : String(input);
      const method = (init?.method ?? (input instanceof Request ? input.method : "GET")).toUpperCase();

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
            balance: "9600.00",
            balanceAsOf: "2026-12-05",
            isSpendingAccount: true,
            statementDueDay: null,
            coveredTo: "2026-12-31",
            archived: false,
          },
        ]);
      }

      if (url.includes("/api/categories") && method === "GET") {
        return jsonResponse([
          { id: 11, kind: "expense", name: "Groceries", parentId: null, defaultBucket: "need", isSystem: false, archived: false },
        ]);
      }

      if (url.includes("/api/entries") && method === "GET") {
        return jsonResponse({ items: entryList, nextCursor: null });
      }

      if (url.endsWith("/api/entries") && method === "POST") {
        const rawBody = input instanceof Request ? await input.clone().text() : String(init?.body ?? "{}");
        createdPayload = JSON.parse(rawBody);
        const newEntry: EntryItem = {
          id: 102,
          entryDate: "2026-12-05",
          kind: "adjustment",
          origin: "manual",
          description: String(createdPayload?.description ?? "Manual"),
          source: null,
          documentId: null,
          reversesEntryId: (createdPayload?.reversesEntryId as number | undefined) ?? null,
          postings: [],
        };
        entryList.unshift(newEntry);
        return jsonResponse(newEntry, 201);
      }

      throw new Error(`Unexpected request: ${method} ${url}`);
    });

    vi.stubGlobal("fetch", fetchMock);

    render(
      <QueryClientProvider client={createAppQueryClient()}>
        <MemoryRouter>
          <LedgerPage />
        </MemoryRouter>
      </QueryClientProvider>,
    );

    expect(await screen.findByText("Groceries order")).toBeInTheDocument();

    // Reverse entry pre-fills negated postings and reversesEntryId.
    fireEvent.click(screen.getByRole("button", { name: "Reverse" }));
    expect(screen.getByLabelText("Reverses entry ID (optional)")).toHaveValue("101");

    const postBtn = screen.getByRole("button", { name: "Post entry" });
    expect(postBtn).toBeEnabled();
    fireEvent.click(postBtn);

    await waitFor(() => {
      expect(createdPayload).toMatchObject({
        kind: "adjustment",
        reversesEntryId: 101,
      });
    });
    expect(await screen.findByText(/Posted manual entry #102/)).toBeInTheDocument();
  });

  it("persists Ledger filters across view changes and supports Reset filters", async () => {
    const fetchMock = vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
      const url = typeof input === "string" ? input : input instanceof Request ? input.url : String(input);
      const method = (init?.method ?? (input instanceof Request ? input.method : "GET")).toUpperCase();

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
            balance: "9600.00",
            balanceAsOf: "2026-12-05",
            isSpendingAccount: true,
            statementDueDay: null,
            coveredTo: "2026-12-31",
            archived: false,
          },
        ]);
      }

      if (url.includes("/api/categories") && method === "GET") {
        return jsonResponse([
          { id: 11, kind: "expense", name: "Groceries", parentId: null, defaultBucket: "need", isSystem: false, archived: false },
        ]);
      }

      if (url.includes("/api/entries") && method === "GET") {
        return jsonResponse({ items: [], nextCursor: null });
      }

      throw new Error(`Unexpected request: ${method} ${url}`);
    });

    vi.stubGlobal("fetch", fetchMock);

    render(
      <QueryClientProvider client={createAppQueryClient()}>
        <LedgerFilterProvider>
          <MemoryRouter initialEntries={["/ledger"]}>
            <nav>
              <Link to="/other">Other view</Link>
              <Link to="/ledger">Ledger view</Link>
            </nav>
            <Routes>
              <Route path="/ledger" element={<LedgerPage />} />
              <Route path="/other" element={<div>Other screen</div>} />
            </Routes>
          </MemoryRouter>
        </LedgerFilterProvider>
      </QueryClientProvider>,
    );

    expect(await screen.findByRole("option", { name: "SBI Main" })).toBeInTheDocument();

    fireEvent.change(screen.getByLabelText("Account"), { target: { value: "10" } });
    fireEvent.change(screen.getByLabelText("Category"), { target: { value: "11" } });
    fireEvent.change(screen.getByLabelText("Kind"), { target: { value: "spend" } });
    fireEvent.change(screen.getByLabelText("From"), { target: { value: "2026-11-01" } });
    fireEvent.change(screen.getByLabelText("To"), { target: { value: "2026-11-30" } });

    // Switch away and back to Ledger: filters remain selected.
    fireEvent.click(screen.getByRole("link", { name: "Other view" }));
    expect(await screen.findByText("Other screen")).toBeInTheDocument();

    fireEvent.click(screen.getByRole("link", { name: "Ledger view" }));
    await screen.findByLabelText("Account");

    expect((screen.getByLabelText("Account") as HTMLSelectElement).value).toBe("10");
    expect((screen.getByLabelText("Category") as HTMLSelectElement).value).toBe("11");
    expect((screen.getByLabelText("Kind") as HTMLSelectElement).value).toBe("spend");
    expect((screen.getByLabelText("From") as HTMLInputElement).value).toBe("2026-11-01");
    expect((screen.getByLabelText("To") as HTMLInputElement).value).toBe("2026-11-30");

    // Reset filters clears them all.
    fireEvent.click(screen.getByRole("button", { name: "Reset filters" }));
    expect((screen.getByLabelText("Account") as HTMLSelectElement).value).toBe("");
    expect((screen.getByLabelText("Category") as HTMLSelectElement).value).toBe("");
    expect((screen.getByLabelText("Kind") as HTMLSelectElement).value).toBe("");
    expect((screen.getByLabelText("From") as HTMLInputElement).value).toBe("");
    expect((screen.getByLabelText("To") as HTMLInputElement).value).toBe("");
  });

  it("supports summary audit strip, search, origin filter, sorting, and numbered pagination", async () => {
    const requestedUrls: string[] = [];

    const allEntries: EntryItem[] = [
      {
        id: 201,
        entryDate: "2026-12-06",
        kind: "spend",
        origin: "derived",
        description: "Cafe latte",
        source: { accountId: 10, lineKey: "a".repeat(64) },
        documentId: 7,
        reversesEntryId: null,
        postings: [
          { id: 1, accountId: 10, categoryId: null, amount: "-350.00", originalAmount: null, originalCurrency: null, fxRate: null, bucket: "none", memo: "Morning espresso" },
          { id: 2, accountId: null, categoryId: 11, amount: "350.00", originalAmount: null, originalCurrency: null, fxRate: null, bucket: "want", memo: null },
        ],
      },
      {
        id: 202,
        entryDate: "2026-12-05",
        kind: "adjustment",
        origin: "manual",
        description: "Wallet top-up",
        source: null,
        documentId: null,
        reversesEntryId: null,
        postings: [
          { id: 3, accountId: 10, categoryId: null, amount: "500.00", originalAmount: null, originalCurrency: null, fxRate: null, bucket: "none", memo: "Cash desk" },
          { id: 4, accountId: 12, categoryId: null, amount: "-500.00", originalAmount: null, originalCurrency: null, fxRate: null, bucket: "none", memo: null },
        ],
      },
    ];

    vi.stubGlobal(
      "fetch",
      vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
        const url = typeof input === "string" ? input : input instanceof Request ? input.url : String(input);
        const method = (init?.method ?? (input instanceof Request ? input.method : "GET")).toUpperCase();
        requestedUrls.push(url);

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
              balance: "9650.00",
              balanceAsOf: "2026-12-06",
              isSpendingAccount: true,
              statementDueDay: null,
              coveredTo: "2026-12-31",
              archived: false,
            },
            {
              id: 12,
              kind: "cash",
              name: "Cash wallet",
              institution: "cash",
              maskedIdentifier: "CASH",
              currency: "INR",
              openingDate: "2026-04-01",
              openingBalance: "2000.00",
              balance: "1500.00",
              balanceAsOf: "2026-12-06",
              isSpendingAccount: true,
              statementDueDay: null,
              coveredTo: "2026-12-31",
              archived: false,
            },
          ]);
        }

        if (url.includes("/api/categories") && method === "GET") {
          return jsonResponse([
            { id: 11, kind: "expense", name: "Dining", parentId: null, defaultBucket: "want", isSystem: false, archived: false },
          ]);
        }

        if (url.includes("/api/entries") && method === "GET") {
          const parsed = new URL(url, "http://localhost");
          const origin = parsed.searchParams.get("origin");
          const search = (parsed.searchParams.get("search") ?? "").toLowerCase();
          const filtered = allEntries.filter((entry) => {
            if (origin && entry.origin !== origin) {
              return false;
            }
            if (search) {
              const hitDesc = entry.description.toLowerCase().includes(search);
              const hitMemo = entry.postings.some((p) => (p.memo ?? "").toLowerCase().includes(search));
              return hitDesc || hitMemo;
            }
            return true;
          });
          return jsonResponse({
            items: filtered,
            nextCursor: null,
            totalCount: 60,
            page: Number(parsed.searchParams.get("page") ?? "1"),
            pageSize: Number(parsed.searchParams.get("limit") ?? "25"),
          });
        }

        throw new Error(`Unexpected request: ${method} ${url}`);
      }),
    );

    render(
      <QueryClientProvider client={createAppQueryClient()}>
        <LedgerFilterProvider>
          <MemoryRouter initialEntries={["/ledger"]}>
            <LedgerPage />
          </MemoryRouter>
        </LedgerFilterProvider>
      </QueryClientProvider>,
    );

    expect(await screen.findByText("Cafe latte")).toBeInTheDocument();
    expect(screen.getByText("Verified ₹0.00 net")).toBeInTheDocument();
    expect(screen.getByText("On page: 1 statement · 1 manual")).toBeInTheDocument();
    expect(screen.getByText("Page 1 of 3")).toBeInTheDocument();

    // Selecting an account displays account current balance & page net change card.
    fireEvent.change(screen.getByLabelText("Account"), { target: { value: "10" } });
    expect(await screen.findByText("SBI Main current balance")).toBeInTheDocument();
    expect(screen.getByText("Page net change: +₹150.00")).toBeInTheDocument();

    // Filtering by origin + searching description/memo updates API query parameters.
    fireEvent.change(screen.getByLabelText("Origin"), { target: { value: "manual" } });
    expect(await screen.findByText("Wallet top-up")).toBeInTheDocument();
    expect(screen.queryByText("Cafe latte")).not.toBeInTheDocument();

    fireEvent.change(screen.getByLabelText("Search description or memo"), {
      target: { value: "cash desk" },
    });
    await waitFor(() => {
      expect(requestedUrls.some((u) => u.includes("search=cash+desk") || u.includes("search=cash%20desk"))).toBe(true);
    });

    // Clicking Amount header updates sortBy=amount and pagination Next updates page=2.
    fireEvent.click(screen.getByRole("button", { name: /Amount/ }));
    await waitFor(() => {
      expect(requestedUrls.some((u) => u.includes("sortBy=amount"))).toBe(true);
    });

    fireEvent.click(screen.getByRole("button", { name: "Next page" }));
    await waitFor(() => {
      expect(requestedUrls.some((u) => u.includes("page=2"))).toBe(true);
    });
  });

  it("supports manual presets, auto-balance, flip signs, duplicate, CSV export, and inspector drawer", async () => {
    let capturedBlobText = "";
    const originalCreateObjectUrl = URL.createObjectURL;
    const originalRevokeObjectUrl = URL.revokeObjectURL;
    const createObjectUrlSpy = vi.fn((blob: Blob | MediaSource) => {
      if (blob instanceof Blob) {
        void blob.text().then((text) => {
          capturedBlobText = text;
        });
      }
      return "blob:truetally-test";
    });
    const revokeObjectUrlSpy = vi.fn();
    URL.createObjectURL = createObjectUrlSpy;
    URL.revokeObjectURL = revokeObjectUrlSpy;

    const entry101: EntryItem = {
      id: 101,
      entryDate: "2026-12-05",
      kind: "spend",
      origin: "derived",
      description: "=Formula & Spice, Inc",
      source: { accountId: 10, lineKey: "b".repeat(64) },
      documentId: 9,
      reversesEntryId: null,
      postings: [
        { id: 1, accountId: 10, categoryId: null, amount: "-400.00", originalAmount: null, originalCurrency: null, fxRate: null, bucket: "none", memo: null },
        { id: 2, accountId: null, categoryId: 11, amount: "400.00", originalAmount: null, originalCurrency: null, fxRate: null, bucket: "need", memo: null },
      ],
    };
    const entry105: EntryItem = {
      id: 105,
      entryDate: "2026-12-06",
      kind: "adjustment",
      origin: "manual",
      description: "Reversal of spice bill",
      source: null,
      documentId: null,
      reversesEntryId: 101,
      postings: [
        { id: 3, accountId: 10, categoryId: null, amount: "400.00", originalAmount: null, originalCurrency: null, fxRate: null, bucket: "none", memo: "=SUM(A1)" },
        { id: 4, accountId: null, categoryId: 11, amount: "-400.00", originalAmount: null, originalCurrency: null, fxRate: null, bucket: "need", memo: null },
      ],
    };

    try {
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
                name: "SBI Main",
                institution: "sbi",
                maskedIdentifier: "5951",
                currency: "INR",
                openingDate: "2026-04-01",
                openingBalance: "10000.00",
                balance: "9600.00",
                balanceAsOf: "2026-12-06",
                isSpendingAccount: true,
                statementDueDay: null,
                coveredTo: "2026-12-31",
                archived: false,
              },
            ]);
          }

          if (url.includes("/api/categories") && method === "GET") {
            return jsonResponse([
              { id: 11, kind: "expense", name: "Groceries", parentId: null, defaultBucket: "need", isSystem: false, archived: false },
            ]);
          }

          if (url.endsWith("/api/entries/101") && method === "GET") {
            return jsonResponse(entry101);
          }

          if (url.includes("/api/entries") && method === "GET") {
            // Return only reversal #105 initially so clicking Reverses #101 exercises fetchEntry(101).
            return jsonResponse({ items: [entry105], nextCursor: null, totalCount: 1, page: 1, pageSize: 25 });
          }

          throw new Error(`Unexpected request: ${method} ${url}`);
        }),
      );

      render(
        <QueryClientProvider client={createAppQueryClient()}>
          <LedgerFilterProvider>
            <MemoryRouter initialEntries={["/ledger"]}>
              <Routes>
                <Route path="/ledger" element={<LedgerPage />} />
                <Route path="/review" element={<div>Review route landed</div>} />
              </Routes>
            </MemoryRouter>
          </LedgerFilterProvider>
        </QueryClientProvider>,
      );

      expect(await screen.findByText("Reversal of spice bill")).toBeInTheDocument();

      // Open manual form, test preset + Balance auto-fill + Flip signs.
      fireEvent.click(screen.getByRole("button", { name: "New manual entry" }));
      fireEvent.click(screen.getByRole("button", { name: "Cash spend" }));
      expect((screen.getByLabelText("Entry kind") as HTMLSelectElement).value).toBe("spend");
      expect(screen.getByText(/Account outflow/)).toBeInTheDocument();

      fireEvent.change(screen.getByLabelText("Posting 1 amount"), { target: { value: "250" } });
      fireEvent.click(screen.getByRole("button", { name: "Balance" }));
      expect(screen.getByText("Posting sum: ₹0.00")).toBeInTheDocument();

      fireEvent.click(screen.getByRole("button", { name: "Flip signs" }));
      expect(screen.getByLabelText("Toggle negative sign for Posting 1 amount")).toHaveAttribute("aria-pressed", "true");
      expect(screen.getByLabelText("Toggle negative sign for Posting 2 amount")).toHaveAttribute("aria-pressed", "false");

      // Duplicate entry copies description and postings without reversesEntryId.
      fireEvent.click(screen.getByRole("button", { name: "Duplicate entry 105" }));
      expect((screen.getByLabelText("Description") as HTMLInputElement).value).toBe("Reversal of spice bill");
      expect(screen.getByText("Copied template from entry #105.")).toBeInTheDocument();
      expect((screen.getByLabelText("Reverses entry ID (optional)") as HTMLInputElement).value).toBe("");
      fireEvent.click(screen.getByRole("button", { name: "Close manual entry" }));

      // Open EntryDetailDrawer for #105, inspect reversed #101 via API, and export CSV safely.
      fireEvent.click(screen.getByRole("button", { name: "Inspect entry 105" }));
      expect(await screen.findByText("Balanced double-entry (net ₹0.00)")).toBeInTheDocument();

      fireEvent.click(screen.getByRole("button", { name: "Reverses #101 →" }));
      expect(await screen.findByText("=Formula & Spice, Inc")).toBeInTheDocument();
      expect(screen.getByRole("button", { name: "View statement" })).toBeInTheDocument();

      // Export CSV neutralizes leading formula characters and includes entry rows.
      fireEvent.click(screen.getByRole("button", { name: "Export CSV" }));
      expect(await screen.findByText("Exported 1 ledger entry to CSV.")).toBeInTheDocument();
      await waitFor(() => {
        expect(capturedBlobText).toContain("Entry ID,Date,Origin,Kind,Description");
        expect(capturedBlobText).toContain("Reversal of spice bill");
        expect(capturedBlobText).toContain("'=SUM(A1)");
      });

      // Trace line in Review navigates cleanly to /review.
      fireEvent.click(screen.getByRole("button", { name: "Trace line in Review" }));
      expect(await screen.findByText("Review route landed")).toBeInTheDocument();
    } finally {
      URL.createObjectURL = originalCreateObjectUrl;
      URL.revokeObjectURL = originalRevokeObjectUrl;
    }
  });
});
