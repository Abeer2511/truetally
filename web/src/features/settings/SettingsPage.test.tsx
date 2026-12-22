import { QueryClientProvider } from "@tanstack/react-query";
import { fireEvent, render, screen, waitFor } from "@testing-library/react";
import { MemoryRouter } from "react-router";
import { describe, expect, it, vi } from "vitest";
import { createAppQueryClient } from "@/app/App";
import { SettingsPage } from "./SettingsPage";

function jsonResponse(body: unknown, status = 200): Response {
  return new Response(JSON.stringify(body), {
    status,
    headers: { "Content-Type": "application/json" },
  });
}

describe("SettingsPage", () => {
  it("loads settings, validates invalid inputs, and submits PATCH /api/settings", async () => {
    let savedBody: Record<string, unknown> | null = null;

    vi.stubGlobal(
      "fetch",
      vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
        const url = typeof input === "string" ? input : input instanceof Request ? input.url : String(input);
        const method = (init?.method ?? (input instanceof Request ? input.method : "GET")).toUpperCase();

        if (url.endsWith("/api/settings") && method === "GET") {
          return jsonResponse({
            llmModel: "gpt-4o-mini",
            llmKbVectorStoreId: null,
            llmSoftWarningUsd: "2.00",
            llmMaxInputTokensPerDoc: 40000,
            casparserPythonPath: null,
            split503020: { need: 50, want: 30, savings: 20 },
            sessionIdleMinutes: 30,
            externalBackupPath: null,
          });
        }

        if (url.endsWith("/api/settings") && method === "PATCH") {
          const text = typeof init?.body === "string" ? init.body : await (input as Request).text();
          savedBody = JSON.parse(text) as Record<string, unknown>;
          return jsonResponse(savedBody);
        }

        throw new Error(`Unexpected request: ${method} ${url}`);
      }),
    );

    render(
      <QueryClientProvider client={createAppQueryClient()}>
        <MemoryRouter>
          <SettingsPage />
        </MemoryRouter>
      </QueryClientProvider>,
    );

    const modelInput = (await screen.findByLabelText("OpenAI model")) as HTMLInputElement;
    expect(modelInput.value).toBe("gpt-4o-mini");

    // Spaces in model rejected client-side without PATCH.
    fireEvent.change(modelInput, { target: { value: "bad model" } });
    fireEvent.click(screen.getByRole("button", { name: "Save settings" }));
    expect(await screen.findByRole("alert")).toHaveTextContent("no spaces");
    expect(savedBody).toBeNull();

    // Invalid Vector Store ID rejected client-side.
    fireEvent.change(modelInput, { target: { value: "gpt-5-mini" } });
    fireEvent.change(screen.getByLabelText("OpenAI Vector Store ID (Ask KB)"), {
      target: { value: "invalid_id" },
    });
    fireEvent.click(screen.getByRole("button", { name: "Save settings" }));
    expect(await screen.findByRole("alert")).toHaveTextContent("start with vs_");
    expect(savedBody).toBeNull();

    // Non-100 split rejected client-side.
    fireEvent.change(screen.getByLabelText("OpenAI Vector Store ID (Ask KB)"), {
      target: { value: "vs_abc123" },
    });
    fireEvent.change(screen.getByLabelText("Need target (%)"), { target: { value: "60" } });
    fireEvent.click(screen.getByRole("button", { name: "Save settings" }));
    expect(await screen.findByRole("alert")).toHaveTextContent("adding up to 100");
    expect(savedBody).toBeNull();

    // Valid edit saves cleanly.
    fireEvent.change(screen.getByLabelText("Need target (%)"), { target: { value: "55" } });
    fireEvent.change(screen.getByLabelText("Want target (%)"), { target: { value: "25" } });
    fireEvent.change(screen.getByLabelText("Soft monthly AI cost warning (USD)"), {
      target: { value: "5" },
    });
    fireEvent.change(screen.getByLabelText("Auto-lock timeout (minutes)"), {
      target: { value: "45" },
    });
    fireEvent.change(screen.getByLabelText("External backup mirror folder"), {
      target: { value: "D:\\Backup" },
    });

    fireEvent.click(screen.getByRole("button", { name: "Save settings" }));

    await waitFor(() => {
      expect(savedBody).toEqual({
        llmModel: "gpt-5-mini",
        llmKbVectorStoreId: "vs_abc123",
        llmSoftWarningUsd: "5.00",
        llmMaxInputTokensPerDoc: 40000,
        casparserPythonPath: null,
        split503020: { need: 55, want: 25, savings: 20 },
        sessionIdleMinutes: 45,
        externalBackupPath: "D:\\Backup",
      });
    });
    expect(await screen.findByRole("status")).toHaveTextContent("Settings saved.");
  });
});
