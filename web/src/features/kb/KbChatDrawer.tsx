import { Fragment, useEffect, useRef, useState, type FormEvent, type KeyboardEvent, type ReactNode } from "react";
import { createPortal } from "react-dom";
import { AnimatePresence, motion, useReducedMotion } from "motion/react";
import { Link } from "react-router";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { BookMarked, MessageSquareText, RotateCcw, Send, X } from "lucide-react";
import {
  askKbChat,
  fetchSettings,
  type KbChatCitation,
  type KbChatMessage,
} from "@/api/client";
import { toDisplayErrorMessage } from "@/lib/errors";
import { cn } from "@/lib/utils";
import { Button } from "@/ui/button";
import { CopyButton } from "@/ui/copy-button";
import { TT_DURATION_DISCLOSURE_S, TT_EASE } from "@/ui/motion-tokens";

export interface ChatTurn {
  id: string;
  role: "user" | "assistant";
  content: string;
  citations?: KbChatCitation[];
  modelReturned?: string;
  costUsd?: string;
}

const MAX_HISTORY_MESSAGES = 20;
const INLINE_TOKEN_REGEX = /(`[^`]+`|\*\*[^*]+\*\*|\*[^*]+\*)/g;

function renderInlineMarkdown(text: string): ReactNode[] {
  const parts = text.split(INLINE_TOKEN_REGEX);
  return parts.map((part, idx) => {
    if (part.startsWith("`") && part.endsWith("`") && part.length >= 2) {
      return (
        <code
          key={idx}
          className="rounded-sm bg-surface-raised px-1 py-0 font-mono text-xs text-foreground"
        >
          {part.slice(1, -1)}
        </code>
      );
    }

    if (part.startsWith("**") && part.endsWith("**") && part.length >= 4) {
      return (
        <strong key={idx} className="font-semibold text-foreground">
          {renderInlineMarkdown(part.slice(2, -2))}
        </strong>
      );
    }

    if (part.startsWith("*") && part.endsWith("*") && part.length >= 2) {
      return (
        <span key={idx} className="font-medium text-foreground">
          {part.slice(1, -1)}
        </span>
      );
    }

    return <Fragment key={idx}>{part}</Fragment>;
  });
}

function renderReplyMarkdown(text: string): ReactNode[] {
  const lines = text.replace(/\r\n/g, "\n").replace(/\r/g, "\n").split("\n");
  const nodes: ReactNode[] = [];
  let i = 0;

  while (i < lines.length) {
    const trimmed = lines[i].trim();
    if (trimmed.length === 0) {
      i += 1;
      continue;
    }

    if (/^[-*]\s+/.test(trimmed)) {
      const items: string[] = [];
      while (i < lines.length && /^[-*]\s+/.test(lines[i].trim())) {
        items.push(lines[i].trim().replace(/^[-*]\s+/, "").trim());
        i += 1;
      }
      nodes.push(
        <ul key={`ul-${i}`} className="list-disc space-y-1 pl-5 text-sm leading-relaxed">
          {items.map((item, idx) => (
            <li key={idx}>{renderInlineMarkdown(item)}</li>
          ))}
        </ul>,
      );
      continue;
    }

    if (/^\d+\.\s+/.test(trimmed)) {
      const items: string[] = [];
      while (i < lines.length && /^\d+\.\s+/.test(lines[i].trim())) {
        items.push(lines[i].trim().replace(/^\d+\.\s+/, "").trim());
        i += 1;
      }
      nodes.push(
        <ol key={`ol-${i}`} className="list-decimal space-y-1 pl-5 text-sm leading-relaxed">
          {items.map((item, idx) => (
            <li key={idx}>{renderInlineMarkdown(item)}</li>
          ))}
        </ol>,
      );
      continue;
    }

    const headingMatch = /^(#{1,4})\s+(.+)$/.exec(trimmed);
    if (headingMatch) {
      nodes.push(
        <p key={`h-${i}`} className="text-sm font-semibold text-foreground">
          {renderInlineMarkdown(headingMatch[2].trim())}
        </p>,
      );
      i += 1;
      continue;
    }

    const paraLines: string[] = [];
    while (
      i < lines.length
      && lines[i].trim().length > 0
      && !/^[-*]\s+/.test(lines[i].trim())
      && !/^\d+\.\s+/.test(lines[i].trim())
      && !/^#{1,4}\s+/.test(lines[i].trim())
    ) {
      paraLines.push(lines[i].trim());
      i += 1;
    }
    if (paraLines.length > 0) {
      nodes.push(
        <p key={`p-${i}`} className="text-sm leading-relaxed">
          {renderInlineMarkdown(paraLines.join(" "))}
        </p>,
      );
    }
  }

  return nodes;
}

export interface KbChatDrawerProps {
  open: boolean;
  onClose: () => void;
  turns: ChatTurn[];
  onTurnsChange: (next: ChatTurn[]) => void;
  returnFocusRef?: { current: HTMLButtonElement | null };
}

export function KbChatDrawer({
  open,
  onClose,
  turns,
  onTurnsChange,
  returnFocusRef,
}: KbChatDrawerProps) {
  const queryClient = useQueryClient();
  const [draft, setDraft] = useState("");
  const inputRef = useRef<HTMLTextAreaElement | null>(null);
  const endRef = useRef<HTMLDivElement | null>(null);

  const settingsQuery = useQuery({
    queryKey: ["settings"],
    queryFn: fetchSettings,
    enabled: open,
    retry: false,
  });

  const vectorStoreId = settingsQuery.data?.llmKbVectorStoreId ?? null;
  const isConfigured = typeof vectorStoreId === "string" && vectorStoreId.trim().startsWith("vs_");

  const chatMutation = useMutation({
    mutationFn: askKbChat,
    onSuccess: (response, variables) => {
      const assistantTurn: ChatTurn = {
        id: `a-${response.llmCallId}-${Date.now()}`,
        role: "assistant",
        content: response.reply,
        citations: response.citations,
        modelReturned: response.modelReturned,
        costUsd: response.costUsd,
      };
      onTurnsChange([
        ...turns,
        {
          id: `u-${Date.now()}-${variables.messages.length}`,
          role: "user",
          content: variables.messages[variables.messages.length - 1].content,
        },
        assistantTurn,
      ]);
      setDraft("");
      void queryClient.invalidateQueries({ queryKey: ["llm-usage"] });
    },
  });

  useEffect(() => {
    if (!open) {
      return;
    }

    inputRef.current?.focus();

    function handleKeyDown(event: globalThis.KeyboardEvent) {
      if (event.key === "Escape") {
        onClose();
        returnFocusRef?.current?.focus();
      }
    }

    window.addEventListener("keydown", handleKeyDown);
    return () => {
      window.removeEventListener("keydown", handleKeyDown);
    };
  }, [open, onClose, returnFocusRef]);

  useEffect(() => {
    if (open && endRef.current && typeof endRef.current.scrollIntoView === "function") {
      endRef.current.scrollIntoView({ behavior: "smooth", block: "end" });
    }
  }, [open, turns, chatMutation.isPending]);

  const reducedMotion = useReducedMotion();

  function submitQuestion() {
    const question = draft.trim();
    if (!question || chatMutation.isPending) {
      return;
    }

    const history: KbChatMessage[] = [
      ...turns.map((t): KbChatMessage => ({ role: t.role, content: t.content })),
      { role: "user" as const, content: question },
    ].slice(-MAX_HISTORY_MESSAGES);

    chatMutation.mutate({ messages: history });
  }

  function handleFormSubmit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    submitQuestion();
  }

  function handleInputKeyDown(event: KeyboardEvent<HTMLTextAreaElement>) {
    if (event.key === "Enter" && !event.shiftKey) {
      event.preventDefault();
      submitQuestion();
    }
  }

  function handleNewChat() {
    chatMutation.reset();
    onTurnsChange([]);
    setDraft("");
    inputRef.current?.focus();
  }

  const drawerNode = (
    <AnimatePresence>
      {open ? (
        <div
          className="fixed inset-0 z-50 flex justify-end"
          role="dialog"
          aria-modal="true"
          aria-label="Ask Knowledge Base"
        >
          <motion.div
            initial={reducedMotion ? false : { opacity: 0 }}
            animate={{ opacity: 1 }}
            exit={reducedMotion ? { opacity: 0, transition: { duration: 0 } } : { opacity: 0 }}
            transition={{ duration: reducedMotion ? 0 : TT_DURATION_DISCLOSURE_S, ease: TT_EASE }}
            className="fixed inset-0 bg-backdrop"
            aria-hidden="true"
            onClick={() => {
              onClose();
              returnFocusRef?.current?.focus();
            }}
          />

          <motion.aside
            initial={reducedMotion ? false : { x: "100%", opacity: 0.85 }}
            animate={{ x: 0, opacity: 1 }}
            exit={
              reducedMotion
                ? { opacity: 0, transition: { duration: 0 } }
                : { x: "100%", opacity: 0.85 }
            }
            transition={{ duration: reducedMotion ? 0 : TT_DURATION_DISCLOSURE_S, ease: TT_EASE }}
            className="tt-glass-strong relative z-10 flex h-full w-full max-w-drawer flex-col border-l border-border"
          >
        <header className="flex min-h-topbar items-center justify-between gap-2 border-b border-border px-4 py-2">
          <div className="flex items-center gap-2 min-w-0">
            <MessageSquareText className="size-icon-sm shrink-0 text-primary" strokeWidth={1.5} aria-hidden="true" />
            <h2 className="truncate text-base font-medium text-foreground">Ask KB</h2>
          </div>

          <div className="flex items-center gap-1">
            {turns.length > 0 ? (
              <Button
                type="button"
                variant="ghost"
                size="sm"
                onClick={handleNewChat}
                disabled={chatMutation.isPending}
              >
                <RotateCcw className="size-icon-sm" strokeWidth={1.5} aria-hidden="true" />
                <span>New chat</span>
              </Button>
            ) : null}
            <Button
              type="button"
              variant="ghost"
              size="icon"
              aria-label="Close Ask KB"
              onClick={() => {
                onClose();
                returnFocusRef?.current?.focus();
              }}
            >
              <X className="size-icon-sm" strokeWidth={1.5} aria-hidden="true" />
            </Button>
          </div>
        </header>

        <div className="border-b border-border bg-background px-4 py-2">
          <p className="text-xs text-muted-foreground">
            Searches your OpenAI Vector Store KB only. No ledger entries, transactions, or balances are sent.
          </p>
        </div>

        <div className="tt-rubberband-scroll flex-1 space-y-4 overflow-y-auto p-4">
          {settingsQuery.isSuccess && !isConfigured ? (
            <div className="space-y-2 rounded-md border border-border bg-warning-soft p-3 text-sm text-warning">
              <p className="font-medium">Vector Store ID not set yet</p>
              <p className="text-xs">
                Add your OpenAI Platform Vector Store ID (starting with <code>vs_</code>) in{" "}
                <Link
                  to="/settings"
                  onClick={onClose}
                  className="font-medium underline"
                >
                  Settings
                </Link>{" "}
                to start asking questions.
              </p>
            </div>
          ) : null}

          {turns.length === 0 && !chatMutation.isPending ? (
            <div className="space-y-2 rounded-md border border-border bg-background p-4 text-sm text-secondary-foreground">
              <p className="font-medium text-foreground">Ask a usage or labelling question</p>
              <p className="text-xs text-muted-foreground">
                Examples: &ldquo;How do I split an RD maturity credit?&rdquo; or &ldquo;When should I use Transfer instead of pairing?&rdquo;
              </p>
            </div>
          ) : null}

          {turns.map((turn) => (
            <div
              key={turn.id}
              className={cn(
                "flex flex-col gap-1.5",
                turn.role === "user" ? "items-end" : "items-start",
              )}
            >
              <div
                className={cn(
                  "max-w-full rounded-md px-3 py-2",
                  turn.role === "user"
                    ? "bg-primary-soft text-sm text-foreground"
                    : "w-full border border-border bg-background text-secondary-foreground",
                )}
              >
                {turn.role === "user" ? (
                  <p className="whitespace-pre-wrap text-sm">{turn.content}</p>
                ) : (
                  <div className="space-y-2">{renderReplyMarkdown(turn.content)}</div>
                )}

                {turn.role === "assistant" && turn.citations && turn.citations.length > 0 ? (
                  <div className="mt-3 flex flex-wrap items-center gap-1.5 border-t border-border pt-2">
                    <BookMarked className="size-icon-sm text-muted-foreground" strokeWidth={1.5} aria-hidden="true" />
                    <span className="text-xs text-muted-foreground">Sources:</span>
                    {turn.citations.map((citation, idx) => (
                      <span
                        key={`${citation.fileId ?? citation.filename}-${idx}`}
                        className="rounded-sm bg-surface-raised px-2 py-0.5 text-xs text-foreground"
                      >
                        {citation.filename}
                      </span>
                    ))}
                  </div>
                ) : null}
              </div>

              {turn.role === "assistant" ? (
                <div className="flex flex-wrap items-center gap-2 px-1 text-xs tabular-nums text-muted-foreground">
                  <CopyButton
                    value={turn.content}
                    label="Copy answer"
                    ariaLabel="Copy assistant answer"
                    variant="ghost"
                  />
                  {turn.costUsd ? (
                    <span>
                      {turn.modelReturned ?? "AI"} · ${turn.costUsd}
                    </span>
                  ) : null}
                </div>
              ) : null}
            </div>
          ))}

          {chatMutation.isPending ? (
            <div className="flex flex-col items-end gap-2">
              {draft.trim().length > 0 ? (
                <div className="max-w-full rounded-md bg-primary-soft px-3 py-2 text-sm text-foreground">
                  <p className="whitespace-pre-wrap">{draft.trim()}</p>
                </div>
              ) : null}
              <div className="w-full rounded-md border border-border bg-background px-3 py-2 text-xs text-muted-foreground">
                Searching your knowledge base...
              </div>
            </div>
          ) : null}

          {chatMutation.isError ? (
            <div
              className="rounded-md border border-destructive bg-destructive-soft p-3 text-sm text-destructive"
              role="alert"
            >
              {toDisplayErrorMessage(chatMutation.error, "Could not get an answer from the knowledge base.")}
            </div>
          ) : null}

          <div ref={endRef} />
        </div>

        <form onSubmit={handleFormSubmit} className="border-t border-border bg-surface-raised p-4">
          <div className="flex items-end gap-2">
            <label htmlFor="kb-chat-input" className="sr-only">
              Ask the knowledge base
            </label>
            <textarea
              ref={inputRef}
              id="kb-chat-input"
              rows={2}
              value={draft}
              onChange={(event) => setDraft(event.target.value)}
              onKeyDown={handleInputKeyDown}
              placeholder={
                settingsQuery.isSuccess && !isConfigured
                  ? "Configure Vector Store ID in Settings first..."
                  : "Ask about labelling, transfers, deposits..."
              }
              disabled={chatMutation.isPending || (settingsQuery.isSuccess && !isConfigured)}
              className="min-h-nav-row flex-1 resize-none rounded-md border border-input bg-card px-3 py-2 text-sm text-foreground placeholder:text-muted-foreground focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-primary/30 disabled:bg-surface-raised disabled:text-muted-foreground"
            />
            <Button
              type="submit"
              size="icon"
              aria-label="Send question"
              disabled={
                chatMutation.isPending
                || draft.trim().length === 0
                || (settingsQuery.isSuccess && !isConfigured)
              }
            >
              <Send className="size-icon-sm" strokeWidth={1.5} aria-hidden="true" />
            </Button>
          </div>
          <p className="mt-2 text-xs text-muted-foreground">
            Press Enter to send, Shift+Enter for a new line. Chat resets on page refresh.
          </p>
        </form>
      </motion.aside>
        </div>
      ) : null}
    </AnimatePresence>
  );

  if (typeof document !== "undefined" && document.body) {
    return createPortal(drawerNode, document.body);
  }
  return drawerNode;
}
