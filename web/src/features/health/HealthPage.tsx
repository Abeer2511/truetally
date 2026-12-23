import { useEffect, useMemo, useRef, useState, type FormEvent } from "react";
import { Link } from "react-router";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import {
  Activity,
  AlertTriangle,
  Archive,
  Database,
  Disc,
  Download,
  HardDrive,
  KeyRound,
  RefreshCw,
  RotateCcw,
  ShieldCheck,
  Sparkles,
  type LucideIcon,
} from "lucide-react";
import {
  ApiError,
  fetchBackups,
  fetchDiagnosticBundle,
  fetchDocuments,
  fetchHealth,
  fetchJob,
  fetchJobs,
  fetchLlmUsage,
  resetImports,
  retryJob,
  startBackup,
  updateBackupExternalCopy,
  type DocumentItem,
  type HealthComponent,
  type ResetImportsResult,
} from "@/api/client";
import { formatBytes, formatTimestamp } from "@/lib/dates";
import { describeDocumentError, toDisplayErrorMessage } from "@/lib/errors";
import { downloadJsonFile } from "@/lib/download";
import { describeOpenAiKeyStatus } from "@/lib/llmUsage";
import { Button } from "@/ui/button";
import { CopyButton } from "@/ui/copy-button";
import { StatusBadge, type StatusTone } from "@/ui/status-badge";

const COMPONENT_LABELS: Record<HealthComponent["name"], string> = {
  database: "Database",
  jobs: "Background jobs",
  backups: "Local & mirror backups",
  external_drive: "External drive copy",
  data_key: "Backup encryption key",
  disk_space: "Disk space",
  restore_test: "Monthly restore test",
  openai_key: "OpenAI API key",
};

const COMPONENT_ICONS: Record<HealthComponent["name"], LucideIcon> = {
  database: Database,
  jobs: Activity,
  backups: Archive,
  external_drive: HardDrive,
  data_key: KeyRound,
  disk_space: Disc,
  restore_test: ShieldCheck,
  openai_key: Sparkles,
};

const STATUS_LABELS: Record<HealthComponent["status"], string> = {
  ok: "OK",
  warn: "Attention",
  down: "Down",
};

function getErrorText(error: unknown): string {
  return toDisplayErrorMessage(error, "Could not complete the request. Please try again.");
}

function getResetErrorText(error: unknown): string {
  if (error instanceof ApiError) {
    if (error.code === "wrong_passphrase") {
      return "Wrong passphrase. Nothing was deleted.";
    }
    if (error.code === "too_many_attempts") {
      return "Too many wrong passphrases. Wait 5 minutes before trying again.";
    }
  }
  return getErrorText(error);
}

function getBackupStatusTone(status: string): StatusTone {
  switch (status) {
    case "done":
      return "ok";
    case "running":
      return "info";
    case "failed":
      return "down";
    default:
      return "neutral";
  }
}

