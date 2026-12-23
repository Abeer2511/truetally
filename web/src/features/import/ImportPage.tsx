import { useEffect, useId, useMemo, useRef, useState } from "react";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { AlertCircle, AlertTriangle, CheckCircle2, FileUp, RotateCcw, Upload, X } from "lucide-react";
import { Link } from "react-router";
import {
  commitImport,
  fetchAccounts,
  fetchDocumentParseDiagnostics,
  fetchDocuments,
  fetchImportPreview,
  fetchJob,
  fetchLlmUsage,
  retryDocument,
  retryJob,
  undoImport,
  uploadDocuments,
  type Account,
  type DocType,
  type DocumentItem,
  type ImportResult,
  type UploadResult,
} from "@/api/client";
import { filterAccountOptions } from "@/lib/accountPickers";
import { formatDateOnly, formatTimestamp } from "@/lib/dates";
import { describeDocumentError, toDisplayErrorMessage } from "@/lib/errors";
import { describeOpenAiKeyStatus } from "@/lib/llmUsage";
import { formatMoney, isNegativeMoney, sumMoneyStrings } from "@/lib/money";
import { cn } from "@/lib/utils";
import { Button } from "@/ui/button";
import { CopyButton } from "@/ui/copy-button";
import { JsonTreeViewer } from "@/ui/json-tree-viewer";
import { SourcePagesViewer } from "@/ui/source-pages-viewer";
import { StatusBadge } from "@/ui/status-badge";
import { ExtractionReviewPanel } from "./ExtractionReviewPanel";
import { ExtractedLinesTable } from "./ExtractedLinesTable";

interface ParsedRejectDetail {
  check: string;
  location: string | null;
  expected: string | null;
  found: string | null;
}

interface ImportTab {
  key: string;
  fileName: string;
  outcome: UploadResult["outcome"] | null;
  documentId: number | null;
  jobId: number | null;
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

const UPLOAD_DOC_TYPE_OPTIONS: ReadonlyArray<{ value: DocType; label: string }> = [
  { value: "sbi_statement", label: "SBI bank statement PDF" },
  { value: "axis_statement", label: "Axis bank statement PDF" },
  { value: "sbi_card", label: "SBI credit card statement PDF" },
  { value: "axis_card", label: "Axis credit card statement PDF" },
  { value: "icici_card", label: "ICICI credit card statement PDF" },
  { value: "cdsl_cas", label: "CDSL CAS PDF" },
  { value: "indmoney_lrs", label: "INDmoney LRS export" },
  { value: "indmoney_wallet", label: "INDmoney wallet export" },
  { value: "indmoney_holdings", label: "INDmoney holdings export" },
  { value: "payslip", label: "Payslip PDF" },
  { value: "form16", label: "Form 16 PDF" },
  { value: "epf_passbook", label: "EPF passbook" },
  { value: "ppf_statement", label: "PPF statement" },
];

const CARD_DOC_TYPES = new Set<DocType>(["sbi_card", "axis_card", "icici_card"]);
const BANK_DOC_TYPES = new Set<DocType>(["sbi_statement", "axis_statement"]);
const SINGLE_ACCOUNT_ONLY_DOC_TYPES = new Set<DocType>([
  "sbi_card",
  "axis_card",
  "icici_card",
  "axis_statement",
]);
const NON_ACCOUNT_DOC_TYPES = new Set<DocType>([
  "cdsl_cas",
  "indmoney_holdings",
  "payslip",
  "form16",
]);
const INDMONEY_DOC_TYPES = new Set<DocType>([
  "indmoney_lrs",
  "indmoney_wallet",
  "indmoney_holdings",
]);
const USD_INR_RATE_PATTERN = /^\d{1,12}(?:\.\d{1,6})?$/;

function isValidUsdInrRate(raw: string): boolean {
  const trimmed = raw.trim();
  return USD_INR_RATE_PATTERN.test(trimmed) && /[1-9]/.test(trimmed);
}

const DOC_TYPE_LABELS: Record<string, string> = {
  sbi_statement: "SBI savings",
  axis_statement: "Axis savings",
  axis_card: "Axis credit card",
  sbi_card: "SBI credit card",
  icici_card: "ICICI credit card",
  payslip: "Payslip",
  form_16: "Form 16",
  epf_passbook: "EPF passbook",
  ppf_statement: "PPF statement",
  cdsl_cas: "CDSL CAS",
  indmoney_lrs: "INDmoney LRS",
  indmoney_wallet: "INDmoney wallet",
  indmoney_holdings: "INDmoney holdings",
};

const DOC_STATUS_LABELS: Record<string, string> = {
  received: "Queued",
  parsed: "Ready to commit",
  committed: "Committed",
  undone: "Undone",
  rejected: "Needs review",
};

function getLiveAccountMismatchWarning(
  docType: DocType,
  selectedAccount: Account | undefined,
): string | null {
  if (!selectedAccount) {
    return null;
  }

  if (CARD_DOC_TYPES.has(docType) && selectedAccount.kind !== "credit_card") {
    return `Selected account "${selectedAccount.name}" (${selectedAccount.kind}) is not a credit card, while this file is ${docType}.`;
  }

  if (BANK_DOC_TYPES.has(docType) && selectedAccount.kind === "credit_card") {
    return `Selected account "${selectedAccount.name}" is a credit card, while this file is a bank statement (${docType}).`;
  }

  if (
    INDMONEY_DOC_TYPES.has(docType) &&
    selectedAccount.kind !== "us_broker" &&
    selectedAccount.kind !== "investment"
  ) {
    return `Selected account "${selectedAccount.name}" (${selectedAccount.kind}) is not a US broker account, while this file is ${docType}.`;
  }

  return null;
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

export function ImportPage() {
  const queryClient = useQueryClient();
  const fileInputId = useId();
  const fileInputRef = useRef<HTMLInputElement | null>(null);

  const [isDragging, setIsDragging] = useState(false);
  const [openTabs, setOpenTabs] = useState<ImportTab[]>([]);
  const [activeTabKey, setActiveTabKey] = useState<string | null>(null);
  const [sectionByTabKey, setSectionByTabKey] = useState<Record<string, number | undefined>>({});
  const [watchedJobId, setWatchedJobId] = useState<number | null>(null);
  const [uploadDocType, setUploadDocType] = useState<DocType | "">("");
  const [uploadAccountId, setUploadAccountId] = useState<number | "multi" | "">("");
  const [showAllAccounts, setShowAllAccounts] = useState(false);
  const [retryDocType, setRetryDocType] = useState<DocType | "">("");
  const [retryAccountId, setRetryAccountId] = useState<number | "">("");
  const [selectedAccountId, setSelectedAccountId] = useState<number | "">("");
  const [usdInrRate, setUsdInrRate] = useState<string>("");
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
    queryKey: ["accounts", { includeArchived: true }],
    queryFn: () => fetchAccounts(true),
    retry: false,
  });

