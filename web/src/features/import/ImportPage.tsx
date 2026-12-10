import { useEffect, useId, useMemo, useRef, useState } from "react";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { AlertCircle, CheckCircle2, ChevronDown, ChevronRight, FileUp, RotateCcw, Upload } from "lucide-react";
import { Link } from "react-router";
import {
  ApiError,
  commitImport,
  fetchAccounts,
  fetchDocuments,
  fetchImportPreview,
  fetchJob,
  retryJob,
  undoImport,
  uploadDocuments,
  type DocumentItem,
  type ImportResult,
  type PreviewLine,
  type UploadResult,
} from "@/api/client";
import { formatDateOnly, formatTimestamp } from "@/lib/dates";
import { formatMoney } from "@/lib/money";
import { cn } from "@/lib/utils";
import { Button } from "@/ui/button";
import { StatusBadge } from "@/ui/status-badge";

interface ParsedRejectDetail {
  check: string;
  location: string | null;
  expected: string | null;
  found: string | null;
}

const REJECT_DETAIL_PATTERN =
  /^([a-z0-9_]+)\s+at\s+([^:]+)(?::\s*expected\s+([^,]+),\s*found\s+(.+))?$/i;

function parseRejectDetail(detail: string | null | undefined, code: string | null | undefined): ParsedRejectDetail | null {
  if (!detail && !code) {
    return null;
  }

  if (detail) {
    const match = REJECT_DETAIL_PATTERN.exec(detail.trim());
    if (match) {
      return {
        check: match[1],
        location: match[2].trim(),
        expected: match[3]?.trim() ?? null,
        found: match[4]?.trim() ?? null,
      };
    }
  }

  return {
    check: code ?? "rejected",
    location: null,
    expected: null,
    found: detail ?? null,
  };
}

function docStatusTone(status: DocumentItem["status"]): "ok" | "warn" | "down" {
  switch (status) {
    case "committed":
    case "parsed":
      return "ok";
    case "rejected":
      return "down";
    default:
      return "warn";
  }
}

function isDocumentPreviewable(status: DocumentItem["status"] | undefined): boolean {
  return status === "parsed" || status === "committed" || status === "undone";
}

