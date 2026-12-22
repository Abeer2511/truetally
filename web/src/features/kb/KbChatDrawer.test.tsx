import { useState } from "react";
import { QueryClientProvider } from "@tanstack/react-query";
import { fireEvent, render, screen, waitFor } from "@testing-library/react";
import { MemoryRouter } from "react-router";
import { describe, expect, it, vi } from "vitest";
import { createAppQueryClient } from "@/app/App";
import { KbChatDrawer, type ChatTurn } from "./KbChatDrawer";

function jsonResponse(body: unknown, status = 200): Response {
  return new Response(JSON.stringify(body), {
    status,
    headers: { "Content-Type": "application/json" },
  });
}

function DrawerHarness({ onClose = vi.fn() }: { onClose?: () => void }) {
  const [turns, setTurns] = useState<ChatTurn[]>([]);
  return (
    <QueryClientProvider client={createAppQueryClient()}>
      <MemoryRouter>
        <KbChatDrawer open onClose={onClose} turns={turns} onTurnsChange={setTurns} />
      </MemoryRouter>
    </QueryClientProvider>
  );
}

describe("KbChatDrawer", () => {
  it("shows setup warning when Vector Store ID is missing", async () => {
    vi.stubGlobal(
      "fetch",
      vi.fn(async (input: RequestInfo | URL) => {
        const url = typeof input === "string" ? input : input instanceof Request ? input.url : String(input);
        if (url.endsWith("/api/settings")) {
          return jsonResponse({ llmKbVectorStoreId: null });
        }
        throw new Error(`Unexpected request: ${url}`);
      }),
    );

    render(<DrawerHarness />);
    expect(await screen.findByText("Vector Store ID not set yet")).toBeInTheDocument();
    expect(screen.getByRole("link", { name: "Settings" })).toHaveAttribute("href", "/settings");
  });

  it("sends multi-turn KB chat requests, displays citations, and clears on New chat", async () => {
    const sentBodies: Array<{ messages: Array<{ role: string; content: string }> }> = [];

    vi.stubGlobal(
      "fetch",
      vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
        const url = typeof input === "string" ? input : input instanceof Request ? input.url : String(input);
        const method = (init?.method ?? (input instanceof Request ? input.method : "GET")).toUpperCase();

        if (url.endsWith("/api/settings") && method === "GET") {
          return jsonResponse({ llmKbVectorStoreId: "vs_test_123" });
        }

        if (url.endsWith("/api/kb/chat") && method === "POST") {
          const text = typeof init?.body === "string" ? init.body : await (input as Request).text();
          sentBodies.push(JSON.parse(text) as { messages: Array<{ role: string; content: string }> });
          return jsonResponse({
            reply: "Use a **Transfer** entry and split out the interest row.",
            citations: [{ fileId: "file_1", filename: "01-rd-maturity-split.md" }],
            modelReturned: "gpt-6-luna",
            inputTokens: 900,
            outputTokens: 120,
            costUsd: "0.000552",
            llmCallId: sentBodies.length,
          });
        }

        throw new Error(`Unexpected request: ${method} ${url}`);
      }),
    );

    render(<DrawerHarness />);

    const input = screen.getByLabelText("Ask the knowledge base");
    fireEvent.change(input, { target: { value: "How do I split an RD maturity?" } });
    fireEvent.click(screen.getByRole("button", { name: "Send question" }));

    expect(await screen.findByText("01-rd-maturity-split.md")).toBeInTheDocument();
    expect(screen.getByText("Transfer")).toBeInTheDocument();
    expect(sentBodies).toHaveLength(1);
    expect(sentBodies[0].messages).toEqual([
      { role: "user", content: "How do I split an RD maturity?" },
    ]);

    // Follow-up includes prior history.
    fireEvent.change(input, { target: { value: "What about TDS?" } });
    fireEvent.click(screen.getByRole("button", { name: "Send question" }));

    await waitFor(() => {
      expect(sentBodies).toHaveLength(2);
    });
    expect(sentBodies[1].messages).toHaveLength(3);
    expect(sentBodies[1].messages[2]).toEqual({ role: "user", content: "What about TDS?" });

    // New chat resets turns.
    fireEvent.click(screen.getByRole("button", { name: "New chat" }));
    expect(screen.queryByText("01-rd-maturity-split.md")).not.toBeInTheDocument();
  });
});