  const llmUsageQuery = useQuery({
    queryKey: ["llm-usage"],
    queryFn: () => fetchLlmUsage(),
    retry: false,
  });

  const llmUsageSummary = llmUsageQuery.data
    ? describeOpenAiKeyStatus(llmUsageQuery.data)
    : null;

  const documents = documentsQuery.data ?? [];

  const activeTab = useMemo(
    () => openTabs.find((tab) => tab.key === activeTabKey) ?? openTabs[0] ?? null,
    [openTabs, activeTabKey],
  );

  const activeDoc = useMemo(() => {
    if (!activeTab || activeTab.documentId === null) {
      return null;
    }
    return documents.find((d) => d.id === activeTab.documentId) ?? null;
  }, [activeTab, documents]);

  const activeSectionSelection = activeTab ? sectionByTabKey[activeTab.key] : undefined;

  const jobIdToPoll = useMemo(() => {
    if (watchedJobId !== null) {
      return watchedJobId;
    }
    if (activeDoc && (activeDoc.status === "received" || activeDoc.status === "parsing")) {
      return activeDoc.jobId;
    }
    if (!activeDoc && activeTab?.jobId) {
      return activeTab.jobId;
    }
    return null;
  }, [watchedJobId, activeDoc, activeTab]);

  const activeJobQuery = useQuery({
    queryKey: ["job", jobIdToPoll],
    queryFn: () => fetchJob(jobIdToPoll!),
    enabled: jobIdToPoll !== null,
    refetchInterval: (query) => {
      const status = query.state.data?.status;
      return status === "pending" || status === "running" || status === undefined ? 1000 : false;
    },
    retry: false,
  });

  useEffect(() => {
    const status = activeJobQuery.data?.status;
    if (status === "done" || status === "failed") {
      void queryClient.invalidateQueries({ queryKey: ["documents"] });
      void queryClient.invalidateQueries({ queryKey: ["extraction-reviews"] });
      if (activeTab?.documentId !== null && activeTab?.documentId !== undefined) {
        void queryClient.invalidateQueries({ queryKey: ["import-preview", activeTab.documentId] });
      }
      if (status === "done") {
        setWatchedJobId(null);
      }
    }
  }, [activeJobQuery.data?.status, queryClient, activeTab?.documentId]);

  const canPreviewActive =
    activeDoc !== null && isDocumentPreviewable(activeDoc.status);

  const previewQuery = useQuery({
    queryKey: ["import-preview", activeDoc?.id ?? null, activeSectionSelection ?? "default"],
    queryFn: () => fetchImportPreview(activeDoc!.id, activeSectionSelection),
    enabled: canPreviewActive,
    retry: false,
  });

  const diagnosticsQuery = useQuery({
    queryKey: ["document-diagnostics", activeDoc?.id ?? null],
    queryFn: () => fetchDocumentParseDiagnostics(activeDoc!.id),
    enabled: activeDoc?.status === "rejected",
    retry: false,
  });

  const preview = previewQuery.data;
  const resolvedSectionIndex =
    activeSectionSelection ?? preview?.sectionIndex ?? preview?.sections?.[0]?.sectionIndex;

  useEffect(() => {
    if (!activeDoc) {
      setRetryDocType("");
      setRetryAccountId("");
      return;
    }

    setRetryDocType(activeDoc.selectedDocType ?? "");
    setRetryAccountId(activeDoc.selectedAccountId ?? "");
  }, [activeDoc?.id, activeDoc?.selectedDocType, activeDoc?.selectedAccountId]);

  useEffect(() => {
    if (!preview) {
      return;
    }

    const suggested =
      preview.accountId ?? preview.candidateAccountIds[0] ?? activeDoc?.selectedAccountId;
    setSelectedAccountId(suggested ?? "");
    setUsdInrRate("");

    const initialDecisions: Record<number, "keep" | "skip"> = {};
    for (const dup of preview.possibleDuplicates) {
      initialDecisions[dup.lineIndex] = "skip";
    }
    setDuplicateDecisions(initialDecisions);
  }, [preview, activeDoc?.selectedAccountId]);

  const uploadMutation = useMutation({
    mutationFn: ({
      files,
      docType,
      accountId,
    }: {
      files: File[];
      docType?: DocType;
      accountId?: number;
    }) => uploadDocuments(files, { docType, accountId }),
    onMutate: () => {
      setActionError(null);
      setLastResult(null);
    },
    onSuccess: (results) => {
      const nextTabs: ImportTab[] = results.map((item, idx) => ({
        key: item.documentId !== null ? `doc-${item.documentId}` : `upload-${idx}-${item.fileName}`,
        fileName: item.fileName,
        outcome: item.outcome,
        documentId: item.documentId,
        jobId: item.jobId,
      }));
      setOpenTabs(nextTabs);
      setActiveTabKey(nextTabs[0]?.key ?? null);
      setSectionByTabKey({});

      const firstQueued = results.find((r) => r.outcome === "queued" && r.jobId !== null);
      setWatchedJobId(firstQueued?.jobId ?? null);

      void queryClient.invalidateQueries({ queryKey: ["documents"] });
      void queryClient.invalidateQueries({ queryKey: ["import-preview"] });
    },
    onError: (err) => {
      setActionError(toDisplayErrorMessage(err, "Upload failed."));
    },
  });

