import { useEffect, useId, useMemo, useState } from "react";
import { createPortal } from "react-dom";
import { motion, useReducedMotion } from "motion/react";
import { useQuery } from "@tanstack/react-query";
import { X } from "lucide-react";
import { fetchImportPreview, type Account, type DocType } from "@/api/client";
import { formatDateOnly } from "@/lib/dates";
import { toDisplayErrorMessage } from "@/lib/errors";
import { formatMoney } from "@/lib/money";
import { Button } from "@/ui/button";
import { TT_DURATION_DISCLOSURE_S, TT_EASE } from "@/ui/motion-tokens";
import { StatusBadge } from "@/ui/status-badge";
import { ExtractedLinesTable, type PreviewLineHighlight } from "./ExtractedLinesTable";

export interface ImportPreviewSource {
  documentId: number;
  filename: string;
  accountId?: number | null;
  highlightLine?: PreviewLineHighlight | null;
}

const INDMONEY_DOC_TYPES = new Set<DocType>([
  "indmoney_lrs",
  "indmoney_wallet",
  "indmoney_holdings",
]);

export function ImportPreviewDialog({
  source,
  accounts,
  onClose,
}: {
  source: ImportPreviewSource | null;
  accounts: Account[];
  onClose: () => void;
}) {
  const titleId = useId();
  const reducedMotion = useReducedMotion();
  const [sectionOverride, setSectionOverride] = useState<number | undefined>(undefined);

  useEffect(() => {
    setSectionOverride(undefined);
  }, [source?.documentId, source?.accountId]);

  useEffect(() => {
    if (!source) {
      return;
    }

    function handleKeyDown(event: KeyboardEvent) {
      if (event.key === "Escape") {
        onClose();
      }
    }

    window.addEventListener("keydown", handleKeyDown);
    return () => window.removeEventListener("keydown", handleKeyDown);
  }, [source, onClose]);

  const previewQuery = useQuery({
    queryKey: ["import-preview", source?.documentId ?? null, sectionOverride ?? "default"],
    queryFn: () => fetchImportPreview(source!.documentId, sectionOverride),
    enabled: source !== null,
    retry: false,
  });

  const accountById = useMemo(
    () => new Map<number, Account>(accounts.map((a) => [a.id, a])),
    [accounts],
  );

  const preview = previewQuery.data;
  const resolvedSectionIndex =
    sectionOverride ?? preview?.sectionIndex ?? preview?.sections?.[0]?.sectionIndex;

  useEffect(() => {
    if (sectionOverride !== undefined || !source?.accountId || !preview?.sections?.length) {
      return;
    }

    if (preview.accountId === source.accountId) {
      return;
    }

    const matchingSection = preview.sections.find((s) => s.accountId === source.accountId);
    if (matchingSection && matchingSection.sectionIndex !== preview.sectionIndex) {
      setSectionOverride(matchingSection.sectionIndex);
    }
  }, [sectionOverride, source?.accountId, preview]);

  if (!source) {
    return null;
  }

  const linkedAccountId =
    preview?.accountId ?? source.accountId ?? preview?.candidateAccountIds[0] ?? null;
  const linkedAccount = linkedAccountId !== null ? accountById.get(linkedAccountId) : undefined;
  const previewCurrency =
    preview && INDMONEY_DOC_TYPES.has(preview.docType) ? "USD" : "INR";
  const dialogNode = (
    <div
      role="dialog"
      aria-modal="true"
      aria-labelledby={titleId}
      className="fixed inset-0 z-50 flex items-center justify-center bg-backdrop p-4"
      onClick={(event) => {
        if (event.target === event.currentTarget) {
          onClose();
        }
      }}
    >
      <motion.div
        initial={reducedMotion ? false : { opacity: 0, scale: 0.98, y: 8 }}
        animate={{ opacity: 1, scale: 1, y: 0 }}
        transition={{ duration: reducedMotion ? 0 : TT_DURATION_DISCLOSURE_S, ease: TT_EASE }}
        className="flex max-h-full w-full flex-col gap-4 overflow-y-auto rounded-xl border border-border bg-card p-6"
        style={{ maxWidth: "calc(var(--content-max-width) - var(--space-16) * 4)" }}
      >
        <div className="flex items-start justify-between gap-4 border-b border-border pb-3">
          <div>
            <h2 id={titleId} className="text-base font-medium text-foreground">
              Preview: {source.filename}
            </h2>
            {preview ? (
              <p className="mt-0.5 text-xs text-muted-foreground">
                {preview.docType} · Status: {preview.committed ? "committed" : "staged"}
              </p>
            ) : null}
          </div>
          <Button
            type="button"
            variant="ghost"
            size="sm"
            aria-label="Close import preview"
            onClick={onClose}
          >
            <X className="size-icon-sm" aria-hidden="true" />
            Close
          </Button>
        </div>

        {previewQuery.isLoading ? (
          <p className="text-sm text-muted-foreground">Loading import preview...</p>
        ) : previewQuery.isError ? (
          <p className="text-sm text-destructive" role="alert">
            {toDisplayErrorMessage(previewQuery.error, "Could not load import preview.")}
          </p>
        ) : preview ? (
          <div className="flex flex-col gap-4">
            {(preview.sections?.length ?? 0) > 1 ? (
              <div className="flex flex-col gap-1">
                <label
                  htmlFor="modal-preview-section-select"
                  className="text-xs font-medium text-secondary-foreground"
                >
                  Statement section ({(preview.sections ?? []).length} detected)
                </label>
                <select
                  id="modal-preview-section-select"
                  value={resolvedSectionIndex ?? 0}
                  onChange={(event) => setSectionOverride(Number(event.target.value))}
                  className="h-nav-row w-full max-w-unlock rounded-md border border-input bg-card px-3 text-sm text-foreground"
                >
                  {(preview.sections ?? []).map((section) => {
                    const secAccount =
                      section.accountId !== null && section.accountId !== undefined
                        ? accountById.get(section.accountId)
                        : undefined;
                    return (
                      <option key={section.sectionIndex} value={section.sectionIndex}>
                        Section {section.sectionIndex + 1}: {section.accountType}
                        {section.maskedAccountNumber ? ` (${section.maskedAccountNumber})` : ""}
                        {secAccount ? ` → ${secAccount.name}` : ""} · {section.totalLines} line(s)
                      </option>
                    );
                  })}
                </select>
              </div>
            ) : null}

            <div className="grid grid-cols-2 gap-4 sm:grid-cols-3 lg:grid-cols-6">
              <div>
                <p className="text-xs text-muted-foreground">Linked account</p>
                <p className="mt-1 text-sm font-medium text-foreground">
                  {linkedAccount
                    ? `${linkedAccount.name}${linkedAccount.maskedIdentifier ? ` (••${linkedAccount.maskedIdentifier})` : ""}`
                    : linkedAccountId !== null
                      ? `Account #${linkedAccountId}`
                      : "Unassigned"}
                </p>
              </div>
              <div>
                <p className="text-xs text-muted-foreground">Period</p>
                <p className="mt-1 text-sm font-medium text-foreground tabular-nums">
                  {formatDateOnly(preview.periodStart)} – {formatDateOnly(preview.periodEnd)}
                </p>
              </div>
              <div>
                <p className="text-xs text-muted-foreground">Opening balance</p>
                <p className="mt-1 text-sm font-medium text-foreground tabular-nums">
                  {formatMoney(preview.openingBalance, previewCurrency)}
                </p>
              </div>
              <div>
                <p className="text-xs text-muted-foreground">Closing balance</p>
                <p className="mt-1 text-sm font-medium text-foreground tabular-nums">
                  {formatMoney(preview.closingBalance, previewCurrency)}
                </p>
              </div>
              <div>
                <p className="text-xs text-muted-foreground">Lines</p>
                <p className="mt-1 text-sm font-medium text-foreground tabular-nums">
                  {preview.newLines} new · {preview.existingLines} existing ({preview.totalLines} total)
                </p>
              </div>
              <div>
                <p className="text-xs text-muted-foreground">Checks</p>
                <div className="mt-1 flex flex-wrap gap-1">
                  {preview.checks.map((chk) => (
                    <StatusBadge
                      key={chk.name}
                      tone={chk.passed ? "ok" : "down"}
                      label={chk.name}
                    />
                  ))}
                </div>
              </div>
            </div>

            <div className="flex flex-col gap-2">
              <h3 className="text-sm font-medium text-foreground">
                Extracted lines (
                {(preview.lines ?? []).length > 0 ? (preview.lines ?? []).length : preview.totalLines})
              </h3>
              <ExtractedLinesTable
                lines={preview.lines ?? []}
                currency={previewCurrency}
                highlightLine={source.highlightLine}
              />
            </div>
          </div>
        ) : null}
      </motion.div>
    </div>
  );

  if (typeof document !== "undefined" && document.body) {
    return createPortal(dialogNode, document.body);
  }
  return dialogNode;
}