function ExtractedLinesTable({ lines }: { lines: PreviewLine[] }) {
  if (lines.length === 0) {
    return (
      <p className="text-xs text-muted-foreground">
        No transaction lines extracted in this section.
      </p>
    );
  }

  return (
    <div className="max-h-96 overflow-auto rounded-md border border-border">
      <table className="w-full border-collapse text-left text-xs">
        <thead className="sticky top-0 bg-muted">
          <tr className="h-table-row-dense border-b border-border text-muted-foreground">
            <th className="px-3 font-medium">Date</th>
            <th className="px-3 font-medium">Description</th>
            <th className="px-3 font-medium">Ref</th>
            <th className="px-3 text-right font-medium">Amount</th>
            <th className="px-3 text-right font-medium">Balance</th>
            <th className="px-3 text-right font-medium">Page / Row</th>
          </tr>
        </thead>
        <tbody className="divide-y divide-border bg-card">
          {lines.map((line, idx) => (
            <tr key={`${line.page}-${line.rowOnPage}-${idx}`} className="h-table-row-dense">
              <td className="whitespace-nowrap px-3 text-secondary-foreground tabular-nums">
                {formatDateOnly(line.postingDate)}
              </td>
              <td className="px-3 font-medium text-foreground">{line.description}</td>
              <td className="whitespace-nowrap px-3 text-muted-foreground tabular-nums">
                {line.reference ?? "—"}
              </td>
              <td
                className={cn(
                  "whitespace-nowrap px-3 text-right font-medium tabular-nums",
                  line.direction === "C" ? "text-positive" : "text-foreground",
                )}
              >
                {line.direction === "D" ? "-" : "+"}
                {formatMoney(line.amount)}
              </td>
              <td className="whitespace-nowrap px-3 text-right text-secondary-foreground tabular-nums">
                {line.runningBalance ? formatMoney(line.runningBalance) : "—"}
              </td>
              <td className="whitespace-nowrap px-3 text-right text-muted-foreground tabular-nums">
                p{line.page} r{line.rowOnPage}
              </td>
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  );
}

function RecentUploadItemCard({
  item,
  linkedDoc,
  isSelected,
  isRetrying,
  onSelectForCommit,
  onRetry,
}: {
  item: UploadResult;
  linkedDoc: DocumentItem | null;
  isSelected: boolean;
  isRetrying: boolean;
  onSelectForCommit: (documentId: number) => void;
  onRetry: (jobId: number) => void;
}) {
  const [expanded, setExpanded] = useState(true);
  const [sectionIndex, setSectionIndex] = useState<number | undefined>(undefined);
  const previewable = item.documentId !== null && isDocumentPreviewable(linkedDoc?.status);

  const previewQuery = useQuery({
    queryKey: ["import-preview", item.documentId, sectionIndex ?? "default"],
    queryFn: () => fetchImportPreview(item.documentId!, sectionIndex),
    enabled: previewable && expanded,
    retry: false,
  });

  const preview = previewQuery.data;
  const extractedLines = preview?.lines ?? [];

  return (
    <li className="rounded-md border border-border px-3 py-2.5">
      <div className="flex flex-wrap items-center justify-between gap-2">
        <div className="flex flex-wrap items-center gap-2">
          <span className="font-medium text-foreground">{item.fileName}</span>
          <StatusBadge
            tone={
              item.outcome === "unsupported" || item.outcome === "password_protected"
                ? "down"
                : item.outcome === "queued"
                  ? "ok"
                  : "warn"
            }
            label={item.outcome}
          />
          {linkedDoc ? (
            <StatusBadge tone={docStatusTone(linkedDoc.status)} label={linkedDoc.status} />
          ) : null}
          {item.jobId ? (
            <span className="text-xs text-muted-foreground tabular-nums">Job #{item.jobId}</span>
          ) : null}
        </div>
        <div className="flex flex-wrap items-center gap-2">
          {item.jobId && linkedDoc?.status === "rejected" ? (
            <Button
              type="button"
              variant="outline"
              size="xs"
              disabled={isRetrying}
              onClick={() => onRetry(item.jobId!)}
            >
              <RotateCcw className="h-icon-sm w-icon-sm" aria-hidden="true" />
              Retry
            </Button>
          ) : null}
          {previewable && item.documentId !== null ? (
            <>
              <Button
                type="button"
                variant="ghost"
                size="xs"
                onClick={() => setExpanded((prev) => !prev)}
              >
                {expanded ? (
                  <ChevronDown className="h-icon-sm w-icon-sm" aria-hidden="true" />
                ) : (
                  <ChevronRight className="h-icon-sm w-icon-sm" aria-hidden="true" />
                )}
                {expanded ? "Hide lines" : "Show lines"}
              </Button>
              {!isSelected ? (
                <Button
                  type="button"
                  variant="outline"
                  size="xs"
                  onClick={() => onSelectForCommit(item.documentId!)}
                >
                  Open in commit panel
                </Button>
              ) : null}
            </>
          ) : null}
        </div>
      </div>

      {linkedDoc?.status === "rejected" && linkedDoc.rejectDetail ? (
        <p className="mt-2 text-xs text-destructive">{linkedDoc.rejectDetail}</p>
      ) : null}

      {previewable && expanded ? (
        <div className="mt-3 flex flex-col gap-3 border-t border-border pt-3">
          {previewQuery.isLoading ? (
            <p className="text-xs text-muted-foreground">Loading extracted lines...</p>
          ) : previewQuery.isError ? (
            <p className="text-xs text-destructive" role="alert">
              {previewQuery.error instanceof ApiError
                ? previewQuery.error.message
                : "Could not load extracted lines."}
            </p>
          ) : preview ? (
            <>
              <div className="flex flex-wrap items-center justify-between gap-2 text-xs text-secondary-foreground">
                <div className="flex flex-wrap items-center gap-3 tabular-nums">
                  <span>
                    {formatDateOnly(preview.periodStart)} – {formatDateOnly(preview.periodEnd)}
                  </span>
                  <span>Opening: {formatMoney(preview.openingBalance)}</span>
                  <span>Closing: {formatMoney(preview.closingBalance)}</span>
                  <span>
                    {preview.newLines} new · {preview.existingLines} existing ({preview.totalLines} total)
                  </span>
                </div>
                {(preview.sections?.length ?? 0) > 1 ? (
                  <select
                    aria-label={`Section for ${item.fileName}`}
                    value={sectionIndex ?? preview.sections?.[0]?.sectionIndex ?? 0}
                    onChange={(event) => setSectionIndex(Number(event.target.value))}
                    className="h-7 rounded-md border border-input bg-card px-2 text-xs text-foreground"
                  >
                    {(preview.sections ?? []).map((section) => (
                      <option key={section.sectionIndex} value={section.sectionIndex}>
                        Section {section.sectionIndex + 1}: {section.accountType}
                        {section.maskedAccountNumber ? ` (${section.maskedAccountNumber})` : ""} ·{" "}
                        {section.totalLines} line(s)
                      </option>
                    ))}
                  </select>
                ) : null}
              </div>
              <ExtractedLinesTable lines={extractedLines} />
            </>
          ) : null}
        </div>
      ) : null}
    </li>
  );
}

export function ImportPage() {
  const queryClient = useQueryClient();
  const fileInputId = useId();
  const fileInputRef = useRef<HTMLInputElement | null>(null);

  const [isDragging, setIsDragging] = useState(false);
  const [recentUploads, setRecentUploads] = useState<UploadResult[]>([]);
  const [activeJobId, setActiveJobId] = useState<number | null>(null);
  const [selectedDocId, setSelectedDocId] = useState<number | null>(null);
  const [selectedSectionIndex, setSelectedSectionIndex] = useState<number | undefined>(undefined);
  const [selectedAccountId, setSelectedAccountId] = useState<number | "">("");
  const [duplicateDecisions, setDuplicateDecisions] = useState<Record<number, "keep" | "skip">>({});
  const [lastResult, setLastResult] = useState<ImportResult | null>(null);
  const [actionError, setActionError] = useState<string | null>(null);

  const documentsQuery = useQuery({
    queryKey: ["documents"],
    queryFn: () => fetchDocuments(),
    refetchInterval: (query) => {
      const list = query.state.data ?? [];
      return list.some((doc) => doc.status === "received" || doc.status === "parsing")
        ? 1500
        : false;
    },
    retry: false,
  });

  const accountsQuery = useQuery({
    queryKey: ["accounts"],
    queryFn: () => fetchAccounts(false),
    retry: false,
  });

  const activeJobQuery = useQuery({
    queryKey: ["job", activeJobId],
    queryFn: () => fetchJob(activeJobId!),
    enabled: activeJobId !== null,
    refetchInterval: (query) => {
      const status = query.state.data?.status;
      return status === "pending" || status === "running" || status === undefined ? 1000 : false;
    },
    retry: false,
  });

  const documents = documentsQuery.data ?? [];
  const selectedDoc = useMemo(
    () => documents.find((d) => d.id === selectedDocId) ?? null,
    [documents, selectedDocId],
  );

  useEffect(() => {
    const status = activeJobQuery.data?.status;
    if (status === "done" || status === "failed") {
      void queryClient.invalidateQueries({ queryKey: ["documents"] });
      if (selectedDocId !== null) {
        void queryClient.invalidateQueries({ queryKey: ["import-preview", selectedDocId] });
      }
      if (status === "done") {
        setActiveJobId(null);
      }
    }
  }, [activeJobQuery.data?.status, queryClient, selectedDocId]);

  const canPreviewSelected =
    selectedDoc !== null &&
    (selectedDoc.status === "parsed" ||
      selectedDoc.status === "committed" ||
      selectedDoc.status === "undone");

  const previewQuery = useQuery({
    queryKey: ["import-preview", selectedDocId, selectedSectionIndex ?? "default"],
    queryFn: () => fetchImportPreview(selectedDocId!, selectedSectionIndex),
    enabled: canPreviewSelected,
    retry: false,
  });

  const preview = previewQuery.data;

  useEffect(() => {
    if (!preview) {
      return;
    }

    const suggested = preview.accountId ?? preview.candidateAccountIds[0];
    setSelectedAccountId(suggested ?? "");

    const initialDecisions: Record<number, "keep" | "skip"> = {};
    for (const dup of preview.possibleDuplicates) {
      initialDecisions[dup.lineIndex] = "skip";
    }
    setDuplicateDecisions(initialDecisions);
  }, [preview]);

  const uploadMutation = useMutation({
    mutationFn: uploadDocuments,
    onMutate: () => {
      setActionError(null);
      setLastResult(null);
    },
    onSuccess: (results) => {
      setRecentUploads(results);
      const firstWithDoc = results.find((r) => r.documentId !== null);
      if (firstWithDoc?.documentId) {
        setSelectedDocId(firstWithDoc.documentId);
        setSelectedSectionIndex(undefined);
      }
      const firstQueued = results.find((r) => r.jobId !== null);
      if (firstQueued?.jobId) {
        setActiveJobId(firstQueued.jobId);
      }
      void queryClient.invalidateQueries({ queryKey: ["documents"] });
    },
    onError: (err) => {
      setActionError(err instanceof ApiError ? err.message : "Upload failed.");
    },
  });

  const commitMutation = useMutation({
    mutationFn: ({ documentId, accountId, sectionIndex, decisions }: {
      documentId: number;
      accountId?: number;
      sectionIndex?: number;
      decisions: Array<{ lineIndex: number; decision: "keep" | "skip" }>;
    }) =>
      commitImport(documentId, {
        accountId,
        sectionIndex,
        duplicateDecisions: decisions.length > 0 ? decisions : undefined,
      }),
    onMutate: () => {
      setActionError(null);
    },
    onSuccess: (result) => {
      setLastResult(result);
      void queryClient.invalidateQueries({ queryKey: ["documents"] });
      void queryClient.invalidateQueries({ queryKey: ["accounts"] });
      void queryClient.invalidateQueries({ queryKey: ["lines"] });
      void queryClient.invalidateQueries({ queryKey: ["spending"] });
      void queryClient.invalidateQueries({ queryKey: ["import-preview"] });
    },
    onError: (err) => {
      setActionError(err instanceof ApiError ? err.message : "Could not commit import.");
    },
  });

  const undoMutation = useMutation({
    mutationFn: undoImport,
    onMutate: () => {
      setActionError(null);
    },
    onSuccess: (result) => {
      setLastResult(result);
      void queryClient.invalidateQueries({ queryKey: ["documents"] });
      void queryClient.invalidateQueries({ queryKey: ["accounts"] });
      void queryClient.invalidateQueries({ queryKey: ["lines"] });
      void queryClient.invalidateQueries({ queryKey: ["spending"] });
      void queryClient.invalidateQueries({ queryKey: ["import-preview"] });
    },
    onError: (err) => {
      setActionError(err instanceof ApiError ? err.message : "Could not undo import.");
    },
  });

  const retryMutation = useMutation({
    mutationFn: retryJob,
    onSuccess: (ref) => {
      setActionError(null);
      setActiveJobId(ref.jobId);
      void queryClient.invalidateQueries({ queryKey: ["documents"] });
      void queryClient.invalidateQueries({ queryKey: ["jobs"] });
    },
    onError: (err) => {
      setActionError(err instanceof ApiError ? err.message : "Could not retry job.");
    },
  });

  const importableAccounts = useMemo(
    () => (accountsQuery.data ?? []).filter((a) => a.kind !== "clearing" && !a.archived),
    [accountsQuery.data],
  );

  function handleFiles(filesList: FileList | null) {
    if (!filesList || filesList.length === 0) {
      return;
    }
    uploadMutation.mutate(Array.from(filesList));
  }

  const parsedRejection =
    selectedDoc?.status === "rejected"
      ? parseRejectDetail(selectedDoc.rejectDetail, selectedDoc.rejectCode)
      : null;

  const lastImportedDoc = documents.find((d) => d.status === "committed") ?? documents[0];

  return (
    <div className="tt-reveal flex flex-col gap-6">
      <header className="flex flex-wrap items-start justify-between gap-4">
        <div>
          <h1 className="text-title font-medium text-foreground">Import statements</h1>
          <p className="mt-1 text-sm text-secondary-foreground">
            Upload unlocked bank PDFs or exports, review extracted sections and duplicate matches, then commit or undo.
          </p>
        </div>
        <div className="rounded-lg border border-border bg-card px-3 py-2 text-xs text-secondary-foreground">
          <span className="text-muted-foreground">Last import: </span>
          <span className="font-medium text-foreground tabular-nums">
            {documentsQuery.isLoading
              ? "Checking..."
              : lastImportedDoc
                ? formatTimestamp(lastImportedDoc.receivedAt)
                : "None yet"}
          </span>
        </div>
      </header>

      <section
        aria-label="Statement drop zone"
        onDragOver={(event) => {
          event.preventDefault();
          setIsDragging(true);
        }}
        onDragLeave={() => setIsDragging(false)}
        onDrop={(event) => {
          event.preventDefault();
          setIsDragging(false);
          handleFiles(event.dataTransfer.files);
        }}
        className={cn(
          "tt-transition-action flex flex-col items-center justify-center gap-3 rounded-lg border border-dashed p-8 text-center",
          isDragging ? "border-primary bg-primary-soft" : "border-border bg-card",
        )}
      >
        <Upload className="h-icon-box w-icon-box text-primary" aria-hidden="true" />
        <div>
          <p className="text-sm font-medium text-foreground">
            Drop unlocked statement PDFs here
          </p>
          <p className="mt-1 text-xs text-muted-foreground">
            SBI statements parsed in code. Duplicate files are detected by SHA-256 before parsing.
          </p>
        </div>
        <input
          ref={fileInputRef}
          id={fileInputId}
          type="file"
          multiple
          accept=".pdf,.xlsx"
          className="sr-only"
          onChange={(event) => {
            handleFiles(event.target.files);
            event.target.value = "";
          }}
        />
        <div className="flex flex-wrap items-center gap-3">
          <Button
            type="button"
            disabled={uploadMutation.isPending}
            onClick={() => fileInputRef.current?.click()}
          >
            <FileUp className="h-icon-sm w-icon-sm" aria-hidden="true" />
            {uploadMutation.isPending ? "Uploading..." : "Choose files"}
          </Button>
        </div>
      </section>

      {actionError ? (
        <div
          role="alert"
          className="flex items-start gap-2 rounded-lg border border-destructive bg-destructive-soft p-4 text-sm text-destructive"
        >
          <AlertCircle className="mt-0.5 h-icon-sm w-icon-sm shrink-0" aria-hidden="true" />
          <p>{actionError}</p>
        </div>
      ) : null}

      {lastResult ? (
        <div
          role="status"
          className="flex items-center gap-2 rounded-lg border border-positive bg-positive-soft p-4 text-sm text-positive"
        >
          <CheckCircle2 className="h-icon-sm w-icon-sm shrink-0" aria-hidden="true" />
          <p>
            Document #{lastResult.documentId} is now <strong>{lastResult.status}</strong>:{" "}
            {lastResult.linesAdded} added, {lastResult.linesAlreadyPresent} already present,{" "}
            {lastResult.linesRemoved} removed.
          </p>
        </div>
      ) : null}

      {recentUploads.length > 0 ? (
        <section className="rounded-lg border border-border bg-card p-5">
          <h2 className="text-base font-medium text-foreground">Recent upload results</h2>
          <ul className="mt-3 flex flex-col gap-3 text-sm">
            {recentUploads.map((item, idx) => {
              const linkedDoc =
                item.documentId !== null
                  ? documents.find((d) => d.id === item.documentId) ?? null
                  : null;
              return (
                <RecentUploadItemCard
                  key={`${item.fileName}-${item.documentId ?? idx}`}
                  item={item}
                  linkedDoc={linkedDoc}
                  isSelected={item.documentId !== null && selectedDocId === item.documentId}
                  isRetrying={retryMutation.isPending}
                  onSelectForCommit={(docId) => {
                    setSelectedDocId(docId);
                    setSelectedSectionIndex(undefined);
                  }}
                  onRetry={(jobId) => retryMutation.mutate(jobId)}
                />
              );
            })}
          </ul>
        </section>
      ) : null}

      {activeJobQuery.data ? (
        <section className="rounded-lg border border-border bg-card p-4" aria-live="polite">
          <div className="flex flex-wrap items-center justify-between gap-3">
            <div className="flex items-center gap-3 text-sm">
              <span className="font-medium text-foreground">
                Parse job #{activeJobQuery.data.id}
              </span>
              <StatusBadge
                tone={
                  activeJobQuery.data.status === "done"
                    ? "ok"
                    : activeJobQuery.data.status === "failed"
                      ? "down"
                      : activeJobQuery.data.status === "running"
                        ? "info"
                        : "warn"
                }
                label={activeJobQuery.data.status}
              />
              {activeJobQuery.data.attempts > 0 ? (
                <span className="text-xs text-muted-foreground tabular-nums">
                  {activeJobQuery.data.status === "pending"
                    ? `Retrying (prior attempts: ${activeJobQuery.data.attempts})`
                    : `Attempt ${activeJobQuery.data.attempts}`}
                </span>
              ) : null}
              {activeJobQuery.data.status === "pending" ? (
                <span className="text-xs text-secondary-foreground">
                  Waiting for background worker (checks every 2s)...
                </span>
              ) : activeJobQuery.data.status === "running" ? (
                <span className="text-xs text-secondary-foreground">
                  Parsing statement...
                </span>
              ) : null}
              {activeJobQuery.data.errorCode ? (
                <span className="text-xs text-destructive">
                  {activeJobQuery.data.errorCode}: {activeJobQuery.data.errorDetail}
                </span>
              ) : null}
              {(activeJobQuery.data.finishedAt ?? activeJobQuery.data.updatedAt ?? activeJobQuery.data.startedAt) ? (
                <span className="text-xs text-muted-foreground tabular-nums">
                  Updated{" "}
                  {formatTimestamp(
                    (activeJobQuery.data.finishedAt ??
                      activeJobQuery.data.updatedAt ??
                      activeJobQuery.data.startedAt)!,
                  )}
                </span>
              ) : null}
            </div>
            {activeJobQuery.data.status === "failed" ? (
              <Button
                type="button"
                variant="outline"
                size="sm"
                disabled={retryMutation.isPending}
                onClick={() => retryMutation.mutate(activeJobQuery.data!.id)}
              >
                <RotateCcw className="h-icon-sm w-icon-sm" aria-hidden="true" />
                Retry job
              </Button>
            ) : null}
          </div>
        </section>
      ) : null}

      {selectedDoc?.status === "rejected" && parsedRejection ? (
        <section
          role="alert"
          className="rounded-lg border border-destructive bg-destructive-soft p-5 text-sm text-destructive"
        >
          <div className="flex flex-wrap items-center justify-between gap-3">
            <h2 className="text-base font-medium">
              Document #{selectedDoc.id} ({selectedDoc.originalFilename}) rejected ({selectedDoc.rejectCode ?? "rejected"})
            </h2>
            {selectedDoc.jobId ? (
              <Button
                type="button"
                variant="outline"
                size="sm"
                disabled={retryMutation.isPending}
                onClick={() => retryMutation.mutate(selectedDoc.jobId!)}
              >
                <RotateCcw className="h-icon-sm w-icon-sm" aria-hidden="true" />
                Retry parse
              </Button>
            ) : null}
          </div>
          <dl className="mt-3 grid grid-cols-1 gap-2 sm:grid-cols-2">
            <div>
              <dt className="text-xs font-medium uppercase">Check</dt>
              <dd className="mt-0.5 font-medium">{parsedRejection.check}</dd>
            </div>
            {parsedRejection.location ? (
              <div>
                <dt className="text-xs font-medium uppercase">Location</dt>
                <dd className="mt-0.5 font-medium tabular-nums">{parsedRejection.location}</dd>
              </div>
            ) : null}
            {parsedRejection.expected ? (
              <div>
                <dt className="text-xs font-medium uppercase">Expected</dt>
                <dd className="mt-0.5 font-medium tabular-nums">{parsedRejection.expected}</dd>
              </div>
            ) : null}
            {parsedRejection.found ? (
              <div>
                <dt className="text-xs font-medium uppercase">Found</dt>
                <dd className="mt-0.5 font-medium tabular-nums">{parsedRejection.found}</dd>
              </div>
            ) : null}
          </dl>
          {selectedDoc.rejectDetail ? (
            <p className="mt-3 text-xs">{selectedDoc.rejectDetail}</p>
          ) : null}
        </section>
      ) : null}

      {canPreviewSelected ? (
        <section className="rounded-lg border border-border bg-card p-5">
          <div className="flex flex-wrap items-center justify-between gap-3">
            <div>
              <h2 className="text-base font-medium text-foreground">
                Preview: {selectedDoc.originalFilename}
              </h2>
              <p className="mt-0.5 text-xs text-muted-foreground">
                {selectedDoc.docType} · Status: {selectedDoc.status}
              </p>
            </div>

            {selectedDoc.status === "committed" ? (
              <Button
                type="button"
                variant="outline"
                disabled={undoMutation.isPending}
                onClick={() => undoMutation.mutate(selectedDoc.id)}
              >
                <RotateCcw className="h-icon-sm w-icon-sm" aria-hidden="true" />
                {undoMutation.isPending ? "Undoing..." : "Undo import"}
              </Button>
            ) : null}
          </div>

          {previewQuery.isLoading ? (
            <p className="mt-4 text-sm text-muted-foreground">Loading preview...</p>
          ) : previewQuery.isError ? (
            <p className="mt-4 text-sm text-destructive" role="alert">
              {previewQuery.error instanceof ApiError
                ? previewQuery.error.message
                : "Could not load preview."}
            </p>
          ) : preview ? (
            <div className="mt-4 flex flex-col gap-5">
              {(preview.sections?.length ?? 0) > 1 ? (
                <div className="flex flex-col gap-2">
                  <label className="text-xs font-medium text-secondary-foreground" htmlFor="section-select">
                    Statement section ({preview.sections?.length ?? 0} detected)
                  </label>
                  <select
                    id="section-select"
                    value={selectedSectionIndex ?? preview.sections?.[0]?.sectionIndex ?? 0}
                    onChange={(event) => {
                      setSelectedSectionIndex(Number(event.target.value));
                    }}
                    className="h-nav-row w-full max-w-unlock rounded-md border border-input bg-card px-3 text-sm text-foreground"
                  >
                    {(preview.sections ?? []).map((section) => (
                      <option key={section.sectionIndex} value={section.sectionIndex}>
                        Section {section.sectionIndex + 1}: {section.accountType}
                        {section.maskedAccountNumber ? ` (${section.maskedAccountNumber})` : ""} ·{" "}
                        {section.totalLines} line(s)
                      </option>
                    ))}
                  </select>
                </div>
              ) : null}

              <div className="grid grid-cols-2 gap-4 sm:grid-cols-5">
                <div>
                  <p className="text-xs text-muted-foreground">Period</p>
                  <p className="mt-1 text-sm font-medium text-foreground tabular-nums">
                    {formatDateOnly(preview.periodStart)} – {formatDateOnly(preview.periodEnd)}
                  </p>
                </div>
                <div>
                  <p className="text-xs text-muted-foreground">Opening balance</p>
                  <p className="mt-1 text-sm font-medium text-foreground tabular-nums">
                    {formatMoney(preview.openingBalance)}
                  </p>
                </div>
                <div>
                  <p className="text-xs text-muted-foreground">Closing balance</p>
                  <p className="mt-1 text-sm font-medium text-foreground tabular-nums">
                    {formatMoney(preview.closingBalance)}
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
                      <StatusBadge key={chk.name} tone={chk.passed ? "ok" : "down"} label={chk.name} />
                    ))}
                  </div>
                </div>
              </div>

              {preview.overlapsClosedMonth ? (
                <p className="rounded-md border border-warning bg-warning-soft px-3 py-2 text-xs text-warning">
                  Overlaps closed month {preview.overlapsClosedMonth}. Committing will reopen that month.
                </p>
              ) : null}

              {preview.possibleDuplicates.length > 0 ? (
                <div className="flex flex-col gap-2">
                  <h3 className="text-sm font-medium text-foreground">
                    Possible duplicate rows ({preview.possibleDuplicates.length})
                  </h3>
                  <div className="overflow-x-auto">
                    <table className="w-full border-collapse text-left text-sm">
                      <thead>
                        <tr className="h-table-row-dense border-b border-border text-xs text-muted-foreground">
                          <th className="pr-4 font-medium">Statement row</th>
                          <th className="pr-4 text-right font-medium">Amount</th>
                          <th className="pr-4 font-medium">Existing match</th>
                          <th className="font-medium">Decision</th>
                        </tr>
                      </thead>
                      <tbody className="divide-y divide-border">
                        {preview.possibleDuplicates.map((dup) => (
                          <tr key={dup.lineIndex} className="h-table-row">
                            <td className="pr-4">
                              <div className="font-medium text-foreground">{dup.line.description}</div>
                              <div className="text-xs text-muted-foreground tabular-nums">
                                {formatDateOnly(dup.line.postingDate)} · Page {dup.line.page}, row {dup.line.rowOnPage}
                              </div>
                            </td>
                            <td className="pr-4 text-right font-medium text-foreground tabular-nums">
                              {dup.line.direction === "D" ? "-" : "+"}
                              {formatMoney(dup.line.amount)}
                            </td>
                            <td className="pr-4 text-xs text-secondary-foreground">
                              {dup.matches[0]?.description ?? "Existing row"}{" "}
                              ({formatDateOnly(dup.matches[0]?.postingDate)})
                            </td>
                            <td>
                              <select
                                aria-label={`Decision for row ${dup.lineIndex}`}
                                value={duplicateDecisions[dup.lineIndex] ?? "skip"}
                                onChange={(event) => {
                                  const next = event.target.value as "keep" | "skip";
                                  setDuplicateDecisions((prev) => ({
                                    ...prev,
                                    [dup.lineIndex]: next,
                                  }));
                                }}
                                className="h-8 rounded-md border border-input bg-card px-2 text-xs text-foreground"
                              >
                                <option value="skip">Skip</option>
                                <option value="keep">Keep</option>
                              </select>
                            </td>
                          </tr>
                        ))}
                      </tbody>
                    </table>
                  </div>
                </div>
              ) : null}

              <div className="flex flex-col gap-2">
                <h3 className="text-sm font-medium text-foreground">
                  Extracted lines ({(preview.lines ?? []).length > 0 ? (preview.lines ?? []).length : preview.totalLines})
                </h3>
                <ExtractedLinesTable lines={preview.lines ?? []} />
              </div>

              <div className="flex flex-wrap items-end justify-between gap-4 border-t border-border pt-4">
                {selectedDoc.status === "committed" && (preview.sections?.length ?? 0) <= 1 ? (
                  <p className="text-xs text-secondary-foreground">
                    This statement has already been committed to the ledger.
                  </p>
                ) : (
                  <>
                    <div className="flex flex-col gap-1">
                      <label htmlFor="commit-account-select" className="text-xs font-medium text-secondary-foreground">
                        Target account
                      </label>
                      <select
                        id="commit-account-select"
                        value={selectedAccountId}
                        onChange={(event) =>
                          setSelectedAccountId(event.target.value ? Number(event.target.value) : "")
                        }
                        className="h-nav-row min-w-sidebar rounded-md border border-input bg-card px-3 text-sm text-foreground"
                      >
                        <option value="">Select account...</option>
                        {importableAccounts.map((account) => (
                          <option key={account.id} value={account.id}>
                            {account.name}
                            {account.maskedIdentifier ? ` (••${account.maskedIdentifier})` : ""}
                          </option>
                        ))}
                      </select>
                      {importableAccounts.length === 0 ? (
                        <p className="text-xs text-warning">
                          No personal accounts found yet.{" "}
                          <Link to="/accounts" className="text-primary underline">
                            Add an account on Accounts
                          </Link>{" "}
                          first.
                        </p>
                      ) : null}
                    </div>

                    <Button
                      type="button"
                      disabled={
                        commitMutation.isPending ||
                        selectedAccountId === "" ||
                        preview.totalLines === 0
                      }
                      onClick={() => {
                        const decisions = preview.possibleDuplicates.map((dup) => ({
                          lineIndex: dup.lineIndex,
                          decision: duplicateDecisions[dup.lineIndex] ?? ("skip" as const),
                        }));
                        commitMutation.mutate({
                          documentId: preview.documentId,
                          accountId: typeof selectedAccountId === "number" ? selectedAccountId : undefined,
                          sectionIndex: selectedSectionIndex,
                          decisions,
                        });
                      }}
                    >
                      {commitMutation.isPending ? "Committing..." : "Commit import"}
                    </Button>
                  </>
                )}
              </div>
            </div>
          ) : null}
        </section>
      ) : null}

      <section className="rounded-lg border border-border bg-card p-5">
        <h2 className="text-base font-medium text-foreground">Uploaded documents</h2>
        {documentsQuery.isLoading ? (
          <p className="mt-3 text-sm text-muted-foreground">Loading documents...</p>
        ) : documents.length === 0 ? (
          <p className="mt-3 text-sm text-muted-foreground">
            No documents uploaded yet. Drop a statement above to begin.
          </p>
        ) : (
          <div className="mt-3 overflow-x-auto">
            <table className="w-full border-collapse text-left text-sm">
              <thead>
                <tr className="h-table-row-dense border-b border-border text-xs text-muted-foreground">
                  <th className="pr-4 font-medium">File</th>
                  <th className="pr-4 font-medium">Type</th>
                  <th className="pr-4 font-medium">Status</th>
                  <th className="pr-4 font-medium">Received</th>
                  <th className="text-right font-medium">Actions</th>
                </tr>
              </thead>
              <tbody className="divide-y divide-border">
                {documents.map((doc) => (
                  <tr key={doc.id} className="h-table-row">
                    <td className="pr-4 font-medium text-foreground">
                      {doc.originalFilename}
                      {doc.rejectCode ? (
                        <span className="ml-2 text-xs font-normal text-destructive">
                          ({doc.rejectCode})
                        </span>
                      ) : null}
                    </td>
                    <td className="pr-4 text-secondary-foreground">{doc.docType}</td>
                    <td className="pr-4">
                      <StatusBadge tone={docStatusTone(doc.status)} label={doc.status} />
                    </td>
                    <td className="pr-4 text-secondary-foreground tabular-nums">
                      {formatTimestamp(doc.receivedAt)}
                    </td>
                    <td className="text-right">
                      <div className="flex justify-end gap-2">
                        {doc.status === "parsed" ||
                        doc.status === "committed" ||
                        doc.status === "undone" ||
                        doc.status === "rejected" ? (
                          <Button
                            type="button"
                            variant="outline"
                            size="sm"
                            onClick={() => {
                              setSelectedDocId(doc.id);
                              setSelectedSectionIndex(undefined);
                            }}
                          >
                            {doc.status === "rejected" ? "Details" : "Preview"}
                          </Button>
                        ) : null}
                        {doc.status === "committed" ? (
                          <Button
                            type="button"
                            variant="ghost"
                            size="sm"
                            disabled={undoMutation.isPending}
                            onClick={() => undoMutation.mutate(doc.id)}
                          >
                            Undo
                          </Button>
                        ) : null}
                        {doc.status === "rejected" && doc.jobId ? (
                          <Button
                            type="button"
                            variant="outline"
                            size="sm"
                            disabled={retryMutation.isPending}
                            onClick={() => retryMutation.mutate(doc.jobId!)}
                          >
                            <RotateCcw className="h-icon-sm w-icon-sm" aria-hidden="true" />
                            Retry
                          </Button>
                        ) : null}
                        {(doc.status === "received" || doc.status === "parsing") && doc.jobId ? (
                          <Button
                            type="button"
                            variant="ghost"
                            size="sm"
                            onClick={() => setActiveJobId(doc.jobId)}
                          >
                            Watch job
                          </Button>
                        ) : null}
                      </div>
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
      </section>
    </div>
  );
}