  const commitMutation = useMutation({
    mutationFn: ({ documentId, accountId, sectionIndex, decisions, usdInrRate: rate }: {
      documentId: number;
      accountId?: number;
      sectionIndex?: number;
      decisions: Array<{ lineIndex: number; decision: "keep" | "skip" }>;
      usdInrRate?: string;
    }) =>
      commitImport(documentId, {
        accountId,
        sectionIndex,
        duplicateDecisions: decisions.length > 0 ? decisions : undefined,
        usdInrRate: rate ? rate.trim() : undefined,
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
      setActionError(toDisplayErrorMessage(err, "Could not commit import."));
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
      setActionError(toDisplayErrorMessage(err, "Could not undo import."));
    },
  });

  const retryMutation = useMutation({
    mutationFn: ({
      documentId,
      docType,
      accountId,
    }: {
      documentId: number;
      docType?: DocType | null;
      accountId?: number | null;
    }) =>
      retryDocument(
        documentId,
        docType !== undefined || accountId !== undefined
          ? { docType: docType ?? null, accountId: accountId ?? null }
          : undefined,
      ),
    onSuccess: (ref) => {
      setActionError(null);
      setWatchedJobId(ref.jobId);
      void queryClient.invalidateQueries({ queryKey: ["documents"] });
      void queryClient.invalidateQueries({ queryKey: ["jobs"] });
      void queryClient.invalidateQueries({ queryKey: ["extraction-reviews"] });
      void queryClient.invalidateQueries({ queryKey: ["import-preview"] });
    },
    onError: (err) => {
      setActionError(toDisplayErrorMessage(err, "Could not retry parse."));
    },
  });

  const retryFailedJobMutation = useMutation({
    mutationFn: retryJob,
    onSuccess: (ref) => {
      setActionError(null);
      setWatchedJobId(ref.jobId);
      void queryClient.invalidateQueries({ queryKey: ["documents"] });
      void queryClient.invalidateQueries({ queryKey: ["jobs"] });
    },
    onError: (err) => {
      setActionError(toDisplayErrorMessage(err, "Could not retry job."));
    },
  });

  const allPersonalAccounts = useMemo(
    () => (accountsQuery.data ?? []).filter((a) => a.kind !== "clearing" && !a.archived),
    [accountsQuery.data],
  );

  const filteredUploadAccountPickers = useMemo(
    () =>
      filterAccountOptions(allPersonalAccounts, {
        mode: "everyday",
        showAll: showAllAccounts,
        selectedAccountIds: [
          typeof uploadAccountId === "number" ? uploadAccountId : null,
          retryAccountId === "" ? null : retryAccountId,
          selectedAccountId === "" ? null : selectedAccountId,
        ],
      }),
    [allPersonalAccounts, showAllAccounts, uploadAccountId, retryAccountId, selectedAccountId],
  );

  const importableAccounts = filteredUploadAccountPickers.visible;
  const hiddenDepositAccountCount = filteredUploadAccountPickers.hiddenDepositCount;

  const accountById = useMemo(() => {
    const map = new Map<number, Account>();
    for (const acc of accountsQuery.data ?? []) {
      map.set(acc.id, acc);
    }
    return map;
  }, [accountsQuery.data]);

  const allowsMultiAccountUpload =
    !uploadDocType || !SINGLE_ACCOUNT_ONLY_DOC_TYPES.has(uploadDocType);
  const uploadNeedsAccount =
    uploadAccountId === ""
    && (!uploadDocType || !NON_ACCOUNT_DOC_TYPES.has(uploadDocType));

  const previewMismatchWarnings = useMemo(() => {
    if (!preview) {
      return activeDoc?.mismatchWarnings ?? [];
    }

    const combined = [...(preview.mismatchWarnings ?? [])];
    const selectedAccount =
      typeof selectedAccountId === "number" ? accountById.get(selectedAccountId) : undefined;
    const liveWarning = getLiveAccountMismatchWarning(preview.docType, selectedAccount);
    if (liveWarning && !combined.includes(liveWarning)) {
      combined.push(liveWarning);
    }
    return combined;
  }, [preview, activeDoc?.mismatchWarnings, selectedAccountId, accountById]);

  function handleFiles(filesList: FileList | null) {
    if (!filesList || filesList.length === 0) {
      return;
    }

    if (uploadNeedsAccount) {
      setActionError(
        "Choose an account before uploading (or select 'Multiple accounts / not tied to one account').",
      );
      return;
    }

    uploadMutation.mutate({
      files: Array.from(filesList),
      docType: uploadDocType || undefined,
      accountId: typeof uploadAccountId === "number" ? uploadAccountId : undefined,
    });
  }

  function openDocumentTab(doc: DocumentItem) {
    const key = `doc-${doc.id}`;
    setOpenTabs((prev) => {
      if (prev.some((tab) => tab.key === key)) {
        return prev;
      }
      return [
        ...prev,
        {
          key,
          fileName: doc.originalFilename,
          outcome: null,
          documentId: doc.id,
          jobId: doc.jobId,
        },
      ];
    });
    setActiveTabKey(key);
    if (doc.status === "received" || doc.status === "parsing") {
      setWatchedJobId(doc.jobId);
    } else {
      setWatchedJobId(null);
    }
  }

  function closeTab(keyToClose: string) {
    setOpenTabs((prev) => {
      const idx = prev.findIndex((t) => t.key === keyToClose);
      const next = prev.filter((t) => t.key !== keyToClose);
      if (activeTab?.key === keyToClose) {
        const replacement = next[Math.min(idx, next.length - 1)] ?? null;
        setActiveTabKey(replacement?.key ?? null);
      }
      return next;
    });
  }

  const parsedRejection =
    activeDoc?.status === "rejected"
      ? parseRejectDetail(activeDoc.rejectDetail, activeDoc.rejectCode)
      : null;

  const isSectionCommitted =
    preview !== undefined &&
    activeDoc !== null &&
    (preview.committed ?? (activeDoc.status === "committed" && (preview.sections?.length ?? 0) <= 1));

  const previewCurrency =
    preview && INDMONEY_DOC_TYPES.has(preview.docType) ? "USD" : "INR";
  const requiresUsdInrRate = preview?.docType === "indmoney_holdings";
  const allowsOptionalUsdInrRate = preview?.docType === "indmoney_wallet";
  const usdInrRateValid = isValidUsdInrRate(usdInrRate);
  const usdInrRateError =
    usdInrRate.trim().length > 0 && !usdInrRateValid
      ? "Enter a positive USD to INR rate (up to 6 decimal places, e.g. 86.50)."
      : null;

  return (
    <div className="tt-reveal flex flex-col gap-6">
      <header className="flex flex-wrap items-start justify-between gap-4">
        <div>
          <h1 className="text-title font-medium text-foreground">Import statements</h1>
          <p className="mt-1 text-sm text-secondary-foreground">
            Upload unlocked bank PDFs or exports, review extracted lines across tabs, then commit or undo.
          </p>
        </div>
      </header>

      {llmUsageQuery.data && llmUsageSummary ? (
        <section
          aria-label="OpenAI key and monthly usage"
          className="tt-glass-card flex flex-wrap items-center justify-between gap-3 rounded-xl border border-border px-4 py-3 text-xs"
        >
          <div className="flex flex-wrap items-center gap-2">
            <StatusBadge tone={llmUsageSummary.tone} label={llmUsageSummary.badgeLabel} />
            <span className="font-medium text-foreground">AI card extraction:</span>
            <span className="text-secondary-foreground">{llmUsageSummary.summaryText}</span>
          </div>
          <div className="flex flex-wrap items-center gap-3 tabular-nums text-secondary-foreground">
            <span>
              {llmUsageQuery.data.callCount} {llmUsageQuery.data.callCount === 1 ? "call" : "calls"} · $
              {llmUsageQuery.data.totalCostUsd} USD this month ({llmUsageQuery.data.model})
            </span>
            <Link to="/health" className="font-medium text-primary underline">
              Health
            </Link>
            <Link to="/settings" className="font-medium text-primary underline">
              Settings
            </Link>
          </div>
        </section>
      ) : null}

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
          "tt-transition-action flex flex-col items-center justify-center gap-3 rounded-xl border-2 border-dashed p-8 text-center",
          isDragging ? "border-primary bg-primary-soft" : "border-primary/45 bg-surface-raised",
        )}
      >
        <Upload className="h-icon-box w-icon-box text-primary" aria-hidden="true" />
        <div>
          <p className="text-sm font-medium text-foreground">
            Drop unlocked statement PDFs here
          </p>
          <p className="mt-1 text-xs text-muted-foreground">
            Choose which account or card a PDF belongs to before uploading (or choose Multiple accounts / not tied to one account for multi-account, Payslip, Form 16, or CAS PDFs).
          </p>
        </div>

