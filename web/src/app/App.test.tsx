import { fireEvent, render, screen, waitFor } from "@testing-library/react";
import { describe, expect, it, vi } from "vitest";
import { App, createAppQueryClient } from "./App";

function jsonResponse(body: unknown, status = 200): Response {
  return new Response(JSON.stringify(body), {
    status,
    headers: { "Content-Type": "application/json" },
  });
}

function problemResponse(status: number, code: string, title: string, detail?: string): Response {
  return new Response(
    JSON.stringify({
      type: `https://truetally.local/problems/${code}`,
      title,
      status,
      code,
      detail,
    }),
    {
      status,
      headers: { "Content-Type": "application/problem+json" },
    },
  );
}

describe("Unlock flow and app shell", () => {
  it("hides financial shell when locked and unlocks into the shell", async () => {
    let unlocked = false;
    const fetchMock = vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
      const url = typeof input === "string" ? input : input instanceof Request ? input.url : String(input);
      const method = (init?.method ?? (input instanceof Request ? input.method : "GET")).toUpperCase();

      if (url.endsWith("/api/session") && method === "GET") {
        return jsonResponse({
          unlocked,
          idleExpiresAt: unlocked ? "2026-12-08T09:00:00Z" : null,
          lockedOutUntil: null,
        });
      }

      if (url.endsWith("/api/session/unlock") && method === "POST") {
        unlocked = true;
        return new Response(null, { status: 204 });
      }

      if (url.endsWith("/api/session/lock") && method === "POST") {
        unlocked = false;
        return new Response(null, { status: 204 });
      }

      if (url.endsWith("/api/health") && method === "GET") {
        return jsonResponse({
          components: [
            { name: "database", status: "ok", message: "OK", fix: null },
          ],
          lastImportAt: "2026-12-01T10:00:00Z",
          lastBackupAt: "2026-12-08T06:00:00Z",
          lastExternalCopyAt: null,
          lastRestoreVerifiedAt: null,
          failedJobs: 0,
          appVersion: "0.1.0",
        });
      }

      if (
        (url.includes("/api/accounts")
          || url.includes("/api/transfers")
          || url.includes("/api/extraction-reviews")
          || url.endsWith("/api/months"))
        && method === "GET"
      ) {
        return jsonResponse([]);
      }

      if (url.includes("/api/entries") && method === "GET") {
        return jsonResponse({ items: [], nextCursor: null });
      }

      if (url.includes("/api/analytics/spending/trend") && method === "GET") {
        return jsonResponse([]);
      }

      if (url.includes("/api/analytics/spending") && method === "GET") {
        return jsonResponse({
          month: "2026-12",
          monthState: "open",
          isPartial: false,
          asOf: "2026-12-08",
          total: "0.00",
          incomeBase: "0.00",
          byBucket: { need: "0.00", want: "0.00", savings: "0.00", unclassified: "0.00" },
          byCategory: [],
          unlabelled: { amount: "0.00", share: 0, count: 0 },
          cashShare: 0,
        });
      }

      throw new Error(`Unexpected request: ${method} ${url}`);
    });

    vi.stubGlobal("fetch", fetchMock);

    render(<App queryClient={createAppQueryClient()} />);

    expect(await screen.findByRole("heading", { name: "TrueTally" })).toBeInTheDocument();
    expect(screen.queryByRole("navigation", { name: "Primary" })).not.toBeInTheDocument();
    expect(screen.queryByText(/Last backup:/)).not.toBeInTheDocument();

    fireEvent.change(screen.getByLabelText("Passphrase"), { target: { value: "dev" } });
    fireEvent.click(screen.getByRole("button", { name: "Unlock" }));

    expect(await screen.findByRole("navigation", { name: "Primary" })).toBeInTheDocument();
    for (const label of ["Dashboard", "Import", "Review", "Ledger", "Accounts", "Months", "Health"]) {
      expect(screen.getByRole("link", { name: label })).toBeInTheDocument();
    }
    expect(screen.getByLabelText("Selected month")).toBeInTheDocument();
    expect(await screen.findByText("Last import:")).toBeInTheDocument();
    expect(screen.getByText("Last backup:")).toBeInTheDocument();
    expect(screen.getByText("Everyday")).toBeInTheDocument();
    expect(screen.getByText("Portfolio")).toBeInTheDocument();
    expect(screen.getByText("System")).toBeInTheDocument();

    fireEvent.click(screen.getByRole("button", { name: "Lock" }));
    expect(await screen.findByRole("heading", { name: "TrueTally" })).toBeInTheDocument();
  });

  it("shows validation, wrong-passphrase, and lockout errors", async () => {
    let lockedOutUntil: string | null = null;
    let attempts = 0;

    const fetchMock = vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
      const url = typeof input === "string" ? input : input instanceof Request ? input.url : String(input);
      const method = (init?.method ?? (input instanceof Request ? input.method : "GET")).toUpperCase();

      if (url.endsWith("/api/session") && method === "GET") {
        return jsonResponse({
          unlocked: false,
          idleExpiresAt: null,
          lockedOutUntil,
        });
      }

      if (url.endsWith("/api/session/unlock") && method === "POST") {
        attempts += 1;
        if (attempts >= 2) {
          lockedOutUntil = "2099-12-08T10:00:00Z";
          return problemResponse(429, "too_many_attempts", "Too many attempts");
        }
        return problemResponse(401, "wrong_passphrase", "Wrong passphrase");
      }

      throw new Error(`Unexpected request: ${method} ${url}`);
    });

    vi.stubGlobal("fetch", fetchMock);

    render(<App queryClient={createAppQueryClient()} />);

    await screen.findByRole("heading", { name: "TrueTally" });

    // Empty passphrase validation
    fireEvent.click(screen.getByRole("button", { name: "Unlock" }));
    expect(screen.getByRole("alert")).toHaveTextContent("Enter a passphrase between 1 and 200 characters.");

    // Wrong passphrase
    fireEvent.change(screen.getByLabelText("Passphrase"), { target: { value: "bad" } });
    fireEvent.click(screen.getByRole("button", { name: "Unlock" }));
    expect(await screen.findByRole("alert")).toHaveTextContent("Wrong passphrase");

    // Lockout (429)
    fireEvent.click(screen.getByRole("button", { name: "Unlock" }));
    await waitFor(() => {
      expect(screen.getByRole("status")).toHaveTextContent("Unlocking is locked until");
    });
    expect(screen.getByRole("button", { name: "Unlock" })).toBeDisabled();
  });

  it("returns to Unlock screen when a protected call receives 401 locked", async () => {
    window.history.replaceState({}, "", "/accounts");
    let unlocked = true;

    const fetchMock = vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
      const url = typeof input === "string" ? input : input instanceof Request ? input.url : String(input);
      const method = (init?.method ?? (input instanceof Request ? input.method : "GET")).toUpperCase();

      if (url.endsWith("/api/session") && method === "GET") {
        return jsonResponse({
          unlocked,
          idleExpiresAt: unlocked ? "2026-12-08T09:00:00Z" : null,
          lockedOutUntil: null,
        });
      }

      if (url.endsWith("/api/health") && method === "GET") {
        return jsonResponse({
          components: [{ name: "database", status: "ok", message: "OK", fix: null }],
          lastImportAt: null,
          lastBackupAt: null,
          lastExternalCopyAt: null,
          lastRestoreVerifiedAt: null,
          failedJobs: 0,
          appVersion: "0.1.0",
        });
      }

      if (url.includes("/api/accounts") && method === "GET") {
        unlocked = false;
        return problemResponse(401, "locked", "Locked", "Unlock TrueTally with your passphrase.");
      }

      throw new Error(`Unexpected request: ${method} ${url}`);
    });

    vi.stubGlobal("fetch", fetchMock);

    render(<App queryClient={createAppQueryClient()} />);

    expect(await screen.findByRole("heading", { name: "TrueTally" })).toBeInTheDocument();
  });

  it("always opens Dashboard (/) after unlocking even when locked on another route", async () => {
    window.history.replaceState({}, "", "/accounts");
    let unlocked = false;

    const fetchMock = vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
      const url = typeof input === "string" ? input : input instanceof Request ? input.url : String(input);
      const method = (init?.method ?? (input instanceof Request ? input.method : "GET")).toUpperCase();

      if (url.endsWith("/api/session") && method === "GET") {
        return jsonResponse({
          unlocked,
          idleExpiresAt: unlocked ? "2026-12-23T09:00:00Z" : null,
          lockedOutUntil: null,
        });
      }

      if (url.endsWith("/api/session/unlock") && method === "POST") {
        unlocked = true;
        return new Response(null, { status: 204 });
      }

      if (url.endsWith("/api/health") && method === "GET") {
        return jsonResponse({
          components: [{ name: "database", status: "ok", message: "OK", fix: null }],
          lastImportAt: null,
          lastBackupAt: null,
          lastExternalCopyAt: null,
          lastRestoreVerifiedAt: null,
          failedJobs: 0,
          appVersion: "0.1.0",
        });
      }

      if (url.includes("/api/analytics/spending/trend")) {
        return jsonResponse([]);
      }

      if (url.includes("/api/analytics/spending")) {
        return jsonResponse({
          month: "2026-12",
          monthState: "open",
          isPartial: false,
          asOf: "2026-12-23",
          total: "0.00",
          incomeBase: "0.00",
          byBucket: { need: "0.00", want: "0.00", savings: "0.00", unclassified: "0.00" },
          byCategory: [],
          unlabelled: { amount: "0.00", share: 0, count: 0 },
          cashShare: 0,
        });
      }

      if (url.includes("/api/entries")) {
        return jsonResponse({ items: [], nextCursor: null });
      }

      return jsonResponse([]);
    });

    vi.stubGlobal("fetch", fetchMock);

    render(<App queryClient={createAppQueryClient()} />);

    expect(await screen.findByRole("heading", { name: "TrueTally" })).toBeInTheDocument();
    fireEvent.change(screen.getByLabelText("Passphrase"), { target: { value: "dev" } });
    fireEvent.click(screen.getByRole("button", { name: "Unlock" }));

    expect(await screen.findByRole("heading", { name: "Dashboard" })).toBeInTheDocument();
    expect(window.location.pathname).toBe("/");
  });
});
