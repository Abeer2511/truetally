import { QueryClientProvider } from "@tanstack/react-query";
import { fireEvent, render, screen, waitFor } from "@testing-library/react";
import { MemoryRouter } from "react-router";
import { describe, expect, it, vi } from "vitest";
import { createAppQueryClient } from "@/app/App";
import { AccountsPage } from "@/features/accounts/AccountsPage";
import { HealthPage } from "./HealthPage";

function jsonResponse(body: unknown, status = 200): Response {
  return new Response(JSON.stringify(body), {
    status,
    headers: { "Content-Type": "application/json" },
  });
}

describe("HealthPage", () => {
  it("renders components, runs backup now, downloads diagnostic bundle, and toggles external confirmation", async () => {
    let copiedToExternal = false;
    let backupTriggered = false;

    const fetchMock = vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
      const url = typeof input === "string" ? input : input instanceof Request ? input.url : String(input);
      const method = (init?.method ?? (input instanceof Request ? input.method : "GET")).toUpperCase();

      if (url.endsWith("/api/health") && method === "GET") {
        return jsonResponse({
          components: [
            { name: "database", status: "ok", message: "Database connected.", fix: null },
            {
              name: "external_drive",
              status: copiedToExternal ? "ok" : "warn",
              message: copiedToExternal
                ? "External backup copy confirmed within the last 30 days."
                : "No backup has been confirmed copied to an external drive yet.",
              fix: copiedToExternal ? null : "Copy to external drive and confirm.",
            },
          ],
          lastImportAt: null,
          lastBackupAt: "2026-12-08T06:00:00Z",
          lastExternalCopyAt: copiedToExternal ? "2026-12-08T07:00:00Z" : null,
          lastRestoreVerifiedAt: null,
          failedJobs: 0,
          appVersion: "0.1.0",
        });
      }

      if (url.endsWith("/api/backups") && method === "GET") {
        return jsonResponse([
          {
            id: 42,
            reason: "manual",
            status: "done",
            startedAt: "2026-12-08T06:00:00Z",
            finishedAt: "2026-12-08T06:00:05Z",
            sizeBytes: 2048,
            copiedToMirror: true,
            copiedToExternal,
            externalConfirmedAt: copiedToExternal ? "2026-12-08T07:00:00Z" : null,
            restoreVerifiedAt: null,
          },
        ]);
      }

      if (url.endsWith("/api/backups") && method === "POST") {
        backupTriggered = true;
        return jsonResponse({ jobId: 99 }, 202);
      }

      if (url.endsWith("/api/backups/42") && method === "PATCH") {
        const bodyText = typeof init?.body === "string" ? init.body : await (input as Request).text();
        const parsed = JSON.parse(bodyText) as { copiedToExternal: boolean };
        copiedToExternal = parsed.copiedToExternal;
        return jsonResponse({
          id: 42,
          reason: "manual",
          status: "done",
          startedAt: "2026-12-08T06:00:00Z",
          finishedAt: "2026-12-08T06:00:05Z",
          sizeBytes: 2048,
          copiedToMirror: true,
          copiedToExternal,
          externalConfirmedAt: copiedToExternal ? "2026-12-08T07:00:00Z" : null,
          restoreVerifiedAt: null,
        });
      }

      if (url.endsWith("/api/jobs") && method === "GET") {
        return jsonResponse([]);
      }

      if (url.endsWith("/api/jobs/99") && method === "GET") {
        return jsonResponse({
          id: 99,
          kind: "backup",
          subjectId: null,
          status: "done",
          attempts: 1,
          errorCode: null,
          errorDetail: null,
          startedAt: "2026-12-08T06:05:00Z",
          finishedAt: "2026-12-08T06:05:02Z",
        });
      }

      if (url.endsWith("/api/diagnostics/bundle") && method === "GET") {
        return jsonResponse({
          appVersion: "0.1.0",
          generatedAt: "2026-12-08T07:10:00Z",
          parsers: [],
          jobs: [],
          tableCounts: { accounts: 4 },
          logLines: [],
        });
      }

      throw new Error(`Unexpected request: ${method} ${url}`);
    });

    vi.stubGlobal("fetch", fetchMock);
    const originalCreateObjectUrl = URL.createObjectURL;
    const originalRevokeObjectUrl = URL.revokeObjectURL;
    const createObjectUrlSpy = vi.fn(() => "blob:diagnostics");
    const revokeObjectUrlSpy = vi.fn();
    URL.createObjectURL = createObjectUrlSpy;
    URL.revokeObjectURL = revokeObjectUrlSpy;
    const clickSpy = vi.spyOn(HTMLAnchorElement.prototype, "click").mockImplementation(() => {});

    try {
      render(
        <QueryClientProvider client={createAppQueryClient()}>
          <MemoryRouter>
            <HealthPage />
          </MemoryRouter>
        </QueryClientProvider>,
      );

      expect(await screen.findByText("Database connected.")).toBeInTheDocument();
      expect(screen.getByText("External drive copy")).toBeInTheDocument();

      // External drive confirmation checkbox
      const checkbox = screen.getByLabelText(/Copied to external drive/i) as HTMLInputElement;
      expect(checkbox.checked).toBe(false);
      fireEvent.click(checkbox);
      await waitFor(() => {
        expect(screen.getByText("External backup copy confirmed within the last 30 days.")).toBeInTheDocument();
      });

      // Back up now
      fireEvent.click(screen.getByRole("button", { name: "Back up now" }));
      await waitFor(() => {
        expect(backupTriggered).toBe(true);
        expect(screen.getByText("Backup job #99 completed.")).toBeInTheDocument();
      });

      // Diagnostic bundle download
      fireEvent.click(screen.getByRole("button", { name: "Download diagnostic bundle" }));
      await waitFor(() => {
        expect(createObjectUrlSpy).toHaveBeenCalledTimes(1);
        expect(clickSpy).toHaveBeenCalledTimes(1);
        expect(revokeObjectUrlSpy).toHaveBeenCalledWith("blob:diagnostics");
      });
    } finally {
      URL.createObjectURL = originalCreateObjectUrl;
      URL.revokeObjectURL = originalRevokeObjectUrl;
    }
  });

  it("renders AccountsPage with Indian-grouped money", async () => {
    vi.stubGlobal(
      "fetch",
      vi.fn(async (input: RequestInfo | URL) => {
        const url = typeof input === "string" ? input : input instanceof Request ? input.url : String(input);
        if (url.includes("/api/accounts")) {
          return jsonResponse([
            {
              id: 1,
              kind: "savings",
              name: "SBI Savings (Dev)",
              institution: "sbi",
              maskedIdentifier: "1234",
              currency: "INR",
              openingDate: "2026-01-01",
              openingBalance: "141250.00",
              balance: "141250.00",
              balanceAsOf: "2026-01-01",
              isSpendingAccount: true,
              statementDueDay: null,
              coveredTo: null,
              archived: false,
            },
          ]);
        }

        return jsonResponse([]);
      }),
    );

    render(
      <QueryClientProvider client={createAppQueryClient()}>
        <MemoryRouter>
          <AccountsPage />
        </MemoryRouter>
      </QueryClientProvider>,
    );

    expect(await screen.findByText("SBI Savings (Dev)")).toBeInTheDocument();
    expect(screen.getByText("₹1,41,250.00")).toBeInTheDocument();
  });

  it("shows linked document filename, error detail, and live retry progress for failed parse jobs", async () => {
    let retriedJobId: number | null = null;
    let jobStatus: "failed" | "pending" = "failed";

    vi.stubGlobal(
      "fetch",
      vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
        const url = typeof input === "string" ? input : input instanceof Request ? input.url : String(input);
        const method = (init?.method ?? (input instanceof Request ? input.method : "GET")).toUpperCase();

        if (url.endsWith("/api/health") && method === "GET") {
          return jsonResponse({
            components: [
              { name: "database", status: "ok", message: "Database connected.", fix: null },
              { name: "jobs", status: "warn", message: "1 failed job.", fix: "Retry failed jobs." },
            ],
            lastImportAt: null,
            lastBackupAt: null,
            lastExternalCopyAt: null,
            lastRestoreVerifiedAt: null,
            failedJobs: jobStatus === "failed" ? 1 : 0,
            appVersion: "0.1.0",
          });
        }

        if (url.endsWith("/api/backups") && method === "GET") {
          return jsonResponse([]);
        }

        if (url.endsWith("/api/jobs") && method === "GET") {
          return jsonResponse([
            {
              id: 20,
              kind: "parse_document",
              subjectId: 12,
              status: jobStatus,
              attempts: 1,
              errorCode: jobStatus === "failed" ? "balance_check_failed" : null,
              errorDetail:
                jobStatus === "failed"
                  ? "running_balance at page 9, row 1: expected 47678.27, found 42678.27"
                  : null,
              startedAt: jobStatus === "failed" ? "2026-12-10T13:40:00Z" : null,
              finishedAt: jobStatus === "failed" ? "2026-12-10T13:40:01Z" : null,
              updatedAt:
                jobStatus === "failed" ? "2026-12-10T13:40:01Z" : "2026-12-10T14:25:00Z",
            },
          ]);
        }

        if (url.endsWith("/api/documents") && method === "GET") {
          return jsonResponse([
            {
              id: 12,
              docType: "sbi_statement",
              accountId: null,
              originalFilename: "sbi-0926.pdf",
              pageCount: 11,
              status: "rejected",
              rejectCode: "balance_check_failed",
              rejectDetail: "running_balance at page 9, row 1: expected 47678.27, found 42678.27",
              parserName: "sbi_statement",
              parserVersion: "1.0.0",
              receivedAt: "2026-12-10T13:40:00Z",
              committedAt: null,
              jobId: 20,
            },
          ]);
        }

        if (url.endsWith("/api/jobs/20/retry") && method === "POST") {
          retriedJobId = 20;
          jobStatus = "pending";
          return jsonResponse({ jobId: 20 }, 202);
        }

        throw new Error(`Unexpected request: ${method} ${url}`);
      }),
    );

    render(
      <QueryClientProvider client={createAppQueryClient()}>
        <MemoryRouter>
          <HealthPage />
        </MemoryRouter>
      </QueryClientProvider>,
    );

    expect(await screen.findByText("sbi-0926.pdf")).toBeInTheDocument();
    expect(screen.getByText(/Doc #12 · sbi_statement/)).toBeInTheDocument();
    expect(screen.getByText("balance_check_failed")).toBeInTheDocument();
    expect(
      screen.getByText("running_balance at page 9, row 1: expected 47678.27, found 42678.27"),
    ).toBeInTheDocument();
    expect(
      screen.getByText(/balance or total check on the statement did not add up/),
    ).toBeInTheDocument();
    expect(screen.getByText("Attempt 1")).toBeInTheDocument();

    fireEvent.click(screen.getByRole("button", { name: "Retry" }));
    await waitFor(() => {
      expect(retriedJobId).toBe(20);
      expect(screen.getByText("Checking status every 1.5s...")).toBeInTheDocument();
    });
    expect(screen.getByText("Retrying (prior attempts: 1)")).toBeInTheDocument();
    expect(
      screen.getByText("Queued for retry — waiting for background worker (polls every 2s)..."),
    ).toBeInTheDocument();
    expect(screen.getByText(/Retry queued:/)).toBeInTheDocument();
  });

  it("requires wipe confirmation and passphrase before resetting imports, handles wrong passphrase, and displays reset summary", async () => {
    const resetRequests: Array<{ passphrase: string; confirmWipe: boolean }> = [];

    vi.stubGlobal(
      "fetch",
      vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
        const url = typeof input === "string" ? input : input instanceof Request ? input.url : String(input);
        const method = (init?.method ?? (input instanceof Request ? input.method : "GET")).toUpperCase();

        if (url.endsWith("/api/health") && method === "GET") {
          return jsonResponse({
            components: [{ name: "database", status: "ok", message: "Database connected.", fix: null }],
            lastImportAt: "2026-12-09T10:00:00Z",
            lastBackupAt: "2026-12-09T09:00:00Z",
            lastExternalCopyAt: null,
            lastRestoreVerifiedAt: null,
            failedJobs: 0,
            appVersion: "0.1.0",
          });
        }

        if (url.endsWith("/api/backups") && method === "GET") {
          return jsonResponse([]);
        }

        if (url.endsWith("/api/jobs") && method === "GET") {
          return jsonResponse([]);
        }

        if (url.endsWith("/api/imports/reset") && method === "POST") {
          const bodyText =
            typeof init?.body === "string"
              ? init.body
              : input instanceof Request
                ? await input.clone().text()
                : "{}";
          const payload = JSON.parse(bodyText) as { passphrase: string; confirmWipe: boolean };
          resetRequests.push(payload);

          if (payload.passphrase !== "dev") {
            return jsonResponse(
              {
                type: "about:blank",
                title: "Wrong passphrase",
                status: 401,
                code: "wrong_passphrase",
                detail: "Unlock passphrase is wrong.",
              },
              401,
            );
          }

          return jsonResponse({
            backupRunId: 55,
            documentsDeleted: 11,
            linesDeleted: 140,
            entriesDeleted: 95,
            manualEntriesDeleted: 18,
            accountsOpeningReset: 4,
            labelsDeleted: 80,
            transferLinksDeleted: 4,
            monthClosesDeleted: 3,
            importSessionsDeleted: 2,
            jobsDeleted: 12,
          });
        }

        throw new Error(`Unexpected request: ${method} ${url}`);
      }),
    );

    render(
      <QueryClientProvider client={createAppQueryClient()}>
        <MemoryRouter>
          <HealthPage />
        </MemoryRouter>
      </QueryClientProvider>,
    );

    const openResetButton = await screen.findByRole("button", { name: /Reset imports & ledger/i });
    fireEvent.click(openResetButton);

    expect(screen.getByText("Complete ledger & import wipe")).toBeInTheDocument();

    const confirmCheckbox = screen.getByRole("checkbox", {
      name: /I understand this permanently wipes all imported statements, manual ledger entries, and reviews, and sets every account opening balance to ₹0\.00\./i,
    });
    const passphraseInput = screen.getByLabelText("Unlock passphrase") as HTMLInputElement;
    const submitButton = screen.getByRole("button", { name: "Confirm & reset" });

    expect(submitButton).toBeDisabled();

    fireEvent.click(confirmCheckbox);
    expect(submitButton).toBeDisabled();

    fireEvent.change(passphraseInput, { target: { value: "wrong" } });
    expect(submitButton).not.toBeDisabled();

    fireEvent.click(submitButton);
    expect(await screen.findByText("Wrong passphrase. Nothing was deleted.")).toBeInTheDocument();
    expect(passphraseInput.value).toBe("");

    fireEvent.change(passphraseInput, { target: { value: "dev" } });
    fireEvent.click(submitButton);

    expect(await screen.findByText("Reset complete")).toBeInTheDocument();
    expect(
      screen.getByText(
        "Removed 11 document(s), 140 line(s), 80 review(s), 95 derived entry(ies), and 18 manual entry(ies); reset 4 account opening balance(s) to ₹0.00. Saved backup #55 first.",
      ),
    ).toBeInTheDocument();
    expect(resetRequests).toEqual([
      { passphrase: "wrong", confirmWipe: true },
      { passphrase: "dev", confirmWipe: true },
    ]);
  });

  it("renders openai_key component and AI extraction local usage summary", async () => {
    vi.stubGlobal(
      "fetch",
      vi.fn(async (input: RequestInfo | URL) => {
        const url = typeof input === "string" ? input : input instanceof Request ? input.url : String(input);

        if (url.endsWith("/api/health")) {
          return jsonResponse({
            components: [
              { name: "database", status: "ok", message: "Database connected.", fix: null },
              {
                name: "openai_key",
                status: "warn",
                message: "OpenAI API key is set, and last AI call failed (http_error).",
                fix: "Check your key or OpenAI quota.",
              },
            ],
            lastImportAt: null,
            lastBackupAt: null,
            lastExternalCopyAt: null,
            lastRestoreVerifiedAt: null,
            failedJobs: 0,
            appVersion: "0.1.0",
          });
        }

        if (url.endsWith("/api/backups") || url.endsWith("/api/jobs")) {
          return jsonResponse([]);
        }

        if (url.includes("/api/llm/usage")) {
          return jsonResponse({
            month: "2026-12",
            model: "gpt-4o-mini",
            openAiKeyConfigured: true,
            callCount: 4,
            inputTokens: 12000,
            outputTokens: 1800,
            totalCostUsd: "0.024500",
            softWarningUsd: "0.02",
            softWarningTriggered: true,
            lastCallOutcome: "http_error",
            lastCallAt: "2026-12-12T10:00:00Z",
            recentCalls: [],
          });
        }

        throw new Error(`Unexpected request: ${url}`);
      }),
    );

    render(
      <QueryClientProvider client={createAppQueryClient()}>
        <MemoryRouter>
          <HealthPage />
        </MemoryRouter>
      </QueryClientProvider>,
    );

    expect(await screen.findByText("OpenAI API key")).toBeInTheDocument();
    expect(screen.getByText("Last call failed")).toBeInTheDocument();
    expect(screen.getByText("$0.024500 USD")).toBeInTheDocument();
    expect(screen.getByText(/reached the soft warning threshold/)).toBeInTheDocument();
    expect(screen.getByRole("link", { name: "AI & app settings" })).toHaveAttribute(
      "href",
      "/settings",
    );
  });

  it("renders all 8 system checks in a 2x4 icon grid and wraps recent backups in a fixed-height scroll container", async () => {
    const components = [
      "database",
      "jobs",
      "backups",
      "external_drive",
      "data_key",
      "disk_space",
      "restore_test",
      "openai_key",
    ].map((name) => ({
      name,
      status: "ok",
      message: `${name} healthy.`,
      fix: null,
    }));

    const backups = Array.from({ length: 15 }, (_, idx) => ({
      id: idx + 1,
      reason: "scheduled",
      status: "done",
      startedAt: `2026-12-0${(idx % 9) + 1}T06:00:00Z`,
      finishedAt: `2026-12-0${(idx % 9) + 1}T06:00:05Z`,
      sizeBytes: 2048 + idx * 128,
      copiedToMirror: true,
      copiedToExternal: false,
      externalConfirmedAt: null,
      restoreVerifiedAt: null,
    }));

    vi.stubGlobal(
      "fetch",
      vi.fn(async (input: RequestInfo | URL) => {
        const url = typeof input === "string" ? input : input instanceof Request ? input.url : String(input);
        if (url.endsWith("/api/health")) {
          return jsonResponse({
            components,
            lastImportAt: null,
            lastBackupAt: "2026-12-09T06:00:00Z",
            lastExternalCopyAt: null,
            lastRestoreVerifiedAt: null,
            failedJobs: 0,
            appVersion: "0.1.0",
          });
        }
        if (url.endsWith("/api/backups")) {
          return jsonResponse(backups);
        }
        if (url.endsWith("/api/jobs") || url.includes("/api/llm/usage")) {
          return jsonResponse(url.endsWith("/api/jobs") ? [] : {
            month: "2026-12",
            model: "gpt-4o-mini",
            openAiKeyConfigured: true,
            callCount: 0,
            inputTokens: 0,
            outputTokens: 0,
            totalCostUsd: "0.000000",
            softWarningUsd: "2.00",
            softWarningTriggered: false,
            lastCallOutcome: null,
            lastCallAt: null,
            recentCalls: [],
          });
        }
        throw new Error(`Unexpected request: ${url}`);
      }),
    );

    render(
      <QueryClientProvider client={createAppQueryClient()}>
        <MemoryRouter>
          <HealthPage />
        </MemoryRouter>
      </QueryClientProvider>,
    );

    const grid = await screen.findByRole("list", { name: "System checks grid" });
    expect(grid.className).toContain("lg:grid-cols-4");
    const cards = Array.from(grid.querySelectorAll("li"));
    expect(cards.length).toBe(8);
    expect(cards.every((card) => card.querySelectorAll("svg").length >= 2)).toBe(true);

    const backupsScroll = screen.getByTestId("recent-backups-scroll");
    expect(backupsScroll.className).toContain("overflow-auto");
    expect(backupsScroll.style.height).toBe("calc(var(--sidebar-width) + var(--space-16))");
  });
});