        <div className="grid w-full max-w-dialog grid-cols-1 gap-3 text-left sm:grid-cols-2">
          <div className="flex flex-col gap-1">
            <label htmlFor="upload-doc-type" className="text-xs font-medium text-secondary-foreground">
              This is a… (optional)
            </label>
            <select
              id="upload-doc-type"
              value={uploadDocType}
              onChange={(event) => {
                const nextType = event.target.value as DocType | "";
                setUploadDocType(nextType);
                if (nextType && NON_ACCOUNT_DOC_TYPES.has(nextType)) {
                  setUploadAccountId((prev) => (prev === "" ? "multi" : prev));
                } else if (nextType && SINGLE_ACCOUNT_ONLY_DOC_TYPES.has(nextType)) {
                  setUploadAccountId((prev) => (prev === "multi" ? "" : prev));
                }
              }}
              className="h-nav-row rounded-md border border-input bg-input-bg px-3 text-sm text-foreground"
            >
              <option value="">Auto-detect</option>
              {UPLOAD_DOC_TYPE_OPTIONS.map((opt) => (
                <option key={opt.value} value={opt.value}>
                  {opt.label}
                </option>
              ))}
            </select>
          </div>

          <div className="flex flex-col gap-1">
            <div className="flex items-center justify-between gap-2">
              <label htmlFor="upload-account-select" className="text-xs font-medium text-secondary-foreground">
                Account / card
              </label>
              {hiddenDepositAccountCount > 0 ? (
                <button
                  type="button"
                  onClick={() => setShowAllAccounts((prev) => !prev)}
                  className="text-xs font-medium text-primary underline"
                >
                  {showAllAccounts ? "Hide deposit accounts" : "Show all accounts"}
                </button>
              ) : null}
            </div>
            <select
              id="upload-account-select"
              required
              aria-required="true"
              value={uploadAccountId}
              onChange={(event) => {
                const val = event.target.value;
                setUploadAccountId(
                  val === "" ? "" : val === "multi" ? "multi" : Number(val),
                );
                if (val !== "") {
                  setActionError(null);
                }
              }}
              className="h-nav-row rounded-md border border-input bg-input-bg px-3 text-sm text-foreground"
            >
              <option value="">Select account...</option>
              {allowsMultiAccountUpload ? (
                <option value="multi">Multiple accounts / not tied to one account</option>
              ) : null}
              {importableAccounts.map((account) => (
                <option key={account.id} value={account.id}>
                  {account.name}
                  {account.maskedIdentifier ? ` (••${account.maskedIdentifier})` : ""}
                </option>
              ))}
            </select>
          </div>
        </div>
        {uploadNeedsAccount ? (
          <p className="text-xs text-muted-foreground">
            Select an account above before choosing or dropping files.
          </p>
        ) : null}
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
            disabled={uploadMutation.isPending || uploadNeedsAccount}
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

