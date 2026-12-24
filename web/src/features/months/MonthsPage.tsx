import { useMemo, useState } from "react";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { AxisBottom, AxisLeft } from "@visx/axis";
import { GridRows } from "@visx/grid";
import { Group } from "@visx/group";
import { scaleBand, scaleLinear } from "@visx/scale";
import { Bar } from "@visx/shape";
import { Clock, LockKeyhole, Play, Square } from "lucide-react";
import { motion, useReducedMotion } from "motion/react";
import { useSelectedMonth } from "@/app/MonthContext";
import { MonthYearPicker } from "@/app/MonthYearPicker";
import { useInsideShell } from "@/app/ShellContext";
import {
  addCoverageExemption,
  closeMonth,
  endImportSession,
  fetchCloseChecklist,
  fetchCoverage,
  fetchImportSessions,
  fetchMonths,
  startImportSession,
  type ImportSession,
} from "@/api/client";
import { formatDateOnly, formatTimestamp, formatYearMonthLabel } from "@/lib/dates";
import { toDisplayErrorMessage } from "@/lib/errors";
import { formatInr, formatSharePercent } from "@/lib/money";
import { Button } from "@/ui/button";
import { StatusBadge, type StatusTone } from "@/ui/status-badge";
import { TT_DURATION_REVEAL_S, TT_EASE } from "@/ui/motion-tokens";
import { StatusToastBanner } from "@/ui/status-toast";

const CHART_WIDTH = 640;
const CHART_HEIGHT = 200;
const CHART_MARGIN = { top: 16, right: 16, bottom: 28, left: 48 };

function monthStateTone(state: "open" | "closed" | "changed_after_close"): StatusTone {
  switch (state) {
    case "closed":
      return "ok";
    case "changed_after_close":
      return "warn";
    default:
      return "info";
  }
}

function accountStatusTone(status: "covered" | "gap" | "exempt"): StatusTone {
  switch (status) {
    case "covered":
      return "ok";
    case "exempt":
      return "neutral";
    case "gap":
      return "warn";
  }
}