export function HealthPage() {
  const queryClient = useQueryClient();
  const [activeBackupJobId, setActiveBackupJobId] = useState<number | null>(null);
  const [backupNotice, setBackupNotice] = useState<{ tone: StatusTone; text: string } | null>(null);
  const [bundleError, setBundleError] = useState<string | null>(null);
  const [bundleDownloading, setBundleDownloading] = useState(false);
  const [resetPanelOpen, setResetPanelOpen] = useState(false);
  const [resetPassphrase, setResetPassphrase] = useState("");
  const [resetConfirmWipe, setResetConfirmWipe] = useState(false);
  const [resetError, setResetError] = useState<string | null>(null);
  const [resetSummary, setResetSummary] = useState<ResetImportsResult | null>(null);

  const healthQuery = useQuery({
    queryKey: ["health"],
    queryFn: fetchHealth,
    retry: false,
  });

  const backupsQuery = useQuery({
    queryKey: ["backups"],
    queryFn: fetchBackups,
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

  const jobsQuery = useQuery({
    queryKey: ["jobs"],
    queryFn: () => fetchJobs(),
    refetchInterval: (query) => {
      const list = query.state.data ?? [];
      return list.some((job) => job.status === "pending" || job.status === "running")
        ? 1500
        : false;
    },
    retry: false,
  });

  const jobs = jobsQuery.data ?? [];
  const visibleJobs = useMemo(
    () => jobs.filter((job) => job.status !== "done").slice(0, 10),
    [jobs],
  );
  const hasActiveJobs = visibleJobs.some(
    (job) => job.status === "pending" || job.status === "running",
  );
  const hadActiveJobsRef = useRef(false);

  useEffect(() => {
    if (hadActiveJobsRef.current && !hasActiveJobs) {
      void queryClient.invalidateQueries({ queryKey: ["health"] });
      void queryClient.invalidateQueries({ queryKey: ["backups"] });
      void queryClient.invalidateQueries({ queryKey: ["documents"] });
    }
    hadActiveJobsRef.current = hasActiveJobs;
  }, [hasActiveJobs, queryClient]);
  const needsDocumentNames = visibleJobs.some(
    (job) =>
      job.subjectId !== null &&
      (job.kind === "parse_document" || job.kind === "llm_extract" || job.kind === "cas_parse"),
  );

  const documentsQuery = useQuery({
    queryKey: ["documents"],
    queryFn: () => fetchDocuments(),
    enabled: needsDocumentNames,
    retry: false,
  });

  const documentById = useMemo(() => {
    const map = new Map<number, DocumentItem>();
    for (const doc of documentsQuery.data ?? []) {
      map.set(doc.id, doc);
    }
    return map;
  }, [documentsQuery.data]);

  const activeJobQuery = useQuery({
    queryKey: ["job", activeBackupJobId],
    queryFn: () => fetchJob(activeBackupJobId!),
    enabled: activeBackupJobId !== null,
    refetchInterval: (query) => {
      const status = query.state.data?.status;
      return status === "done" || status === "failed" ? false : 1000;
    },
    retry: false,
  });

  useEffect(() => {
    const job = activeJobQuery.data;
    if (!job || activeBackupJobId === null) {
      return;
    }

    if (job.status === "done") {
      setActiveBackupJobId(null);
      setBackupNotice({ tone: "ok", text: `Backup job #${job.id} completed.` });
      void queryClient.invalidateQueries({ queryKey: ["health"] });
      void queryClient.invalidateQueries({ queryKey: ["backups"] });
      void queryClient.invalidateQueries({ queryKey: ["jobs"] });
    } else if (job.status === "failed") {
      setActiveBackupJobId(null);
      const reason = job.errorCode ? ` (${job.errorCode})` : "";
      setBackupNotice({ tone: "down", text: `Backup job #${job.id} failed${reason}.` });
      void queryClient.invalidateQueries({ queryKey: ["health"] });
      void queryClient.invalidateQueries({ queryKey: ["backups"] });
      void queryClient.invalidateQueries({ queryKey: ["jobs"] });
    }
  }, [activeJobQuery.data, activeBackupJobId, queryClient]);

  const startBackupMutation = useMutation({
    mutationFn: startBackup,
    onSuccess: (jobRef) => {
      setActiveBackupJobId(jobRef.jobId);
      setBackupNotice({ tone: "info", text: `Backup job #${jobRef.jobId} queued...` });
      void queryClient.invalidateQueries({ queryKey: ["jobs"] });
    },
    onError: (error) => {
      setBackupNotice({ tone: "down", text: getErrorText(error) });
    },
  });

  const confirmExternalMutation = useMutation({
    mutationFn: ({ backupId, copiedToExternal }: { backupId: number; copiedToExternal: boolean }) =>
      updateBackupExternalCopy(backupId, copiedToExternal),
    onSuccess: async () => {
      await Promise.all([
        queryClient.invalidateQueries({ queryKey: ["backups"] }),
        queryClient.invalidateQueries({ queryKey: ["health"] }),
      ]);
    },
  });

  const retryJobMutation = useMutation({
    mutationFn: (jobId: number) => retryJob(jobId),
    onSuccess: async () => {
      await Promise.all([
        queryClient.invalidateQueries({ queryKey: ["jobs"] }),
        queryClient.invalidateQueries({ queryKey: ["health"] }),
        queryClient.invalidateQueries({ queryKey: ["documents"] }),
      ]);
    },
  });

  const resetImportsMutation = useMutation({
    mutationFn: resetImports,
    onSuccess: async (summary) => {
      setResetSummary(summary);
      setResetPassphrase("");
      setResetConfirmWipe(false);
      setResetError(null);
      setResetPanelOpen(false);
      await Promise.all([
        queryClient.invalidateQueries({ queryKey: ["health"] }),
        queryClient.invalidateQueries({ queryKey: ["backups"] }),
        queryClient.invalidateQueries({ queryKey: ["jobs"] }),
        queryClient.invalidateQueries({ queryKey: ["documents"] }),
        queryClient.invalidateQueries({ queryKey: ["import-preview"] }),
        queryClient.invalidateQueries({ queryKey: ["accounts"] }),
        queryClient.invalidateQueries({ queryKey: ["lines"] }),
        queryClient.invalidateQueries({ queryKey: ["entries"] }),
        queryClient.invalidateQueries({ queryKey: ["spending"] }),
        queryClient.invalidateQueries({ queryKey: ["unknown-payees"] }),
        queryClient.invalidateQueries({ queryKey: ["transfers"] }),
        queryClient.invalidateQueries({ queryKey: ["months"] }),
        queryClient.invalidateQueries({ queryKey: ["coverage"] }),
        queryClient.invalidateQueries({ queryKey: ["import-sessions"] }),
      ]);
    },
    onError: (error) => {
      setResetPassphrase("");
      setResetError(getResetErrorText(error));
    },
  });

  function handleResetSubmit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    setResetError(null);
    if (!resetConfirmWipe || resetPassphrase.length === 0) {
      return;
    }
    resetImportsMutation.mutate({
      passphrase: resetPassphrase,
      confirmWipe: resetConfirmWipe,
    });
  }

  async function handleDownloadBundle() {
    setBundleError(null);
    setBundleDownloading(true);
    try {
      const bundle = await fetchDiagnosticBundle();
      const dateStamp = new Date().toISOString().slice(0, 10);
      downloadJsonFile(`truetally-diagnostics-${dateStamp}.json`, bundle);
    } catch (error) {
      setBundleError(getErrorText(error));
    } finally {
      setBundleDownloading(false);
    }
  }

  function handleRefreshAll() {
    void queryClient.invalidateQueries({ queryKey: ["health"] });
    void queryClient.invalidateQueries({ queryKey: ["backups"] });
    void queryClient.invalidateQueries({ queryKey: ["jobs"] });
    if (needsDocumentNames) {
      void queryClient.invalidateQueries({ queryKey: ["documents"] });
    }
  }

  const backups = backupsQuery.data ?? [];
  const latestDoneBackup = backups.find((run) => run.status === "done") ?? null;

  const statusCopySummary = useMemo(() => {
    const components = healthQuery.data?.components ?? [];
    const componentsText = components
      .map((c) => `${COMPONENT_LABELS[c.name]}: ${STATUS_LABELS[c.status]}`)
      .join(" · ");
    const overall = components.some((c) => c.status === "down")
      ? "down"
      : components.some((c) => c.status === "warn")
        ? "attention"
        : components.length > 0
          ? "ok"
          : "unknown";
    return [
      `TrueTally v${healthQuery.data?.appVersion ?? "—"} (${overall})`,
      componentsText,
      latestDoneBackup
        ? `Latest backup #${latestDoneBackup.id} (${formatTimestamp(latestDoneBackup.finishedAt ?? latestDoneBackup.startedAt)}, ${formatBytes(latestDoneBackup.sizeBytes)})`
        : "No completed backup yet",
    ]
      .filter(Boolean)
      .join("\n");
  }, [healthQuery.data, latestDoneBackup]);

  return (
    <div className="tt-reveal flex flex-col gap-6">
      <header className="flex flex-wrap items-center justify-between gap-4">
        <div>
          <h1 className="text-title font-medium text-foreground">Health</h1>
          <p className="mt-1 text-sm text-secondary-foreground">
            Service status, backups, external copy confirmation, and diagnostics
            {healthQuery.data ? ` · v${healthQuery.data.appVersion}` : ""}.
          </p>
        </div>
        <Button type="button" variant="outline" onClick={handleRefreshAll}>
          <RefreshCw className="size-icon-sm" strokeWidth={1.5} aria-hidden="true" />
          <span>Refresh</span>
        </Button>
      </header>

      {/* Actions & external copy confirmation */}
      <section
        aria-labelledby="backup-actions-heading"
        className="rounded-lg border border-border bg-card p-5"
      >
        <div className="flex flex-wrap items-center justify-between gap-2">
          <h2 id="backup-actions-heading" className="text-base font-medium text-foreground">
            Backups and diagnostics
          </h2>
          <CopyButton
            value={statusCopySummary}
            label="Copy status"
            ariaLabel="Copy service health and backup status summary"
            disabled={!healthQuery.data}
          />
        </div>

        <div className="mt-4 flex flex-wrap items-center gap-3">
          <Button
            type="button"
            disabled={startBackupMutation.isPending || activeBackupJobId !== null}
            onClick={() => {
              setBackupNotice(null);
              void startBackupMutation.mutateAsync();
            }}
          >
            <HardDrive className="size-icon-sm" strokeWidth={1.5} aria-hidden="true" />
            <span>
              {startBackupMutation.isPending || activeBackupJobId !== null
                ? "Backing up..."
                : "Back up now"}
            </span>
          </Button>

          <Button
            type="button"
            variant="outline"
            disabled={bundleDownloading}
            onClick={() => {
              void handleDownloadBundle();
            }}
          >
            <Download className="size-icon-sm" strokeWidth={1.5} aria-hidden="true" />
            <span>
              {bundleDownloading ? "Preparing bundle..." : "Download diagnostic bundle"}
            </span>
          </Button>
        </div>

        {backupNotice ? (
          <div className="mt-3 flex items-center gap-2" role="status">
            <StatusBadge tone={backupNotice.tone} label={backupNotice.tone === "ok" ? "Done" : backupNotice.tone === "down" ? "Error" : "Running"} />
            <span className="text-sm text-secondary-foreground">{backupNotice.text}</span>
          </div>
        ) : null}

        {bundleError ? (
          <p className="mt-3 text-sm text-destructive" role="alert">
            Diagnostic bundle failed: {bundleError}
          </p>
        ) : null}

        <div className="mt-5 border-t border-border pt-4">
          <label
            htmlFor="external-copy-checkbox"
            className="flex items-start gap-3 text-sm text-foreground"
          >
            <input
              id="external-copy-checkbox"
              type="checkbox"
              className="mt-1 size-4 accent-primary"
              checked={latestDoneBackup?.copiedToExternal ?? false}
              disabled={!latestDoneBackup || confirmExternalMutation.isPending}
              onChange={(event) => {
                if (!latestDoneBackup) {
                  return;
                }
                void confirmExternalMutation.mutateAsync({
                  backupId: latestDoneBackup.id,
                  copiedToExternal: event.target.checked,
                });
              }}
            />
            <span className="flex flex-col gap-1">
              <span className="font-medium">Copied to external drive</span>
              <span className="text-xs text-muted-foreground">
                {latestDoneBackup
                  ? `Latest completed backup #${latestDoneBackup.id} (${formatTimestamp(
                    latestDoneBackup.finishedAt ?? latestDoneBackup.startedAt,
                  )}, ${formatBytes(latestDoneBackup.sizeBytes)})${latestDoneBackup.externalConfirmedAt
                    ? ` · Confirmed ${formatTimestamp(latestDoneBackup.externalConfirmedAt)}`
                    : ""
                  }`
                  : "Run a completed backup first before confirming an external copy."}
              </span>
            </span>
          </label>

          {confirmExternalMutation.error ? (
            <p className="mt-2 text-sm text-destructive" role="alert">
              Could not update external copy confirmation: {getErrorText(confirmExternalMutation.error)}
            </p>
          ) : null}
        </div>
      </section>

      {/* Health summary & components */}
      <section aria-labelledby="components-heading" className="rounded-lg border border-border bg-card p-5">
        <div className="flex flex-wrap items-baseline justify-between gap-2">
          <h2 id="components-heading" className="text-base font-medium text-foreground">
            System checks
          </h2>
          {healthQuery.data ? (
            <div className="flex flex-wrap gap-4 text-xs text-muted-foreground">
              <span>
                External copy:{" "}
                <strong className="font-medium text-foreground tabular-nums">
                  {formatTimestamp(healthQuery.data.lastExternalCopyAt)}
                </strong>
              </span>
              <span>
                Restore test:{" "}
                <strong className="font-medium text-foreground tabular-nums">
                  {formatTimestamp(healthQuery.data.lastRestoreVerifiedAt)}
                </strong>
              </span>
            </div>
          ) : null}
        </div>

        {healthQuery.isLoading ? (
          <p className="mt-4 text-sm text-muted-foreground">Loading health status...</p>
        ) : healthQuery.isError ? (
          <p className="mt-4 text-sm text-destructive" role="alert">
            Could not load health status: {getErrorText(healthQuery.error)}
          </p>
        ) : (
          <ul
            aria-label="System checks grid"
            className="mt-4 grid grid-cols-1 gap-3 sm:grid-cols-2 lg:grid-cols-4"
          >
            {healthQuery.data?.components.map((component) => {
              const Icon = COMPONENT_ICONS[component.name];
              const iconContainerTone =
                component.status === "down"
                  ? "bg-destructive-soft text-destructive"
                  : component.status === "warn"
                    ? "bg-warning-soft text-warning"
                    : "bg-positive-soft text-positive";

              return (
                <li
                  key={component.name}
                  className="tt-glass-card flex h-full flex-col justify-between gap-2 rounded-xl border border-border p-4"
                >
                  <div className="flex flex-col gap-2">
                    <div className="flex items-start justify-between gap-2">
                      <div className="flex min-w-0 items-center gap-2">
                        <span
                          className={`inline-flex shrink-0 items-center justify-center rounded-md p-2 ${iconContainerTone}`}
                        >
                          <Icon className="h-icon-sm w-icon-sm" strokeWidth={1.5} aria-hidden="true" />
                        </span>
                        <span className="text-sm font-medium text-foreground">
                          {COMPONENT_LABELS[component.name]}
                        </span>
                      </div>
                      <StatusBadge
                        tone={component.status}
                        label={STATUS_LABELS[component.status]}
                      />
                    </div>
                    <p className="text-xs text-secondary-foreground">{component.message}</p>
                  </div>
                  {component.fix ? (
                    <p className="text-xs text-muted-foreground">Fix: {component.fix}</p>
                  ) : null}
                </li>
              );
            })}
          </ul>
        )}
      </section>

      {/* OpenAI key & local usage (Concern 5) */}
      <section aria-labelledby="openai-usage-heading" className="rounded-lg border border-border bg-card p-5">
        <div className="flex flex-wrap items-center justify-between gap-2">
          <div className="flex items-center gap-2">
            <h2 id="openai-usage-heading" className="text-base font-medium text-foreground">
              AI extraction &amp; local usage
            </h2>
            {llmUsageSummary ? (
              <StatusBadge tone={llmUsageSummary.tone} label={llmUsageSummary.badgeLabel} />
            ) : null}
          </div>
          <Link
            to="/settings"
            className="text-xs font-medium text-primary underline underline-offset-4"
          >
            AI &amp; app settings
          </Link>
        </div>

        {llmUsageQuery.isLoading ? (
          <p className="mt-3 text-sm text-muted-foreground">Loading AI usage...</p>
        ) : llmUsageQuery.isError ? (
          <p className="mt-3 text-sm text-destructive" role="alert">
            Could not load local AI usage: {getErrorText(llmUsageQuery.error)}
          </p>
        ) : llmUsageQuery.data && llmUsageSummary ? (
          <div className="mt-3 space-y-3">
            <p className="text-sm text-secondary-foreground">{llmUsageSummary.summaryText}</p>
            <dl className="grid grid-cols-2 gap-4 text-sm sm:grid-cols-4 tabular-nums">
              <div>
                <dt className="text-xs text-muted-foreground">Model</dt>
                <dd className="mt-0.5 font-medium text-foreground">{llmUsageQuery.data.model}</dd>
              </div>
              <div>
                <dt className="text-xs text-muted-foreground">Month ({llmUsageQuery.data.month})</dt>
                <dd className="mt-0.5 font-medium text-foreground">
                  {llmUsageQuery.data.callCount} {llmUsageQuery.data.callCount === 1 ? "call" : "calls"}
                </dd>
              </div>
              <div>
                <dt className="text-xs text-muted-foreground">Tokens (in / out)</dt>
                <dd className="mt-0.5 font-medium text-foreground">
                  {llmUsageQuery.data.inputTokens} / {llmUsageQuery.data.outputTokens}
                </dd>
              </div>
              <div>
                <dt className="text-xs text-muted-foreground">Estimated cost</dt>
                <dd className="mt-0.5 font-medium text-foreground">
                  ${llmUsageQuery.data.totalCostUsd} USD
                </dd>
              </div>
            </dl>
            {llmUsageQuery.data.softWarningTriggered ? (
              <p className="rounded-md border border-warning bg-warning-soft px-3 py-2 text-xs text-warning">
                Estimated spend for {llmUsageQuery.data.month} reached the soft warning threshold
                {llmUsageQuery.data.softWarningUsd ? ` ($${llmUsageQuery.data.softWarningUsd} USD)` : ""}.
                Calls are not blocked.
              </p>
            ) : null}
          </div>
        ) : null}
      </section>

      {/* Failed / active jobs */}
      {visibleJobs.length > 0 ? (
        <section aria-labelledby="jobs-heading" className="rounded-lg border border-border bg-card p-5">
          <div className="flex flex-wrap items-center justify-between gap-2">
            <h2 id="jobs-heading" className="text-base font-medium text-foreground">
              Background jobs needing attention
            </h2>
            {hasActiveJobs ? (
              <div className="flex items-center gap-2 text-xs text-secondary-foreground" role="status">
                <StatusBadge tone="info" label="Live" />
                <span>Checking status every 1.5s...</span>
              </div>
            ) : null}
          </div>
          {retryJobMutation.isError ? (
            <p className="mt-2 text-xs text-destructive" role="alert">
              {getErrorText(retryJobMutation.error)}
            </p>
          ) : null}
          <div className="mt-4 overflow-x-auto">
            <table className="w-full border-collapse text-left text-sm">
              <thead>
                <tr className="h-table-row-dense border-b border-border text-xs text-muted-foreground">
                  <th className="pr-4 font-medium">Job</th>
                  <th className="pr-4 font-medium">Kind</th>
                  <th className="pr-4 font-medium">Document / Subject</th>
                  <th className="pr-4 font-medium">Status</th>
                  <th className="pr-4 font-medium">Details & last update</th>
                  <th className="text-right font-medium">Action</th>
                </tr>
              </thead>
              <tbody className="divide-y divide-border">
                {visibleJobs.map((job) => {
                  const linkedDoc = job.subjectId !== null ? documentById.get(job.subjectId) : undefined;
                  const lastUpdate = job.finishedAt ?? job.updatedAt ?? job.startedAt;
                  const isRetrying =
                    retryJobMutation.isPending && retryJobMutation.variables === job.id;
                  return (
                    <tr key={job.id} className="align-top">
                      <td className="py-3 pr-4 tabular-nums">
                        <div className="font-medium text-foreground">#{job.id}</div>
                        {job.attempts > 0 ? (
                          <div className="text-xs text-muted-foreground">
                            {job.status === "pending"
                              ? `Retrying (prior attempts: ${job.attempts})`
                              : `Attempt ${job.attempts}`}
                          </div>
                        ) : null}
                      </td>
                      <td className="py-3 pr-4 text-foreground">{job.kind}</td>
                      <td className="py-3 pr-4">
                        {linkedDoc ? (
                          <div>
                            <div className="font-medium text-foreground">
                              {linkedDoc.originalFilename}
                            </div>
                            <div className="text-xs text-muted-foreground tabular-nums">
                              Doc #{linkedDoc.id} · {linkedDoc.docType}
                            </div>
                          </div>
                        ) : job.subjectId !== null ? (
                          <span className="text-secondary-foreground tabular-nums">
                            {job.kind === "parse_document" ||
                              job.kind === "llm_extract" ||
                              job.kind === "cas_parse"
                              ? `Doc #${job.subjectId}`
                              : `#${job.subjectId}`}
                          </span>
                        ) : (
                          <span className="text-muted-foreground">—</span>
                        )}
                      </td>
                      <td className="py-3 pr-4">
                        <StatusBadge
                          tone={
                            job.status === "failed"
                              ? "down"
                              : job.status === "running"
                                ? "info"
                                : "warn"
                          }
                          label={job.status}
                        />
                      </td>
                      <td className="py-3 pr-4 text-xs text-secondary-foreground">
                        {job.status === "pending" ? (
                          <div className="font-medium text-foreground">
                            {job.attempts > 0
                              ? "Queued for retry — waiting for background worker (polls every 2s)..."
                              : "Queued — waiting for background worker (polls every 2s)..."}
                          </div>
                        ) : job.status === "running" ? (
                          <div className="font-medium text-foreground">
                            Processing now...
                          </div>
                        ) : (
                          <div className="font-medium text-foreground">
                            {job.errorCode ?? "—"}
                          </div>
                        )}
                        {job.errorDetail ? (
                          <div className="mt-0.5 text-secondary-foreground tabular-nums">
                            {job.errorDetail}
                          </div>
                        ) : null}
                        {job.status === "failed" && describeDocumentError(job.errorCode) ? (
                          <div className="mt-0.5 text-secondary-foreground">
                            {describeDocumentError(job.errorCode)}
                          </div>
                        ) : null}
                        {lastUpdate ? (
                          <div className="mt-0.5 text-muted-foreground tabular-nums">
                            {job.status === "pending" && job.attempts > 0
                              ? `Retry queued: ${formatTimestamp(lastUpdate)}`
                              : job.status === "running"
                                ? `Started: ${formatTimestamp(job.startedAt ?? lastUpdate)}`
                                : `Updated: ${formatTimestamp(lastUpdate)}`}
                          </div>
                        ) : null}
                      </td>
                      <td className="py-3 text-right">
                        {job.status === "failed" ? (
                          <Button
                            type="button"
                            size="xs"
                            variant="outline"
                            disabled={retryJobMutation.isPending}
                            onClick={() => {
                              void retryJobMutation.mutateAsync(job.id);
                            }}
                          >
                            {isRetrying ? "Retrying..." : "Retry"}
                          </Button>
                        ) : (
                          <span className="text-xs text-muted-foreground">
                            {job.status === "pending" ? "Queued" : "Running"}
                          </span>
                        )}
                      </td>
                    </tr>
                  );
                })}
              </tbody>
            </table>
          </div>
        </section>
      ) : null}

      {/* Recent backups */}
      <section aria-labelledby="backups-heading" className="rounded-lg border border-border bg-card p-5">
        <h2 id="backups-heading" className="text-base font-medium text-foreground">
          Recent backups
        </h2>

        {backupsQuery.isLoading ? (
          <p className="mt-4 text-sm text-muted-foreground">Loading backup runs...</p>
        ) : backupsQuery.isError ? (
          <p className="mt-4 text-sm text-destructive" role="alert">
            Could not load backup history: {getErrorText(backupsQuery.error)}
          </p>
        ) : backups.length === 0 ? (
          <p className="mt-4 text-sm text-muted-foreground">No backups recorded yet.</p>
        ) : (
          <div
            data-testid="recent-backups-scroll"
            className="mt-4 overflow-auto rounded-md border border-border"
            style={{ height: "calc(var(--sidebar-width) + var(--space-16))" }}
          >
            <table className="w-full border-collapse text-left text-sm">
              <thead className="sticky top-0 bg-surface-raised">
                <tr className="h-table-row-dense border-b border-border text-xs text-muted-foreground">
                  <th className="px-3 font-medium">Started</th>
                  <th className="px-3 font-medium">Reason</th>
                  <th className="px-3 font-medium">Status</th>
                  <th className="px-3 text-right font-medium">Size</th>
                  <th className="px-3 font-medium">Mirror</th>
                  <th className="px-3 font-medium">External drive</th>
                  <th className="px-3 font-medium">Restore test</th>
                </tr>
              </thead>
              <tbody className="divide-y divide-border">
                {backups.map((run) => (
                  <tr key={run.id} className="h-table-row">
                    <td className="px-3 tabular-nums">{formatTimestamp(run.startedAt)}</td>
                    <td className="px-3">{run.reason}</td>
                    <td className="px-3">
                      <StatusBadge tone={getBackupStatusTone(run.status)} label={run.status} />
                    </td>
                    <td className="px-3 text-right tabular-nums">{formatBytes(run.sizeBytes)}</td>
                    <td className="px-3">{run.copiedToMirror ? "Copied" : "No"}</td>
                    <td className="px-3">
                      {run.copiedToExternal
                        ? formatTimestamp(run.externalConfirmedAt, "Confirmed")
                        : "Not confirmed"}
                    </td>
                    <td className="px-3 tabular-nums">
                      {formatTimestamp(run.restoreVerifiedAt, "Not yet")}
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
      </section>

      {/* Reset imports */}
      <section aria-labelledby="reset-imports-heading" className="tt-glass-card rounded-xl border border-destructive/45 p-5">
        <div className="flex flex-wrap items-start justify-between gap-4">
          <div className="max-w-page">
            <h2 id="reset-imports-heading" className="text-base font-medium text-foreground">
              Reset imports &amp; ledger
            </h2>
            <p className="mt-1 text-sm text-secondary-foreground">
              Clears every uploaded statement (including undone and rejected files), imported statement lines,
              generated and manual ledger entries (including opening balance entries), reviews, transfer
              pairings, month closes, and import jobs, and resets every account opening balance to ₹0.00. Your
              accounts, categories, counterparties, and rules stay intact.
            </p>
          </div>

          {!resetPanelOpen ? (
            <Button
              type="button"
              variant="destructive"
              onClick={() => {
                setResetPanelOpen(true);
                setResetError(null);
              }}
            >
              <RotateCcw className="size-icon-sm" strokeWidth={1.5} aria-hidden="true" />
              Reset imports &amp; ledger...
            </Button>
          ) : null}
        </div>

        {resetSummary && !resetPanelOpen ? (
          <div
            role="status"
            className="mt-4 flex flex-wrap items-center gap-3 rounded-md border border-positive bg-positive-soft p-3 text-sm text-foreground"
          >
            <StatusBadge tone="ok" label="Reset complete" />
            <span>
              Removed {resetSummary.documentsDeleted} document(s), {resetSummary.linesDeleted} line(s),{" "}
              {resetSummary.labelsDeleted} review(s), {resetSummary.entriesDeleted} derived entry(ies), and{" "}
              {resetSummary.manualEntriesDeleted} manual entry(ies); reset {resetSummary.accountsOpeningReset}{" "}
              account opening balance(s) to ₹0.00.
              {resetSummary.backupRunId ? ` Saved backup #${resetSummary.backupRunId} first.` : ""}
            </span>
          </div>
        ) : null}

        {resetPanelOpen ? (
          <form
            onSubmit={handleResetSubmit}
            className="mt-4 flex flex-col gap-4 rounded-md border border-destructive bg-destructive-soft p-4"
            noValidate
          >
            <div className="flex items-start gap-3">
              <AlertTriangle
                className="mt-1 size-icon-sm shrink-0 text-destructive"
                strokeWidth={1.5}
                aria-hidden="true"
              />
              <div>
                <p className="text-sm font-medium text-destructive">Complete ledger &amp; import wipe</p>
                <p className="mt-1 text-sm text-foreground">
                  This permanently deletes all uploaded files, imported statement lines, manual ledger entries
                  (including opening balance entries), reviews, transfer links, month closes, and import history,
                  and resets every account opening balance to ₹0.00. A pre-reset encrypted backup is created
                  automatically before wiping.
                </p>
              </div>
            </div>

            <label className="flex cursor-pointer items-start gap-2 text-sm text-foreground">
              <input
                type="checkbox"
                checked={resetConfirmWipe}
                onChange={(event) => {
                  setResetConfirmWipe(event.target.checked);
                  if (resetError) {
                    setResetError(null);
                  }
                }}
                disabled={resetImportsMutation.isPending}
                className="mt-1 size-4 accent-destructive"
              />
              <span>
                I understand this permanently wipes all imported statements, manual ledger entries, and reviews,
                and sets every account opening balance to ₹0.00.
              </span>
            </label>

            <div className="flex max-w-unlock flex-col gap-2">
              <label htmlFor="reset-passphrase" className="text-xs font-medium text-foreground">
                Unlock passphrase
              </label>
              <input
                id="reset-passphrase"
                name="resetPassphrase"
                type="password"
                autoComplete="current-password"
                maxLength={200}
                value={resetPassphrase}
                onChange={(event) => {
                  setResetPassphrase(event.target.value);
                  if (resetError) {
                    setResetError(null);
                  }
                }}
                disabled={resetImportsMutation.isPending}
                placeholder="Enter your unlock passphrase"
                aria-invalid={resetError !== null}
                className="tt-transition-action h-10 w-full rounded-md border border-border bg-card px-3 text-sm text-foreground outline-none focus-visible:border-primary focus-visible:ring-2 focus-visible:ring-primary/30 disabled:opacity-50"
              />
            </div>

            {resetError ? (
              <p className="text-sm font-medium text-destructive" role="alert">
                {resetError}
              </p>
            ) : null}

            <div className="flex flex-wrap items-center gap-3">
              <Button
                type="submit"
                variant="destructive"
                disabled={!resetConfirmWipe || resetPassphrase.length === 0 || resetImportsMutation.isPending}
              >
                {resetImportsMutation.isPending ? "Resetting..." : "Confirm & reset"}
              </Button>
              <Button
                type="button"
                variant="outline"
                disabled={resetImportsMutation.isPending}
                onClick={() => {
                  setResetPanelOpen(false);
                  setResetPassphrase("");
                  setResetConfirmWipe(false);
                  setResetError(null);
                }}
              >
                Cancel
              </Button>
            </div>
          </form>
        ) : null}
      </section>
    </div>
  );
}