      {openTabs.length > 0 && activeTab ? (
        <section className="rounded-lg border border-border bg-card p-5">
          <div
            role="tablist"
            aria-label="Imported file previews"
            className="flex items-center gap-2 overflow-x-auto border-b border-border pb-3"
          >
            {openTabs.map((tab) => {
              const doc =
                tab.documentId !== null
                  ? documents.find((d) => d.id === tab.documentId) ?? null
                  : null;
              const isSelected = tab.key === activeTab.key;
              const badgeLabel = doc?.status ?? tab.outcome ?? "queued";
              const badgeTone = doc
                ? docStatusTone(doc.status)
                : tab.outcome === "unsupported" || tab.outcome === "password_protected"
                  ? "down"
                  : tab.outcome === "queued"
                    ? "ok"
                    : "warn";

              return (
                <div
                  key={tab.key}
                  className={cn(
                    "flex shrink-0 items-center gap-1 rounded-md border px-2.5 py-1.5 text-xs",
                    isSelected
                      ? "border-primary bg-primary-soft text-foreground"
                      : "border-border bg-card text-secondary-foreground",
                  )}
                >
                  <button
                    type="button"
                    role="tab"
                    aria-selected={isSelected}
                    onClick={() => {
                      setActiveTabKey(tab.key);
                      if (doc && (doc.status === "received" || doc.status === "parsing")) {
                        setWatchedJobId(doc.jobId);
                      } else {
                        setWatchedJobId(null);
                      }
                    }}
                    className="flex items-center gap-2 font-medium"
                  >
                    <span>{tab.fileName}</span>
                    <StatusBadge tone={badgeTone} label={badgeLabel} />
                    {tab.outcome === "duplicate_file" ? (
                      <span className="text-muted-foreground">(duplicate)</span>
                    ) : null}
                  </button>
                  <button
                    type="button"
                    aria-label={`Close ${tab.fileName}`}
                    onClick={() => closeTab(tab.key)}
                    className="ml-1 rounded-sm p-0.5 text-muted-foreground hover:text-foreground"
                  >
                    <X className="h-icon-sm w-icon-sm" aria-hidden="true" />
                  </button>
                </div>
              );
            })}
          </div>

          <div role="tabpanel" className="mt-4">
            {activeTab.outcome === "password_protected" || activeTab.outcome === "unsupported" ? (
              <div
                role="alert"
                className="rounded-md border border-destructive bg-destructive-soft p-4 text-sm text-destructive"
              >
                <p className="font-medium">
                  {activeTab.fileName} —{" "}
                  {activeTab.outcome === "password_protected"
                    ? "Password-protected PDF"
                    : "Unsupported file"}
                </p>
                <p className="mt-1 text-xs">
                  {describeDocumentError(activeTab.outcome) ??
                    (activeTab.outcome === "password_protected"
                      ? "This PDF is password-protected. Print or save an unlocked copy without a password, then drop it again."
                      : "This file type is not supported. Drop an unlocked SBI or Axis statement PDF.")}
                </p>
              </div>
            ) : activeDoc?.status === "rejected" && parsedRejection ? (
              <div
                role="alert"
                className="min-w-0 max-w-full overflow-hidden rounded-md border border-destructive bg-destructive-soft p-5 text-sm text-destructive"
              >
                <div className="flex flex-wrap items-center justify-between gap-3">
                  <h2 className="min-w-0 break-words text-base font-medium">
                    Document #{activeDoc.id} ({activeDoc.originalFilename}) rejected (
                    {activeDoc.rejectCode ?? "rejected"})
                  </h2>
                  <div className="flex flex-wrap items-center gap-2">
                    <CopyButton
                      label="Copy error"
                      ariaLabel={`Copy rejection details for ${activeDoc.originalFilename}`}
                      value={[
                        `Document #${activeDoc.id} (${activeDoc.originalFilename})`,
                        `Status: ${activeDoc.rejectCode ?? "rejected"}`,
                        `Check: ${parsedRejection.check}`,
                        parsedRejection.location ? `Location: ${parsedRejection.location}` : "",
                        parsedRejection.expected ? `Expected: ${parsedRejection.expected}` : "",
                        parsedRejection.found ? `Found: ${parsedRejection.found}` : "",
                        activeDoc.rejectDetail ? `Detail: ${activeDoc.rejectDetail}` : "",
                      ]
                        .filter(Boolean)
                        .join("\n")}
                    />
                    <Button
                      type="button"
                      variant="outline"
                      size="sm"
                      disabled={retryMutation.isPending}
                      onClick={() =>
                        retryMutation.mutate({
                          documentId: activeDoc.id,
                          docType: retryDocType === "" ? null : retryDocType,
                          accountId: retryAccountId === "" ? null : retryAccountId,
                        })
                      }
                    >
                      <RotateCcw className="size-icon-sm" aria-hidden="true" />
                      Retry parse
                    </Button>
                  </div>
                </div>
                {(activeDoc.mismatchWarnings ?? []).length > 0 ? (
                  <div className="mt-3 rounded-md border border-warning bg-warning-soft p-3 text-xs text-warning">
                    <p className="font-medium">Selection check</p>
                    <ul className="mt-1 list-disc space-y-0.5 pl-4">
                      {(activeDoc.mismatchWarnings ?? []).map((warning) => (
                        <li key={warning}>{warning}</li>
                      ))}
                    </ul>
                  </div>
                ) : null}
                <div className="mt-3 grid grid-cols-1 gap-3 rounded-md border border-border bg-card p-3 text-foreground sm:grid-cols-2">
                  <div className="flex flex-col gap-1">
                    <label htmlFor="retry-doc-type" className="text-xs font-medium text-secondary-foreground">
                      Statement type for retry
                    </label>
                    <select
                      id="retry-doc-type"
                      value={retryDocType}
                      onChange={(event) => setRetryDocType(event.target.value as DocType | "")}
                      className="h-nav-row rounded-md border border-input bg-input-bg px-2 text-xs text-foreground"
                    >
                      <option value="">Auto-detect</option>
                      {UPLOAD_DOC_TYPE_OPTIONS.map((opt) => (
                        <option key={opt.value} value={opt.value}>
                          {opt.label}
                        </option>
                      ))}
                    </select>
                  </div>
                  <div className="flex flex-col gap-1">
                    <label htmlFor="retry-account-select" className="text-xs font-medium text-secondary-foreground">
                      Account / card for retry
                    </label>
                    <select
                      id="retry-account-select"
                      value={retryAccountId}
                      onChange={(event) =>
                        setRetryAccountId(event.target.value ? Number(event.target.value) : "")
                      }
                      className="h-nav-row rounded-md border border-input bg-input-bg px-2 text-xs text-foreground"
                    >
                      <option value="">Auto-detect</option>
                      {importableAccounts.map((account) => (
                        <option key={account.id} value={account.id}>
                          {account.name}
                          {account.maskedIdentifier ? ` (••${account.maskedIdentifier})` : ""}
                        </option>
                      ))}
                    </select>
                  </div>
                </div>
                {describeDocumentError(parsedRejection.check, activeDoc.rejectCode) ? (
                  <p className="mt-2 text-xs font-medium">
                    {describeDocumentError(parsedRejection.check, activeDoc.rejectCode)}
                  </p>
                ) : null}
                <dl className="mt-3 grid grid-cols-1 gap-2 sm:grid-cols-2">
                  <div>
                    <dt className="text-xs font-medium text-muted-foreground">Check</dt>
                    <dd className="mt-0.5 font-medium">{parsedRejection.check}</dd>
                  </div>
                  {parsedRejection.location ? (
                    <div>
                      <dt className="text-xs font-medium text-muted-foreground">Location</dt>
                      <dd className="mt-0.5 font-medium tabular-nums">{parsedRejection.location}</dd>
                    </div>
                  ) : null}
                  {parsedRejection.expected ? (
                    <div>
                      <dt className="text-xs font-medium text-muted-foreground">Expected</dt>
                      <dd className="mt-0.5 font-medium tabular-nums">{parsedRejection.expected}</dd>
                    </div>
                  ) : null}
                  {parsedRejection.found ? (
                    <div>
                      <dt className="text-xs font-medium text-muted-foreground">Found</dt>
                      <dd className="mt-0.5 font-medium tabular-nums">{parsedRejection.found}</dd>
                    </div>
                  ) : null}
                </dl>
                {activeDoc.rejectDetail ? (
                  <p className="mt-3 break-words [overflow-wrap:anywhere] text-xs">{activeDoc.rejectDetail}</p>
                ) : null}

                {diagnosticsQuery.isLoading ? (
                  <p className="mt-4 text-xs text-secondary-foreground">
                    Loading pages sent for parsing...
                  </p>
                ) : diagnosticsQuery.data ? (
                  <div className="mt-4 flex min-w-0 max-w-full flex-col gap-4">
                    <SourcePagesViewer
                      pages={diagnosticsQuery.data.sourcePages}
                      title="Pages sent for parsing"
                      emptyMessage="No extracted text pages could be read from this file."
                    />
                    {diagnosticsQuery.data.extractedJson ? (
                      <JsonTreeViewer
                        value={diagnosticsQuery.data.extractedJson}
                        title="Extracted JSON"
                      />
                    ) : null}
                  </div>
                ) : null}
              </div>
            ) : !canPreviewActive ? (
              <div className="rounded-md border border-border p-4" aria-live="polite">
                {activeJobQuery.data ? (
                  <div className="flex flex-wrap items-center justify-between gap-3">
                    <div className="flex flex-wrap items-center gap-3 text-sm">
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
                      {(activeJobQuery.data.finishedAt ??
                        activeJobQuery.data.updatedAt ??
                        activeJobQuery.data.startedAt) ? (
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
                        disabled={retryMutation.isPending || retryFailedJobMutation.isPending}
                        onClick={() => {
                          if (activeDoc) {
                            retryMutation.mutate({ documentId: activeDoc.id });
                          } else {
                            retryFailedJobMutation.mutate(activeJobQuery.data!.id);
                          }
                        }}
                      >
                        <RotateCcw className="h-icon-sm w-icon-sm" aria-hidden="true" />
                        Retry job
                      </Button>
                    ) : null}
                  </div>
                ) : (
                  <p className="text-sm text-muted-foreground">
                    Waiting for {activeTab.fileName} to finish parsing...
                  </p>
                )}
              </div>
            ) : (
              <div>
                <div className="flex flex-wrap items-center justify-between gap-3">
                  <div>
                    <h2 className="text-base font-medium text-foreground">
                      Preview: {activeDoc.originalFilename}
                    </h2>
                    <p className="mt-0.5 text-xs text-muted-foreground">
                      {activeDoc.docType} · Status: {activeDoc.status}
                      {activeTab.outcome === "duplicate_file" ? " · Re-uploaded duplicate" : ""}
                    </p>
                  </div>

                  <div className="flex flex-wrap items-center gap-2">
                    {preview ? (
                      <CopyButton
                        label="Copy summary"
                        ariaLabel={`Copy preview summary for ${activeDoc.originalFilename}`}
                        value={[
                          `${activeDoc.originalFilename} (${activeDoc.docType})`,
                          `Period: ${formatDateOnly(preview.periodStart)} to ${formatDateOnly(preview.periodEnd)}`,
                          `Opening: ${preview.openingBalance} · Closing: ${preview.closingBalance}`,
                          `Lines: ${preview.newLines} new, ${preview.existingLines} existing (${preview.totalLines} total)`,
                        ].join("\n")}
                      />
                    ) : null}
                    {activeDoc.status === "committed" ? (
                      <Button
                        type="button"
                        variant="outline"
                        disabled={undoMutation.isPending}
                        onClick={() => undoMutation.mutate(activeDoc.id)}
                      >
                        <RotateCcw className="size-icon-sm" aria-hidden="true" />
                        {undoMutation.isPending ? "Undoing..." : "Undo import"}
                      </Button>
                    ) : null}
                  </div>
                </div>

                {previewQuery.isLoading ? (
                  <p className="mt-4 text-sm text-muted-foreground">Loading preview...</p>
                ) : previewQuery.isError ? (
                  <p className="mt-4 text-sm text-destructive" role="alert">
                    {toDisplayErrorMessage(previewQuery.error, "Could not load preview.")}
                  </p>
                ) : preview ? (
                  <div className="mt-4 flex flex-col gap-5">
                    {(preview.sections?.length ?? 0) > 1 ? (
                      <div className="flex flex-col gap-2">
                        <label
                          className="text-xs font-medium text-secondary-foreground"
                          htmlFor="section-select"
                        >
                          Statement section ({preview.sections?.length ?? 0} detected)
                        </label>
                        <select
                          id="section-select"
                          value={resolvedSectionIndex ?? 0}
                          onChange={(event) => {
                            const nextIdx = Number(event.target.value);
                            setSectionByTabKey((prev) => ({
                              ...prev,
                              [activeTab.key]: nextIdx,
                            }));
                          }}
                          className="h-nav-row w-full max-w-unlock rounded-md border border-input bg-input-bg px-3 text-sm text-foreground"
                        >
                          {(preview.sections ?? []).map((section) => {
                            const sectionAccount =
                              section.accountId !== null && section.accountId !== undefined
                                ? accountById.get(section.accountId)
                                : undefined;
                            const stateSuffix = section.committed
                              ? "committed"
                              : section.totalLines === 0
                                ? "empty"
                                : "pending commit";
                            return (
                              <option key={section.sectionIndex} value={section.sectionIndex}>
                                Section {section.sectionIndex + 1}: {section.accountType}
                                {section.maskedAccountNumber
                                  ? ` (${section.maskedAccountNumber})`
                                  : ""}
                                {sectionAccount ? ` → ${sectionAccount.name}` : ""}
                                {" "}· {section.totalLines} line(s) · {stateSuffix}
                              </option>
                            );
                          })}
                        </select>
                      </div>
                    ) : null}

                    {(() => {
                      const resolvedLinkedAccountId = isSectionCommitted
                        ? preview.accountId ??
                          (typeof selectedAccountId === "number" ? selectedAccountId : null) ??
                          activeDoc?.accountId ??
                          activeDoc?.selectedAccountId ??
                          null
                        : (typeof selectedAccountId === "number" ? selectedAccountId : null) ??
                          preview.accountId ??
                          activeDoc?.selectedAccountId ??
                          null;
                      const linkedAccount =
                        resolvedLinkedAccountId !== null
                          ? accountById.get(resolvedLinkedAccountId)
                          : undefined;

                      return (
                        <div className="grid grid-cols-2 gap-4 sm:grid-cols-3 lg:grid-cols-6">
                          <div>
                            <p className="text-xs text-muted-foreground">Linked account</p>
                            <p className="mt-1 text-sm font-medium text-foreground">
                              {linkedAccount ? (
                                <>
                                  {linkedAccount.name}
                                  {linkedAccount.maskedIdentifier
                                    ? ` (••${linkedAccount.maskedIdentifier})`
                                    : ""}
                                  {linkedAccount.archived ? " (archived)" : ""}
                                </>
                              ) : resolvedLinkedAccountId !== null ? (
                                `Account #${resolvedLinkedAccountId}`
                              ) : (
                                <span className="text-warning">Choose target account below</span>
                              )}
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
                              {preview.newLines} new · {preview.existingLines} existing (
                              {preview.totalLines} total)
                            </p>
                          </div>
                          <div>
                            <p className="text-xs text-muted-foreground">Checks</p>
                            <div className="mt-1 flex flex-wrap gap-1">
                              {preview.checks.map((chk) => {
                                const hasRoundingNote = (preview.roundingAdjustments ?? []).some(
                                  (adj) => adj.check === chk.name,
                                );
                                const tone = !chk.passed ? "down" : hasRoundingNote ? "warn" : "ok";
                                return (
                                  <StatusBadge
                                    key={chk.name}
                                    tone={tone}
                                    label={chk.name}
                                  />
                                );
                              })}
                            </div>
                          </div>
                        </div>
                      );
                    })()}

                    {previewMismatchWarnings.length > 0 ? (
                      <div
                        role="status"
                        className="flex items-start gap-2 rounded-md border border-warning bg-warning-soft px-3 py-2 text-xs text-warning"
                      >
                        <AlertTriangle className="mt-0.5 h-icon-sm w-icon-sm shrink-0" aria-hidden="true" />
                        <div>
                          <p className="font-medium">Does this match what you picked?</p>
                          <ul className="mt-1 list-disc space-y-0.5 pl-4">
                            {previewMismatchWarnings.map((warning) => (
                              <li key={warning}>{warning}</li>
                            ))}
                          </ul>
                        </div>
                      </div>
                    ) : null}

                    {(preview.roundingAdjustments ?? []).length > 0 ? (
                      <div className="rounded-md border border-warning bg-warning-soft px-3 py-2 text-xs text-warning">
                        {(() => {
                          const adjustments = preview.roundingAdjustments ?? [];
                          const totalDelta = sumMoneyStrings(adjustments.map((a) => a.accountDelta));
                          const signedTotal = isNegativeMoney(totalDelta)
                            ? formatMoney(totalDelta)
                            : `+${formatMoney(totalDelta)}`;
                          return (
                            <>
                              <p className="font-medium">
                                Bank rounding notice ({adjustments.length} discrepancy within ₹0.05 tolerance)
                              </p>
                              <p className="mt-1">
                                The statement&apos;s printed balance differed slightly from row arithmetic (likely sub-paisa rounding by the bank). Committing will post a {signedTotal} rounding adjustment entry so the account balance matches the closing balance.
                              </p>
                              <ul className="mt-1.5 list-disc space-y-0.5 pl-4 tabular-nums">
                                {adjustments.map((adj, idx) => {
                                  const signedAdj = isNegativeMoney(adj.accountDelta)
                                    ? formatMoney(adj.accountDelta)
                                    : `+${formatMoney(adj.accountDelta)}`;
                                  const checkLabel =
                                    adj.check === "running_balance"
                                      ? "Running balance"
                                      : adj.check === "opening_closing"
                                        ? "Opening / closing balance"
                                        : adj.check;
                                  return (
                                    <li key={`${adj.check}-${adj.location}-${idx}`}>
                                      {checkLabel} at {adj.location} ({formatDateOnly(adj.postingDate)}): expected {formatMoney(adj.expectedBalance)}, printed {formatMoney(adj.foundBalance)} ({signedAdj})
                                    </li>
                                  );
                                })}
                              </ul>
                            </>
                          );
                        })()}
                      </div>
                    ) : null}

                    {preview.overlapsClosedMonth ? (
                      <p className="rounded-md border border-warning bg-warning-soft px-3 py-2 text-xs text-warning">
                        Overlaps closed month {preview.overlapsClosedMonth}. Committing will reopen
                        that month.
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
                                    <div className="font-medium text-foreground">
                                      {dup.line.description}
                                    </div>
                                    <div className="text-xs text-muted-foreground tabular-nums">
                                      {formatDateOnly(dup.line.postingDate)} · Page {dup.line.page},
                                      row {dup.line.rowOnPage}
                                    </div>
                                  </td>
                                  <td className="pr-4 text-right font-medium text-foreground tabular-nums">
                                    {dup.line.direction === "D" ? "-" : "+"}
                                    {formatMoney(dup.line.amount)}
                                  </td>
                                  <td className="pr-4 text-xs text-secondary-foreground">
                                    {dup.matches[0]?.description ?? "Existing row"} (
                                    {formatDateOnly(dup.matches[0]?.postingDate)})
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
                                      className="h-8 rounded-md border border-input bg-input-bg px-2 text-xs text-foreground"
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
                        Extracted lines (
                        {(preview.lines ?? []).length > 0
                          ? (preview.lines ?? []).length
                          : preview.totalLines}
                        )
                      </h3>
                      <ExtractedLinesTable lines={preview.lines ?? []} currency={previewCurrency} />
                    </div>

                    <div className="flex flex-wrap items-end justify-between gap-4 border-t border-border pt-4">
                      {isSectionCommitted ? (
                        <p className="text-xs text-secondary-foreground">
                          This account section has already been committed to the ledger.
                        </p>
                      ) : preview.totalLines === 0 ? (
                        <p className="text-xs text-muted-foreground">
                          No transaction lines in this section.
                        </p>
                      ) : (
                        <>
                          <div className="flex flex-col gap-1">
                            <div className="flex items-center justify-between gap-2">
                              <label
                                htmlFor="commit-account-select"
                                className="text-xs font-medium text-secondary-foreground"
                              >
                                Target account
                              </label>
                              {hiddenDepositAccountCount > 0 ? (
                                <button
                                  type="button"
                                  onClick={() => setShowAllAccounts((prev) => !prev)}
                                  className="text-xs font-medium text-primary underline"
                                >
                                  {showAllAccounts ? "Hide deposit accounts" : "Show all accounts"}
                                </button>
                              ) : null}
                            </div>
                            <select
                              id="commit-account-select"
                              value={selectedAccountId}
                              onChange={(event) =>
                                setSelectedAccountId(
                                  event.target.value ? Number(event.target.value) : "",
                                )
                              }
                              className="h-nav-row min-w-sidebar rounded-md border border-input bg-input-bg px-3 text-sm text-foreground"
                            >
                              <option value="">Select account...</option>
                              {importableAccounts.map((account) => (
                                <option key={account.id} value={account.id}>
                                  {account.name}
                                  {account.maskedIdentifier
                                    ? ` (••${account.maskedIdentifier})`
                                    : ""}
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

                          {requiresUsdInrRate || allowsOptionalUsdInrRate ? (
                            <div className="flex flex-col gap-1">
                              <label
                                htmlFor="commit-usd-inr-rate"
                                className="text-xs font-medium text-secondary-foreground"
                              >
                                {requiresUsdInrRate
                                  ? "USD → INR rate (required)"
                                  : "USD → INR rate (optional)"}
                              </label>
                              <input
                                id="commit-usd-inr-rate"
                                type="text"
                                inputMode="decimal"
                                value={usdInrRate}
                                onChange={(event) => setUsdInrRate(event.target.value)}
                                placeholder="e.g. 86.50"
                                className="h-nav-row w-full rounded-md border border-input bg-input-bg px-3 text-sm text-foreground tabular-nums sm:w-auto"
                              />
                              <p className="text-xs text-muted-foreground">
                                {requiresUsdInrRate
                                  ? "Enter the INDmoney USD→INR rate on the snapshot date."
                                  : "Only needed if no LRS deposit rate is recorded yet."}
                              </p>
                              {usdInrRateError ? (
                                <p className="text-xs text-destructive" role="alert">
                                  {usdInrRateError}
                                </p>
                              ) : null}
                            </div>
                          ) : null}

                          <Button
                            type="button"
                            disabled={
                              commitMutation.isPending ||
                              selectedAccountId === "" ||
                              preview.totalLines === 0 ||
                              (requiresUsdInrRate && !usdInrRateValid) ||
                              usdInrRateError !== null
                            }
                            onClick={() => {
                              const decisions = preview.possibleDuplicates.map((dup) => ({
                                lineIndex: dup.lineIndex,
                                decision: duplicateDecisions[dup.lineIndex] ?? ("skip" as const),
                              }));
                              commitMutation.mutate({
                                documentId: preview.documentId,
                                accountId:
                                  typeof selectedAccountId === "number"
                                    ? selectedAccountId
                                    : undefined,
                                sectionIndex: resolvedSectionIndex,
                                decisions,
                                usdInrRate: usdInrRateValid ? usdInrRate.trim() : undefined,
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
              </div>
            )}
          </div>
        </section>
      ) : null}

      <ExtractionReviewPanel
        onPromotedToStaged={(documentId) => {
          setOpenTabs((prev) => {
            const tabKey = `doc-${documentId}`;
            const nextTab: ImportTab = {
              key: tabKey,
              fileName: `Document #${documentId}`,
              outcome: "queued",
              documentId,
              jobId: null,
            };
            const exists = prev.some((t) => t.key === tabKey || t.documentId === documentId);
            return exists ? prev : [...prev, nextTab];
          });
          setActiveTabKey(`doc-${documentId}`);
        }}
      />

      <section className="tt-glass-card rounded-xl border border-border p-5">
        <h2 className="text-base font-medium text-foreground">Uploaded documents</h2>
        {documentsQuery.isLoading ? (
          <p className="mt-3 text-sm text-muted-foreground">Loading documents...</p>
        ) : documents.length === 0 ? (
          <p className="mt-3 text-sm text-muted-foreground">
            No documents uploaded yet. Drop a statement above to begin.
          </p>
        ) : (
          <div className="tt-rubberband-scroll mt-3 overflow-x-auto">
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
                    <td className="pr-4 text-secondary-foreground">
                      {DOC_TYPE_LABELS[doc.docType] ?? doc.docType}
                    </td>
                    <td className="pr-4">
                      <StatusBadge
                        tone={docStatusTone(doc.status)}
                        label={DOC_STATUS_LABELS[doc.status] ?? doc.status}
                      />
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
                            onClick={() => openDocumentTab(doc)}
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
                        {doc.status === "rejected" ? (
                          <Button
                            type="button"
                            variant="outline"
                            size="sm"
                            disabled={retryMutation.isPending}
                            onClick={() => {
                              openDocumentTab(doc);
                              retryMutation.mutate({ documentId: doc.id });
                            }}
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
                            onClick={() => openDocumentTab(doc)}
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
