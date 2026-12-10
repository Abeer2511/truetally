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
});