export function MonthsPage() {
  const insideShell = useInsideShell();
  const queryClient = useQueryClient();
  const { selectedMonth, setSelectedMonth } = useSelectedMonth();

  const [exemptReasons, setExemptReasons] = useState<Record<number, string>>({});
  const [feedback, setFeedback] = useState<string | null>(null);
  const [actionError, setActionError] = useState<string | null>(null);
  const reducedMotion = useReducedMotion();

  const coverageQuery = useQuery({
    queryKey: ["coverage"],
    queryFn: fetchCoverage,
    retry: false,
  });

  const monthsQuery = useQuery({
    queryKey: ["months"],
    queryFn: fetchMonths,
    retry: false,
  });

  const checklistQuery = useQuery({
    queryKey: ["months", "checklist", selectedMonth],
    queryFn: () => fetchCloseChecklist(selectedMonth),
    retry: false,
  });

  const sessionsQuery = useQuery({
    queryKey: ["import-sessions"],
    queryFn: fetchImportSessions,
    retry: false,
  });

  function invalidateMonthQueries() {
    void queryClient.invalidateQueries({ queryKey: ["coverage"] });
    void queryClient.invalidateQueries({ queryKey: ["months"] });
    void queryClient.invalidateQueries({ queryKey: ["import-sessions"] });
    void queryClient.invalidateQueries({ queryKey: ["spending"] });
  }

  const closeMutation = useMutation({
    mutationFn: () => closeMonth(selectedMonth),
    onMutate: () => {
      setActionError(null);
      setFeedback(null);
    },
    onSuccess: (state) => {
      setFeedback(`Closed ${formatYearMonthLabel(state.yearMonth)}.`);
      invalidateMonthQueries();
    },
    onError: (err) => {
      setActionError(toDisplayErrorMessage(err, "Could not close month."));
    },
  });

  const exemptMutation = useMutation({
    mutationFn: ({ accountId, reason }: { accountId: number; reason?: string }) =>
      addCoverageExemption(selectedMonth, { accountId, reason }),
    onMutate: () => {
      setActionError(null);
      setFeedback(null);
    },
    onSuccess: () => {
      setFeedback("Coverage exemption recorded for this cycle.");
      invalidateMonthQueries();
    },
    onError: (err) => {
      setActionError(toDisplayErrorMessage(err, "Could not record exemption."));
    },
  });

  const startSessionMutation = useMutation({
    mutationFn: () => startImportSession(selectedMonth),
    onMutate: () => {
      setActionError(null);
      setFeedback(null);
    },
    onSuccess: () => {
      setFeedback("Import session timer started.");
      invalidateMonthQueries();
    },
    onError: (err) => {
      setActionError(toDisplayErrorMessage(err, "Could not start import session."));
    },
  });

  const endSessionMutation = useMutation({
    mutationFn: (sessionId: number) => endImportSession(sessionId),
    onMutate: () => {
      setActionError(null);
      setFeedback(null);
    },
    onSuccess: () => {
      setFeedback("Import session ended.");
      invalidateMonthQueries();
    },
    onError: (err) => {
      setActionError(toDisplayErrorMessage(err, "Could not end import session."));
    },
  });

  const coverage = coverageQuery.data ?? [];
  const months = monthsQuery.data ?? [];
  const checklist = checklistQuery.data;
  const sessions = sessionsQuery.data ?? [];

  const activeSession = useMemo(
    () => sessions.find((s) => s.endedAt === null) ?? null,
    [sessions],
  );

  const selectedMonthState = useMemo(
    () => months.find((m) => m.yearMonth === selectedMonth),
    [months, selectedMonth],
  );

  const completedSessions = useMemo(
    () =>
      sessions
        .filter((s): s is ImportSession & { durationMinutes: number } => s.durationMinutes !== null)
        .slice(0, 12)
        .reverse(),
    [sessions],
  );

  const innerWidth = CHART_WIDTH - CHART_MARGIN.left - CHART_MARGIN.right;
  const innerHeight = CHART_HEIGHT - CHART_MARGIN.top - CHART_MARGIN.bottom;

  const maxMinutes = useMemo(() => {
    let maxVal = 30;
    for (const s of completedSessions) {
      if (s.durationMinutes > maxVal) {
        maxVal = Math.ceil(s.durationMinutes / 10) * 10;
      }
    }
    return maxVal;
  }, [completedSessions]);

  const xScale = useMemo(
    () =>
      scaleBand<string>({
        domain: completedSessions.map((s) => `#${s.id}`),
        range: [0, innerWidth],
        padding: 0.35,
      }),
    [completedSessions, innerWidth],
  );

  const yScale = useMemo(
    () =>
      scaleLinear<number>({
        domain: [0, maxMinutes],
        range: [innerHeight, 0],
      }),
    [innerHeight, maxMinutes],
  );

  return (
    <div className="tt-reveal flex flex-col gap-6">
      <header className="flex flex-wrap items-start justify-between gap-4">
        <div>
          <h1 className="text-title font-medium text-foreground">Months &amp; closing</h1>
          <p className="mt-1 text-sm text-secondary-foreground">
            Check statement coverage, verify closing balances, close completed months, and track monthly session durations.
          </p>
        </div>

        <div className="flex flex-wrap items-center gap-3">
          {!insideShell ? (
            <MonthYearPicker value={selectedMonth} onChange={setSelectedMonth} />
          ) : null}
          {activeSession ? (
            <div className="flex items-center gap-3 rounded-lg border border-border bg-card px-3 py-2 text-xs">
              <Clock className="size-icon-sm text-primary" aria-hidden="true" />
              <span>
                Session #{activeSession.id} open · {activeSession.documentsCount} doc
                {activeSession.documentsCount === 1 ? "" : "s"}
              </span>
              <Button
                type="button"
                size="sm"
                variant="outline"
                disabled={endSessionMutation.isPending}
                onClick={() => endSessionMutation.mutate(activeSession.id)}
              >
                <Square className="size-icon-sm" aria-hidden="true" />
                End session
              </Button>
            </div>
          ) : (
            <Button
              type="button"
              size="sm"
              variant="outline"
              disabled={startSessionMutation.isPending}
              onClick={() => startSessionMutation.mutate()}
            >
              <Play className="size-icon-sm" aria-hidden="true" />
              Start session
            </Button>
          )}
        </div>
      </header>

      <StatusToastBanner
        message={actionError ?? feedback}
        tone={actionError ? "destructive" : "positive"}
        onDismiss={() => {
          setActionError(null);
          setFeedback(null);
        }}
      />

      {/* Closing checklist for selectedMonth */}
      <section className="tt-paper rounded-xl border border-border p-5">
        <div className="flex flex-wrap items-start justify-between gap-4">
          <div>
            <div className="flex flex-wrap items-center gap-2">
              <h2 className="text-base font-medium text-foreground">
                Close checklist: {formatYearMonthLabel(selectedMonth)}
              </h2>
              {selectedMonthState?.state === "closed" ? (
                <motion.span
                  className="tt-stamp"
                  initial={reducedMotion ? false : { opacity: 0, scale: 1.6, rotate: -3 }}
                  animate={{ opacity: 1, scale: 1, rotate: -3 }}
                  transition={{ duration: reducedMotion ? 0 : TT_DURATION_REVEAL_S, ease: TT_EASE }}
                >
                  closed
                </motion.span>
              ) : (
                <StatusBadge
                  tone={monthStateTone(selectedMonthState?.state ?? "open")}
                  label={selectedMonthState?.state ?? "open"}
                />
              )}
            </div>
            {checklist ? (
              <p className="mt-1 text-xs text-muted-foreground tabular-nums">
                Unlabelled {formatInr(checklist.unlabelledAmount)} (
                {formatSharePercent(checklist.unlabelledShare)}, {checklist.unlabelledCount} lines) ·
                Pending transfers: {checklist.pendingTransfers}
              </p>
            ) : null}
          </div>

          <Button
            type="button"
            disabled={!checklist?.canClose || closeMutation.isPending}
            onClick={() => closeMutation.mutate()}
          >
            <LockKeyhole className="size-icon-sm" aria-hidden="true" />
            {closeMutation.isPending ? "Closing..." : "Close month"}
          </Button>
        </div>

        {checklistQuery.isLoading ? (
          <p className="mt-4 text-sm text-muted-foreground">Loading checklist...</p>
        ) : !checklist || checklist.accounts.length === 0 ? (
          <p className="mt-4 text-sm text-secondary-foreground">
            No active spending accounts open for {formatYearMonthLabel(selectedMonth)}.
          </p>
        ) : (
          <div className="mt-4 overflow-x-auto">
            <table className="w-full border-collapse text-left text-sm">
              <thead>
                <tr className="border-b border-border text-xs text-muted-foreground">
                  <th className="py-2 pr-3 font-medium">Account</th>
                  <th className="py-2 pr-3 font-medium">Covered to</th>
                  <th className="py-2 pr-3 font-medium">Status</th>
                  <th className="py-2 pr-3 text-right font-medium">Ledger</th>
                  <th className="py-2 pr-3 text-right font-medium">Statement</th>
                  <th className="py-2 text-right font-medium">Exemption</th>
                </tr>
              </thead>
              <tbody>
                {checklist.accounts.map((acc) => (
                  <tr key={acc.accountId} className="border-b border-border last:border-b-0">
                    <td className="py-3 pr-3 font-medium text-foreground">{acc.accountName}</td>
                    <td className="py-3 pr-3 text-xs text-muted-foreground tabular-nums">
                      {formatDateOnly(acc.coveredTo, "None")}
                    </td>
                    <td className="py-3 pr-3">
                      <div className="flex flex-col gap-1">
                        <StatusBadge tone={accountStatusTone(acc.status)} label={acc.status} />
                        {acc.gap ? (
                          <span className="text-xs text-warning">{acc.gap}</span>
                        ) : null}
                      </div>
                    </td>
                    <td className="py-3 pr-3 text-right tabular-nums text-foreground">
                      {formatInr(acc.ledgerBalance)}
                    </td>
                    <td className="py-3 pr-3 text-right tabular-nums">
                      {acc.statementClosingBalance ? (
                        <div>
                          <div>{formatInr(acc.statementClosingBalance)}</div>
                          {acc.balancesMatch !== null ? (
                            <span
                              className={
                                acc.balancesMatch ? "text-xs text-positive" : "text-xs text-destructive"
                              }
                            >
                              {acc.balancesMatch ? "Matches" : "Mismatch"}
                            </span>
                          ) : null}
                        </div>
                      ) : (
                        <span className="text-xs text-muted-foreground">—</span>
                      )}
                    </td>
                    <td className="py-3 text-right">
                      {acc.status === "gap" ? (
                        <div className="flex items-center justify-end gap-2">
                          <input
                            type="text"
                            aria-label={`Exemption reason for ${acc.accountName}`}
                            placeholder="No statement"
                            value={exemptReasons[acc.accountId] ?? ""}
                            onChange={(e) =>
                              setExemptReasons((prev) => ({
                                ...prev,
                                [acc.accountId]: e.target.value,
                              }))
                            }
                            className="w-32 rounded-md border border-input bg-input-bg px-2 py-1 text-xs text-foreground"
                          />
                          <Button
                            type="button"
                            size="sm"
                            variant="outline"
                            disabled={exemptMutation.isPending}
                            onClick={() =>
                              exemptMutation.mutate({
                                accountId: acc.accountId,
                                reason: exemptReasons[acc.accountId]?.trim() || "No statement this cycle",
                              })
                            }
                          >
                            Exempt
                          </Button>
                        </div>
                      ) : null}
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
      </section>

      <div className="grid gap-6 lg:grid-cols-2">
        {/* Account Coverage */}
        <section className="tt-paper rounded-xl border border-border p-5">
          <h2 className="text-base font-medium text-foreground">Account coverage</h2>
          <div className="mt-3 overflow-x-auto">
            <table className="w-full border-collapse text-left text-sm">
              <thead>
                <tr className="border-b border-border text-xs text-muted-foreground">
                  <th className="py-2 pr-3 font-medium">Account</th>
                  <th className="py-2 pr-3 font-medium">Covered to</th>
                  <th className="py-2 font-medium">Next</th>
                </tr>
              </thead>
              <tbody>
                {coverage.map((c) => (
                  <tr key={c.accountId} className="border-b border-border last:border-b-0">
                    <td className="py-2 pr-3 font-medium text-foreground">
                      {c.accountName}
                      {c.isSpendingAccount ? (
                        <span className="ml-2 rounded-sm bg-surface-raised px-2 py-0 text-xs font-normal text-secondary-foreground">
                          Spending
                        </span>
                      ) : null}
                    </td>
                    <td className="py-2 pr-3 text-xs tabular-nums text-foreground">
                      {formatDateOnly(c.coveredTo, "None")}
                    </td>
                    <td className="py-2 text-xs text-muted-foreground">
                      {c.nextDueHint ?? "—"}
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        </section>

        {/* Months history */}
        <section className="tt-paper rounded-xl border border-border p-5">
          <h2 className="text-base font-medium text-foreground">Tracked months</h2>
          <div className="mt-3 flex flex-col gap-2">
            {months.map((m) => (
              <div
                key={m.yearMonth}
                className="flex flex-wrap items-center justify-between gap-2 rounded-lg border border-border px-3 py-2 text-sm"
              >
                <button
                  type="button"
                  onClick={() => setSelectedMonth(m.yearMonth)}
                  className="text-left font-medium text-foreground hover:underline"
                >
                  {formatYearMonthLabel(m.yearMonth)}
                </button>
                <div className="flex items-center gap-2">
                  <StatusBadge tone={monthStateTone(m.state)} label={m.state} />
                  {m.closedAt ? (
                    <span className="text-xs text-muted-foreground">
                      {formatTimestamp(m.closedAt)}
                    </span>
                  ) : null}
                </div>
              </div>
            ))}
          </div>
        </section>
      </div>

      {/* Session duration trend (D-080) */}
      <section className="rounded-xl border border-border bg-card p-5">
        <div className="flex flex-wrap items-start justify-between gap-4">
          <div>
            <h2 className="text-base font-medium text-foreground">
              Monthly session duration trend
            </h2>
            <p className="mt-1 text-xs text-muted-foreground">
              Target 30 minutes per monthly close session.
            </p>
          </div>
        </div>

        {completedSessions.length > 0 ? (
          <div className="mt-4 overflow-x-auto">
            <svg
              width={CHART_WIDTH}
              height={CHART_HEIGHT}
              role="img"
              aria-label="Session durations in minutes"
              className="max-w-full"
            >
              <Group left={CHART_MARGIN.left} top={CHART_MARGIN.top}>
                <GridRows
                  scale={yScale}
                  width={innerWidth}
                  stroke="var(--chart-grid)"
                  strokeDasharray="2 2"
                />
                {completedSessions.map((sess) => {
                  const key = `#${sess.id}`;
                  const barX = xScale(key) ?? 0;
                  const barW = xScale.bandwidth();
                  const barY = yScale(sess.durationMinutes);
                  const barH = Math.max(2, innerHeight - barY);
                  return (
                    <Bar
                      key={sess.id}
                      x={barX}
                      y={barY}
                      width={barW}
                      height={barH}
                      fill={sess.durationMinutes <= 30 ? "var(--primary)" : "var(--warning)"}
                      rx={4}
                    />
                  );
                })}
                <AxisLeft
                  scale={yScale}
                  stroke="var(--border)"
                  tickStroke="var(--border)"
                  tickLabelProps={() => ({
                    fill: "var(--muted-foreground)",
                    fontSize: 11,
                    textAnchor: "end",
                    dy: "0.33em",
                  })}
                />
                <AxisBottom
                  top={innerHeight}
                  scale={xScale}
                  stroke="var(--border)"
                  tickStroke="var(--border)"
                  tickLabelProps={() => ({
                    fill: "var(--muted-foreground)",
                    fontSize: 11,
                    textAnchor: "middle",
                  })}
                />
              </Group>
            </svg>
          </div>
        ) : (
          <p className="mt-3 text-sm text-secondary-foreground">
            No completed sessions yet. Upload statements and close a month to record session duration.
          </p>
        )}

        {sessions.length > 0 ? (
          <div className="mt-4 overflow-x-auto">
            <table className="w-full border-collapse text-left text-xs">
              <thead>
                <tr className="border-b border-border text-muted-foreground">
                  <th className="py-2 pr-3 font-medium">Session</th>
                  <th className="py-2 pr-3 font-medium">Started</th>
                  <th className="py-2 pr-3 font-medium">Ended</th>
                  <th className="py-2 pr-3 font-medium">Target month</th>
                  <th className="py-2 pr-3 text-right font-medium">Docs</th>
                  <th className="py-2 text-right font-medium">Duration</th>
                </tr>
              </thead>
              <tbody>
                {sessions.map((s) => (
                  <tr key={s.id} className="border-b border-border last:border-b-0">
                    <td className="py-2 pr-3 font-medium text-foreground">#{s.id}</td>
                    <td className="py-2 pr-3 text-secondary-foreground">{formatTimestamp(s.startedAt)}</td>
                    <td className="py-2 pr-3 text-secondary-foreground">
                      {s.endedAt ? formatTimestamp(s.endedAt) : "Open"}
                    </td>
                    <td className="py-2 pr-3 text-secondary-foreground">{s.targetMonth ?? "—"}</td>
                    <td className="py-2 pr-3 text-right tabular-nums">{s.documentsCount}</td>
                    <td className="py-2 text-right tabular-nums">
                      {s.durationMinutes !== null ? `${s.durationMinutes} min` : "In progress"}
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        ) : null}
      </section>
    </div>
  );
}
