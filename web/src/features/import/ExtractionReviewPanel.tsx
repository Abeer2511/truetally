import { useEffect, useState } from "react";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { AlertCircle, CheckCircle2 } from "lucide-react";
import {
  discardExtractionReview,
  fetchExtractionReviews,
  updateExtractionReview,
  type ExtractionReview,
} from "@/api/client";
import { toDisplayErrorMessage } from "@/lib/errors";
import { Button } from "@/ui/button";
import { StatusBadge } from "@/ui/status-badge";

function formatPrettyJson(raw: string): string {
  try {
    return JSON.stringify(JSON.parse(raw), null, 2);
  } catch {
    return raw;
  }
}

interface ExtractionSummary {
  maskedAccountNumber: string | null;
  periodStart: string | null;
  periodEnd: string | null;
  openingBalance: string | null;
  closingBalance: string | null;
  lineCount: number | null;
}

function summarizeExtraction(raw: string): ExtractionSummary | null {
  try {
    const parsed = JSON.parse(raw) as Record<string, unknown>;
    if (!parsed || typeof parsed !== "object") {
      return null;
    }

    const lines = Array.isArray(parsed.lines)
      ? parsed.lines
      : Array.isArray(parsed.rows)
        ? parsed.rows
        : null;
    const asOf = typeof parsed.asOfDate === "string" ? parsed.asOfDate : null;
    return {
      maskedAccountNumber:
        typeof parsed.maskedAccountNumber === "string"
          ? parsed.maskedAccountNumber
          : typeof parsed.accountNumber === "string"
            ? parsed.accountNumber
            : null,
      periodStart: typeof parsed.periodStart === "string" ? parsed.periodStart : asOf,
      periodEnd: typeof parsed.periodEnd === "string" ? parsed.periodEnd : asOf,
      openingBalance:
        typeof parsed.openingBalance === "string" ? parsed.openingBalance : null,
      closingBalance:
        typeof parsed.closingBalance === "string" ? parsed.closingBalance : null,
      lineCount: lines ? lines.length : null,
    };
  } catch {
    return null;
  }
}

export function ExtractionReviewPanel({
  onPromotedToStaged,
}: {
  onPromotedToStaged?: (documentId: number) => void;
}) {
  const queryClient = useQueryClient();
  const reviewsQuery = useQuery({
    queryKey: ["extraction-reviews", "open"],
    queryFn: () => fetchExtractionReviews("open"),
  });

  const openReviews = reviewsQuery.data ?? [];
  const [selectedId, setSelectedId] = useState<number | null>(null);
  const [editedJson, setEditedJson] = useState("");
  const [notice, setNotice] = useState<string | null>(null);
  const [errorText, setErrorText] = useState<string | null>(null);

  const activeReview: ExtractionReview | null =
    openReviews.find((r) => r.id === selectedId) ?? openReviews[0] ?? null;

  useEffect(() => {
    if (!activeReview) {
      setEditedJson("");
      return;
    }

    setSelectedId(activeReview.id);
    setEditedJson(formatPrettyJson(activeReview.extractedJson));
  }, [activeReview?.id, activeReview?.extractedJson]);

  const summary = activeReview ? summarizeExtraction(editedJson) : null;

  const updateMutation = useMutation({
    mutationFn: ({
      reviewId,
      extractedJson,
      acceptReconciliationGap,
    }: {
      reviewId: number;
      extractedJson: string;
      acceptReconciliationGap?: boolean;
    }) => updateExtractionReview(reviewId, { extractedJson, acceptReconciliationGap }),
    onSuccess: (updated) => {
      setErrorText(null);
      if (updated.state === "fixed") {
        setNotice(
          `Document #${updated.documentId} passed checks and is now staged for Preview & Commit.`,
        );
        void queryClient.invalidateQueries({ queryKey: ["extraction-reviews"] });
        void queryClient.invalidateQueries({ queryKey: ["documents"] });
        onPromotedToStaged?.(updated.documentId);
      } else {
        setNotice(null);
        setEditedJson(updated.extractedJson);
        void queryClient.invalidateQueries({ queryKey: ["extraction-reviews"] });
      }
    },
    onError: (err) => {
      setNotice(null);
      setErrorText(toDisplayErrorMessage(err, "Could not re-check the extraction."));
    },
  });

  const discardMutation = useMutation({
    mutationFn: (reviewId: number) => discardExtractionReview(reviewId),
    onSuccess: (discarded) => {
      setErrorText(null);
      setNotice(`Discarded extraction review #${discarded.id}.`);
      void queryClient.invalidateQueries({ queryKey: ["extraction-reviews"] });
      void queryClient.invalidateQueries({ queryKey: ["documents"] });
    },
    onError: (err) => {
      setNotice(null);
      setErrorText(toDisplayErrorMessage(err, "Could not discard the extraction review."));
    },
  });

  if (reviewsQuery.isLoading || (openReviews.length === 0 && !notice && !errorText)) {
    return null;
  }

  return (
    <section className="rounded-lg border border-warning bg-card p-5">
      <div className="flex flex-wrap items-center justify-between gap-3">
        <div>
          <h2 className="text-base font-medium text-foreground">
            Extraction reviews needing attention ({openReviews.length})
          </h2>
          <p className="mt-1 text-xs text-muted-foreground">
            Nothing was posted to the ledger. Fix the extracted fields below against the source page
            text and re-check to stage for preview.
          </p>
        </div>
        {openReviews.length > 1 ? (
          <select
            aria-label="Select extraction review"
            value={activeReview?.id ?? ""}
            onChange={(event) => setSelectedId(Number(event.target.value))}
            className="h-nav-row rounded-md border border-input bg-card px-3 text-sm text-foreground"
          >
            {openReviews.map((review) => (
              <option key={review.id} value={review.id}>
                Review #{review.id} · Document #{review.documentId} ({review.docType})
              </option>
            ))}
          </select>
        ) : null}
      </div>

      {notice ? (
        <div
          role="status"
          className="mt-3 flex items-center gap-2 rounded-md border border-positive bg-positive-soft px-3 py-2 text-xs text-positive"
        >
          <CheckCircle2 className="h-icon-sm w-icon-sm shrink-0" aria-hidden="true" />
          <span>{notice}</span>
        </div>
      ) : null}

      {errorText ? (
        <div
          role="alert"
          className="mt-3 flex items-center gap-2 rounded-md border border-destructive bg-destructive-soft px-3 py-2 text-xs text-destructive"
        >
          <AlertCircle className="h-icon-sm w-icon-sm shrink-0" aria-hidden="true" />
          <span>{errorText}</span>
        </div>
      ) : null}

      {activeReview ? (
        <div className="mt-4 flex flex-col gap-4">
          <div className="rounded-md border border-warning bg-warning-soft px-3 py-2 text-xs text-warning">
            <div className="flex flex-wrap items-center gap-2">
              <StatusBadge tone="warn" label={activeReview.failedCheck ?? "check_failed"} />
              <span className="font-medium">
                Document #{activeReview.documentId} ({activeReview.docType})
              </span>
            </div>
            {activeReview.failedDetail ? (
              <p className="mt-1 tabular-nums">{activeReview.failedDetail}</p>
            ) : null}
          </div>

          <div className="grid grid-cols-1 gap-4 lg:grid-cols-2">
            <div className="flex flex-col gap-1.5">
              <h3 className="text-xs font-medium text-secondary-foreground">Source document pages</h3>
              <div className="tt-rubberband-scroll max-h-scroll-md overflow-y-auto rounded-md border border-border bg-background p-3 text-xs text-foreground">
                {activeReview.sourcePages.length === 0 ? (
                  <p className="text-muted-foreground">No extracted text pages stored for this file.</p>
                ) : (
                  <div className="space-y-3">
                    {activeReview.sourcePages.map((page) => (
                      <div key={page.pageNumber}>
                        <p className="font-medium text-muted-foreground">Page {page.pageNumber}</p>
                        <pre className="mt-1 whitespace-pre-wrap font-mono text-xs leading-relaxed">
                          {page.lines.join("\n")}
                        </pre>
                      </div>
                    ))}
                  </div>
                )}
              </div>
            </div>

            <div className="flex flex-col gap-2">
              {summary ? (
                <div className="rounded-md border border-border bg-background p-3 text-xs text-foreground">
                  <p className="font-medium text-secondary-foreground">Extracted summary</p>
                  <dl className="mt-2 grid grid-cols-2 gap-x-4 gap-y-1 tabular-nums">
                    <div>
                      <dt className="text-muted-foreground">Card / Account</dt>
                      <dd className="font-medium">{summary.maskedAccountNumber ?? "—"}</dd>
                    </div>
                    <div>
                      <dt className="text-muted-foreground">Lines</dt>
                      <dd className="font-medium">{summary.lineCount ?? "—"}</dd>
                    </div>
                    <div>
                      <dt className="text-muted-foreground">Period</dt>
                      <dd className="font-medium">
                        {summary.periodStart && summary.periodEnd
                          ? `${summary.periodStart} to ${summary.periodEnd}`
                          : "—"}
                      </dd>
                    </div>
                    <div>
                      <dt className="text-muted-foreground">Opening → Closing</dt>
                      <dd className="font-medium">
                        {summary.openingBalance ?? "—"} → {summary.closingBalance ?? "—"}
                      </dd>
                    </div>
                  </dl>
                </div>
              ) : null}

              <details className="rounded-md border border-border bg-background p-3">
                <summary className="cursor-pointer select-none text-xs font-medium text-secondary-foreground">
                  Extracted JSON (click to expand &amp; edit)
                </summary>
                <div className="mt-2 flex flex-col gap-1.5">
                  <label
                    htmlFor={`extraction-json-${activeReview.id}`}
                    className="text-xs font-medium text-secondary-foreground"
                  >
                    Extracted JSON (editable)
                  </label>
                  <textarea
                    id={`extraction-json-${activeReview.id}`}
                    rows={12}
                    value={editedJson}
                    onChange={(event) => setEditedJson(event.target.value)}
                    className="w-full rounded-md border border-input bg-card p-3 font-mono text-xs text-foreground"
                  />
                </div>
              </details>
              <div className="flex flex-wrap justify-end gap-2">
                <Button
                  type="button"
                  variant="ghost"
                  size="sm"
                  disabled={discardMutation.isPending || updateMutation.isPending}
                  onClick={() => discardMutation.mutate(activeReview.id)}
                >
                  Discard
                </Button>
                {activeReview.docType === "indmoney_holdings" &&
                activeReview.failedCheck === "holdings_wallet_reconciliation" ? (
                  <Button
                    type="button"
                    variant="outline"
                    size="sm"
                    disabled={updateMutation.isPending || discardMutation.isPending}
                    onClick={() =>
                      updateMutation.mutate({
                        reviewId: activeReview.id,
                        extractedJson: editedJson,
                        acceptReconciliationGap: true,
                      })
                    }
                  >
                    {updateMutation.isPending ? "Checking..." : "Confirm holdings & stage"}
                  </Button>
                ) : null}
                <Button
                  type="button"
                  size="sm"
                  disabled={updateMutation.isPending || discardMutation.isPending}
                  onClick={() =>
                    updateMutation.mutate({
                      reviewId: activeReview.id,
                      extractedJson: editedJson,
                    })
                  }
                >
                  {updateMutation.isPending ? "Checking..." : "Re-check & stage"}
                </Button>
              </div>
              {activeReview.docType === "indmoney_holdings" &&
              activeReview.failedCheck === "holdings_wallet_reconciliation" ? (
                <p className="text-xs text-muted-foreground">
                  If older buys are outside INDmoney&apos;s wallet export range, click{" "}
                  <strong>Confirm holdings &amp; stage</strong> to accept these holdings as-is
                  (row math is still verified and your INR ledger balances are unaffected).
                </p>
              ) : null}
            </div>
          </div>
        </div>
      ) : null}
    </section>
  );
}
