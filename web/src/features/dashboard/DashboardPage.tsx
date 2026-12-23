import { useMemo, useState } from "react";
import { useQuery } from "@tanstack/react-query";
import { AxisBottom, AxisLeft } from "@visx/axis";
import { GridRows } from "@visx/grid";
import { Group } from "@visx/group";
import { scaleBand, scaleLinear } from "@visx/scale";
import { Bar } from "@visx/shape";
import {
  ArrowDownRight,
  ArrowRight,
  ArrowUpRight,
  CheckCircle2,
  FileWarning,
  GitCompareArrows,
  Inbox,
  ShieldCheck,
} from "lucide-react";
import { Link } from "react-router";
import { useLedgerFilters } from "@/app/LedgerFilterContext";
import { useSelectedMonth } from "@/app/MonthContext";
import {
  fetchAccounts,
  fetchEntries,
  fetchExtractionReviews,
  fetchMonthlySpending,
  fetchMonths,
  fetchSpendingTrend,
  fetchTransfers,
  type EntryItem,
  type SpendingTrendPoint,
} from "@/api/client";
import { formatDateOnly, formatYearMonthLabel, getYearMonthBounds, shiftYearMonth } from "@/lib/dates";
import { toDisplayErrorMessage } from "@/lib/errors";
import {
  absMoneyString,
  formatInr,
  formatPaise,
  formatSharePercent,
  isNegativeMoney,
  isZeroMoney,
  moneyToChartPercent,
  parsePaise,
  subtractMoneyStrings,
  sumMoneyStrings,
} from "@/lib/money";
import { cn } from "@/lib/utils";
import {
  DataTable,
  DataTableBody,
  DataTableCell,
  DataTableHead,
  DataTableHeaderCell,
  DataTableRow,
} from "@/ui/data-table";
import { MascotIllustration } from "@/ui/mascot";
import { MaskReveal } from "@/ui/mask-reveal";
import { EmptyState, ErrorState, LoadingState } from "@/ui/state-panels";
import { StatusBadge } from "@/ui/status-badge";
import { WidgetCard } from "@/ui/widget-card";

const TREND_SVG_WIDTH = 720;
const TREND_SVG_HEIGHT = 272;
const TREND_MARGIN = { top: 16, right: 16, bottom: 32, left: 72 };

const SERIES_META = [
  { key: "need", label: "Need", colorToken: "var(--primary)" },
  { key: "want", label: "Want", colorToken: "var(--info)" },
  { key: "savings", label: "Savings", colorToken: "var(--positive)" },
  { key: "unclassified", label: "Unclassified", colorToken: "var(--warning)" },
] as const;

const ENTRY_KIND_LABELS: Record<string, string> = {
  spend: "Spend",
  income: "Income",
  transfer: "Transfer",
  card_payment: "Card payment",
  investment: "Investment",
  refund: "Refund",
  opening_balance: "Opening balance",
  adjustment: "Adjustment",
  unclassified: "Unclassified",
};

function pointTotalString(point: SpendingTrendPoint): string {
  return sumMoneyStrings([point.need, point.want, point.savings, point.unclassified]);
}

function roundUpAxisCeilingPaise(maxPaise: bigint): bigint {
  if (maxPaise <= 0n) {
    return 100000n;
  }
  const step = 100000n;
  return ((maxPaise + step - 1n) / step) * step;
}

function formatEntryHeadlineAmount(entry: EntryItem): { text: string; toneClass: string } {
  const positivePostings = entry.postings.filter((p) => !isNegativeMoney(p.amount) && !isZeroMoney(p.amount));
  const total = positivePostings.length > 0
    ? sumMoneyStrings(positivePostings.map((p) => p.amount))
    : "0.00";

  if (entry.kind === "income" || entry.kind === "refund") {
    return { text: `+${formatInr(total)}`, toneClass: "text-positive" };
  }
  if (entry.kind === "spend") {
    return { text: `-${formatInr(total)}`, toneClass: "text-foreground" };
  }
  if (entry.kind === "unclassified") {
    return { text: formatInr(total), toneClass: "text-warning" };
  }
  return { text: formatInr(total), toneClass: "text-secondary-foreground" };
}

function formatShortMonth(yearMonth: string): string {
  const parts = yearMonth.split("-");
  if (parts.length !== 2) {
    return yearMonth;
  }
  const monthNames = ["Jan", "Feb", "Mar", "Apr", "May", "Jun", "Jul", "Aug", "Sep", "Oct", "Nov", "Dec"];
  const idx = Number(parts[1]) - 1;
  return monthNames[idx] ? `${monthNames[idx]} ${parts[0].slice(-2)}` : yearMonth;
}

export function DashboardPage() {
  const { selectedMonth } = useSelectedMonth();
  const { openPeriodInReviewLines } = useLedgerFilters();
  const [focusedMonth, setFocusedMonth] = useState<string | null>(null);

  const periodBounds = useMemo(() => getYearMonthBounds([selectedMonth]), [selectedMonth]);
  const trendFrom = useMemo(() => shiftYearMonth(selectedMonth, -5), [selectedMonth]);
  const periodLabel = formatYearMonthLabel(selectedMonth);

  const reviewLinesHref = useMemo(() => {
    if (!periodBounds) {
      return "/review?tab=lines";
    }
    const params = new URLSearchParams({
      tab: "lines",
      from: periodBounds.from,
      to: periodBounds.to,
    });
    return `/review?${params.toString()}`;
  }, [periodBounds]);

  const spendingQuery = useQuery({
    queryKey: ["spending", "monthly", selectedMonth],
    queryFn: () => fetchMonthlySpending(selectedMonth),
    retry: false,
  });

  const trendQuery = useQuery({
    queryKey: ["spending", "trend", trendFrom, selectedMonth],
    queryFn: () => fetchSpendingTrend(trendFrom, selectedMonth),
    retry: false,
  });

  const accountsQuery = useQuery({
    queryKey: ["accounts", "active"],
    queryFn: () => fetchAccounts(false),
    retry: false,
  });

  const transfersQuery = useQuery({
    queryKey: ["transfers", "suggested"],
    queryFn: () => fetchTransfers("suggested"),
    retry: false,
  });

  const extractionReviewsQuery = useQuery({
    queryKey: ["extraction-reviews", "open"],
    queryFn: () => fetchExtractionReviews("open"),
    retry: false,
  });

  const monthsQuery = useQuery({
    queryKey: ["months"],
    queryFn: fetchMonths,
    retry: false,
  });

  const recentEntriesQuery = useQuery({
    queryKey: ["entries", "recent", selectedMonth],
    queryFn: () =>
      fetchEntries({
        from: periodBounds?.from,
        to: periodBounds?.to,
        limit: 6,
      }),
    retry: false,
  });

  const spending = spendingQuery.data;
  const trend = trendQuery.data ?? [];
  const activeAccounts = accountsQuery.data ?? [];
  const pendingTransfersCount = transfersQuery.data?.length ?? 0;
  const openExtractionCount = extractionReviewsQuery.data?.length ?? 0;
  const recentEntries = recentEntriesQuery.data?.items ?? [];

  const currentMonthState = useMemo(
    () => monthsQuery.data?.find((m) => m.yearMonth === selectedMonth) ?? null,
    [monthsQuery.data, selectedMonth],
  );

  const openLoanAccounts = useMemo(
    () =>
      activeAccounts.filter(
        (account) => account.kind === "money_lent" && !isZeroMoney(account.balance),
      ),
    [activeAccounts],
  );

  const totalOpenLoans = useMemo(
    () =>
      openLoanAccounts.length > 0
        ? sumMoneyStrings(openLoanAccounts.map((a) => a.balance))
        : "0.00",
    [openLoanAccounts],
  );

  const netCashflow = useMemo(() => {
    if (!spending) {
      return "0.00";
    }
    return subtractMoneyStrings(spending.incomeBase, spending.total);
  }, [spending]);

  const trendCeilingPaise = useMemo(() => {
    let maxPaise = 0n;
    for (const point of trend) {
      const total = parsePaise(pointTotalString(point));
      if (total > maxPaise) {
        maxPaise = total;
      }
    }
    return roundUpAxisCeilingPaise(maxPaise);
  }, [trend]);

  const trendCeilingString = useMemo(() => formatPaise(trendCeilingPaise), [trendCeilingPaise]);
  const innerWidth = TREND_SVG_WIDTH - TREND_MARGIN.left - TREND_MARGIN.right;
  const innerHeight = TREND_SVG_HEIGHT - TREND_MARGIN.top - TREND_MARGIN.bottom;

  const xScale = useMemo(
    () =>
      scaleBand<string>({
        domain: trend.map((d) => d.month),
        range: [0, innerWidth],
        padding: 0.34,
      }),
    [trend, innerWidth],
  );

  const yScale = useMemo(
    () =>
      scaleLinear<number>({
        domain: [0, 100],
        range: [innerHeight, 0],
      }),
    [innerHeight],
  );

  const activeTrendPoint = useMemo(() => {
    if (focusedMonth) {
      return trend.find((point) => point.month === focusedMonth) ?? null;
    }
    return trend.find((point) => point.month === selectedMonth) ?? trend[trend.length - 1] ?? null;
  }, [focusedMonth, trend, selectedMonth]);

  const reviewItemsCount =
    (spending?.unlabelled.count ?? 0)
    + pendingTransfersCount
    + openExtractionCount
    + (currentMonthState && currentMonthState.state !== "closed" ? 1 : 0);

  function handleOpenUnlabelledLines() {
    if (periodBounds) {
      openPeriodInReviewLines(periodBounds.from, periodBounds.to);
    }
  }

  return (
    <div className="tt-reveal flex flex-col gap-6">
      <header className="flex flex-wrap items-end justify-between gap-4">
        <div>
          <h1 className="text-title font-medium text-foreground">Dashboard</h1>
          <p className="mt-1 text-sm text-secondary-foreground">
            {periodLabel} cashflow position and review status
          </p>
        </div>

        <div className="flex flex-wrap items-center gap-2">
          {spending ? (
            <>
              <StatusBadge
                tone={spending.isPartial ? "warn" : "ok"}
                label={spending.isPartial ? "Partial month" : "Full month covered"}
              />
              <span className="rounded-md border border-border bg-card px-3 py-1 text-xs text-secondary-foreground tabular-nums">
                As of {spending.asOf ? formatDateOnly(spending.asOf) : "missing statements"}
              </span>
              <Link
                to={reviewLinesHref}
                onClick={handleOpenUnlabelledLines}
                className="tt-transition-action rounded-md border border-warning bg-warning-soft px-3 py-1 text-xs font-medium text-warning tabular-nums hover:bg-card focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-primary/30"
              >
                Unlabelled {formatInr(spending.unlabelled.amount)} (
                {formatSharePercent(spending.unlabelled.share)})
              </Link>
            </>
          ) : null}
        </div>
      </header>

      {spendingQuery.isLoading ? (
        <LoadingState label="Loading dashboard figures..." />
      ) : spendingQuery.isError ? (
        <ErrorState
          message={toDisplayErrorMessage(spendingQuery.error, "Could not load monthly summary.")}
          onRetry={() => void spendingQuery.refetch()}
        />
      ) : spending ? (
        <>
          {/* Headline net cashflow hero (excluding transfers and loans) */}
          <MaskReveal delayIndex={0}>
            <WidgetCard ariaLabel="Cashflow position">
              <div className="flex flex-col justify-between gap-6 lg:flex-row lg:items-end">
                <div className="min-w-0">
                  <div className="flex flex-wrap items-center gap-2">
                    <p className="text-sm font-medium text-secondary-foreground">
                      Net cashflow position ({periodLabel})
                    </p>
                    <span className="inline-flex items-center gap-1 rounded-sm bg-surface-raised px-2 py-0.5 text-xs text-muted-foreground">
                      <ShieldCheck className="size-icon-sm shrink-0" strokeWidth={1.5} aria-hidden="true" />
                      Transfers and loans excluded
                    </span>
                  </div>
                  <p
                    className={cn(
                      "mt-2 text-title font-medium tabular-nums",
                      isNegativeMoney(netCashflow) ? "text-destructive" : "text-foreground",
                    )}
                  >
                    {isNegativeMoney(netCashflow)
                      ? `-${formatInr(absMoneyString(netCashflow))}`
                      : formatInr(netCashflow)}
                  </p>
                  <p className="mt-1 text-xs text-muted-foreground tabular-nums">
                    Income minus spending · As of {spending.asOf ? formatDateOnly(spending.asOf) : "uncovered"} · Cash share {formatSharePercent(spending.cashShare)}
                  </p>
                </div>

                <div className="grid grid-cols-2 gap-6 border-t border-border pt-4 sm:grid-cols-4 lg:border-t-0 lg:border-l lg:pt-0 lg:pl-6">
                  <div>
                    <p className="inline-flex items-center gap-1 text-xs text-muted-foreground">
                      <ArrowUpRight className="size-icon-sm text-positive" strokeWidth={1.5} aria-hidden="true" />
                      <span>Income</span>
                    </p>
                    <p className="mt-1 text-base font-medium text-positive tabular-nums">
                      {formatInr(spending.incomeBase)}
                    </p>
                  </div>
                  <div>
                    <p className="inline-flex items-center gap-1 text-xs text-muted-foreground">
                      <ArrowDownRight className="size-icon-sm text-secondary-foreground" strokeWidth={1.5} aria-hidden="true" />
                      <span>Spending</span>
                    </p>
                    <p className="mt-1 text-base font-medium text-foreground tabular-nums">
                      {formatInr(spending.total)}
                    </p>
                  </div>
                  <div>
                    <p className="text-xs text-muted-foreground">Savings</p>
                    <p className="mt-1 text-base font-medium text-foreground tabular-nums">
                      {formatInr(spending.byBucket.savings)}
                    </p>
                  </div>
                  <div>
                    <p className="text-xs text-muted-foreground">Open loans</p>
                    <p className="mt-1 text-base font-medium text-secondary-foreground tabular-nums">
                      {formatInr(totalOpenLoans)}
                    </p>
                  </div>
                </div>
              </div>
            </WidgetCard>
          </MaskReveal>

          {/* Primary 2/3 chart + 1/3 action rail */}
          <div className="grid grid-cols-1 gap-4 lg:grid-cols-12">
            <div className="lg:col-span-8">
              <MaskReveal delayIndex={1}>
                <WidgetCard
                  title="6-month spending trend"
                  subtitle={`${trendFrom} to ${selectedMonth} · Dashed outline marks partial months`}
                  action={
                    <Link
                      to="/spending"
                      className="tt-transition-action inline-flex items-center gap-1 rounded-md px-2 py-1 text-xs font-medium text-primary hover:bg-primary-soft focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-primary/30"
                    >
                      <span>Full breakdown</span>
                      <ArrowRight className="size-icon-sm" strokeWidth={1.5} aria-hidden="true" />
                    </Link>
                  }
                >
                  {trendQuery.isLoading ? (
                    <p className="text-sm text-muted-foreground">Loading spending trend...</p>
                  ) : trend.length === 0 ? (
                    <EmptyState
                      title="No trend data yet"
                      description="Import a bank or card statement to chart your spending over time."
                      illustration={<MascotIllustration size="sm" />}
                      action={
                        <Link
                          to="/import"
                          className="inline-flex h-8 items-center rounded-md bg-primary px-3 text-xs font-medium text-primary-foreground hover:bg-primary-hover"
                        >
                          Import statement
                        </Link>
                      }
                    />
                  ) : (
                    <div className="flex flex-col gap-4">
                      {/* Legend & active month readout */}
                      <div className="flex flex-wrap items-center justify-between gap-3 rounded-md bg-surface-raised px-3 py-2 text-xs">
                        <div className="flex flex-wrap items-center gap-3 text-secondary-foreground">
                          {SERIES_META.map((series) => (
                            <span key={series.key} className="inline-flex items-center gap-1.5">
                              <svg width="10" height="10" aria-hidden="true">
                                <rect width="10" height="10" rx="2" fill={series.colorToken} />
                              </svg>
                              <span>{series.label}</span>
                            </span>
                          ))}
                        </div>
                        {activeTrendPoint ? (
                          <div className="flex flex-wrap items-center gap-2 text-foreground tabular-nums">
                            <span className="font-medium">{formatYearMonthLabel(activeTrendPoint.month)}</span>
                            <span className="text-muted-foreground">·</span>
                            <span>Need {formatInr(activeTrendPoint.need, { decimals: false })}</span>
                            <span>Want {formatInr(activeTrendPoint.want, { decimals: false })}</span>
                            <span>Savings {formatInr(activeTrendPoint.savings, { decimals: false })}</span>
                            {!isZeroMoney(activeTrendPoint.unclassified) ? (
                              <span className="text-warning">
                                Unclassified {formatInr(activeTrendPoint.unclassified, { decimals: false })}
                              </span>
                            ) : null}
                          </div>
                        ) : null}
                      </div>

                      <svg
                        viewBox={`0 0 ${TREND_SVG_WIDTH} ${TREND_SVG_HEIGHT}`}
                        className="w-full"
                        role="img"
                        aria-label="Six month spending trend chart"
                        onMouseLeave={() => setFocusedMonth(null)}
                      >
                        <Group left={TREND_MARGIN.left} top={TREND_MARGIN.top}>
                          <GridRows
                            scale={yScale}
                            width={innerWidth}
                            tickValues={[0, 25, 50, 75, 100]}
                            stroke="var(--border)"
                          />

                          {trend.map((point, index) => {
                            const barX = xScale(point.month) ?? 0;
                            const barWidth = xScale.bandwidth();
                            let stackedPct = 0;
                            const isActive = activeTrendPoint?.month === point.month;
                            const isDimmed = focusedMonth !== null && focusedMonth !== point.month;

                            const segments = SERIES_META.map((series) => {
                              const pct = moneyToChartPercent(point[series.key], trendCeilingString);
                              const yBottom = yScale(stackedPct);
                              const yTop = yScale(stackedPct + pct);
                              stackedPct += pct;
                              return {
                                ...series,
                                y: yTop,
                                height: Math.max(0, yBottom - yTop),
                              };
                            });

                            const totalTopY = yScale(stackedPct);
                            const totalHeight = Math.max(0, innerHeight - totalTopY);

                            return (
                              <Group
                                key={point.month}
                                role="button"
                                tabIndex={0}
                                aria-label={`${formatYearMonthLabel(point.month)}: Need ${formatInr(point.need)}, Want ${formatInr(point.want)}, Savings ${formatInr(point.savings)}, Unclassified ${formatInr(point.unclassified)}${point.isPartial ? ", partial month" : ""}`}
                                className={cn(
                                  "tt-transition-action cursor-pointer outline-none",
                                  isDimmed && "tt-focus-dim",
                                )}
                                onMouseEnter={() => setFocusedMonth(point.month)}
                                onFocus={() => setFocusedMonth(point.month)}
                                onBlur={() => setFocusedMonth(null)}
                                onKeyDown={(event) => {
                                  if (event.key === "ArrowRight" && index < trend.length - 1) {
                                    setFocusedMonth(trend[index + 1].month);
                                  } else if (event.key === "ArrowLeft" && index > 0) {
                                    setFocusedMonth(trend[index - 1].month);
                                  }
                                }}
                              >
                                <rect
                                  x={barX - 4}
                                  y={0}
                                  width={barWidth + 8}
                                  height={innerHeight}
                                  fill="transparent"
                                />
                                {segments.map((seg) =>
                                  seg.height > 0 ? (
                                    <Bar
                                      key={seg.key}
                                      x={barX}
                                      y={seg.y}
                                      width={barWidth}
                                      height={seg.height}
                                      fill={seg.colorToken}
                                    />
                                  ) : null,
                                )}
                                {point.isPartial && totalHeight > 0 ? (
                                  <rect
                                    x={barX}
                                    y={totalTopY}
                                    width={barWidth}
                                    height={totalHeight}
                                    fill="none"
                                    stroke="var(--warning)"
                                    strokeWidth={2}
                                    strokeDasharray="4 2"
                                  />
                                ) : null}
                                {isActive ? (
                                  <rect
                                    x={barX - 2}
                                    y={innerHeight - 2}
                                    width={barWidth + 4}
                                    height={2}
                                    fill="var(--primary)"
                                  />
                                ) : null}
                              </Group>
                            );
                          })}

                          <AxisLeft
                            scale={yScale}
                            tickValues={[0, 25, 50, 75, 100]}
                            stroke="var(--border)"
                            tickStroke="var(--border)"
                            tickFormat={(value) => {
                              const pct = BigInt(Math.round(Number(value)));
                              const tickPaise = (trendCeilingPaise * pct) / 100n;
                              return formatInr(formatPaise(tickPaise), { decimals: false });
                            }}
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
                            tickFormat={(value) => formatShortMonth(String(value))}
                            tickLabelProps={() => ({
                              fill: "var(--muted-foreground)",
                              fontSize: 11,
                              textAnchor: "middle",
                            })}
                          />
                        </Group>
                      </svg>

                      <DataTable ariaLabel="Six month spending trend table">
                        <DataTableHead>
                          <tr>
                            <DataTableHeaderCell>Month</DataTableHeaderCell>
                            <DataTableHeaderCell>Coverage</DataTableHeaderCell>
                            <DataTableHeaderCell align="right">Need</DataTableHeaderCell>
                            <DataTableHeaderCell align="right">Want</DataTableHeaderCell>
                            <DataTableHeaderCell align="right">Savings</DataTableHeaderCell>
                            <DataTableHeaderCell align="right">Unclassified</DataTableHeaderCell>
                          </tr>
                        </DataTableHead>
                        <DataTableBody>
                          {trend.map((pt) => (
                            <DataTableRow
                              key={pt.month}
                              dense
                              selected={pt.month === activeTrendPoint?.month}
                              dimmed={focusedMonth !== null && focusedMonth !== pt.month}
                            >
                              <DataTableCell className="font-medium text-foreground tabular-nums">
                                {pt.month}
                              </DataTableCell>
                              <DataTableCell className="text-secondary-foreground">
                                {pt.isPartial ? "Partial" : "Complete"}
                              </DataTableCell>
                              <DataTableCell numeric>{formatInr(pt.need)}</DataTableCell>
                              <DataTableCell numeric>{formatInr(pt.want)}</DataTableCell>
                              <DataTableCell numeric>{formatInr(pt.savings)}</DataTableCell>
                              <DataTableCell numeric className="text-warning">
                                {formatInr(pt.unclassified)}
                              </DataTableCell>
                            </DataTableRow>
                          ))}
                        </DataTableBody>
                      </DataTable>
                    </div>
                  )}
                </WidgetCard>
              </MaskReveal>
            </div>

            {/* Right rail (~1/3 width) */}
            <div className="flex flex-col gap-4 lg:col-span-4">
              <WidgetCard
                title="Review queue"
                subtitle={periodLabel}
                status={
                  reviewItemsCount === 0 ? (
                    <StatusBadge tone="ok" label="Clear" />
                  ) : (
                    <StatusBadge tone="warn" label={`${reviewItemsCount} open`} />
                  )
                }
                noPadding={reviewItemsCount > 0}
              >
                {reviewItemsCount === 0 ? (
                  <div className="flex items-center gap-4">
                    <MascotIllustration size="sm" />
                    <div className="min-w-0">
                      <p className="text-sm font-medium text-foreground">All caught up</p>
                      <p className="mt-1 text-xs text-secondary-foreground">
                        No unlabelled outflows, pending transfers, or open reviews for {periodLabel}.
                      </p>
                    </div>
                  </div>
                ) : (
                  <ul className="divide-y divide-border">
                    {spending.unlabelled.count > 0 ? (
                      <li>
                        <Link
                          to={reviewLinesHref}
                          onClick={handleOpenUnlabelledLines}
                          className="tt-transition-action flex min-h-table-row items-center justify-between gap-3 px-5 py-3 hover:bg-surface-raised focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-inset focus-visible:ring-primary/30"
                        >
                          <div className="flex min-w-0 items-center gap-2">
                            <Inbox className="size-icon-sm shrink-0 text-warning" strokeWidth={1.5} aria-hidden="true" />
                            <div className="min-w-0">
                              <p className="truncate text-sm font-medium text-foreground">
                                Unlabelled outflows
                              </p>
                              <p className="text-xs text-muted-foreground tabular-nums">
                                {spending.unlabelled.count} row{spending.unlabelled.count === 1 ? "" : "s"} · {formatInr(spending.unlabelled.amount)}
                              </p>
                            </div>
                          </div>
                          <ArrowRight className="size-icon-sm shrink-0 text-muted-foreground" strokeWidth={1.5} aria-hidden="true" />
                        </Link>
                      </li>
                    ) : null}

                    {pendingTransfersCount > 0 ? (
                      <li>
                        <Link
                          to="/transfers"
                          className="tt-transition-action flex min-h-table-row items-center justify-between gap-3 px-5 py-3 hover:bg-surface-raised focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-inset focus-visible:ring-primary/30"
                        >
                          <div className="flex min-w-0 items-center gap-2">
                            <GitCompareArrows className="size-icon-sm shrink-0 text-info" strokeWidth={1.5} aria-hidden="true" />
                            <div className="min-w-0">
                              <p className="truncate text-sm font-medium text-foreground">
                                Pending transfers
                              </p>
                              <p className="text-xs text-muted-foreground tabular-nums">
                                {pendingTransfersCount} suggestion{pendingTransfersCount === 1 ? "" : "s"} to confirm
                              </p>
                            </div>
                          </div>
                          <ArrowRight className="size-icon-sm shrink-0 text-muted-foreground" strokeWidth={1.5} aria-hidden="true" />
                        </Link>
                      </li>
                    ) : null}

                    {openExtractionCount > 0 ? (
                      <li>
                        <Link
                          to="/import"
                          className="tt-transition-action flex min-h-table-row items-center justify-between gap-3 px-5 py-3 hover:bg-surface-raised focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-inset focus-visible:ring-primary/30"
                        >
                          <div className="flex min-w-0 items-center gap-2">
                            <FileWarning className="size-icon-sm shrink-0 text-warning" strokeWidth={1.5} aria-hidden="true" />
                            <div className="min-w-0">
                              <p className="truncate text-sm font-medium text-foreground">
                                Extraction reviews
                              </p>
                              <p className="text-xs text-muted-foreground tabular-nums">
                                {openExtractionCount} document{openExtractionCount === 1 ? "" : "s"} need a check
                              </p>
                            </div>
                          </div>
                          <ArrowRight className="size-icon-sm shrink-0 text-muted-foreground" strokeWidth={1.5} aria-hidden="true" />
                        </Link>
                      </li>
                    ) : null}

                    {currentMonthState && currentMonthState.state !== "closed" ? (
                      <li>
                        <Link
                          to="/months"
                          className="tt-transition-action flex min-h-table-row items-center justify-between gap-3 px-5 py-3 hover:bg-surface-raised focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-inset focus-visible:ring-primary/30"
                        >
                          <div className="flex min-w-0 items-center gap-2">
                            <CheckCircle2 className="size-icon-sm shrink-0 text-muted-foreground" strokeWidth={1.5} aria-hidden="true" />
                            <div className="min-w-0">
                              <p className="truncate text-sm font-medium text-foreground">
                                {currentMonthState.state === "changed_after_close"
                                  ? "Month changed after close"
                                  : "Month open"}
                              </p>
                              <p className="text-xs text-muted-foreground">
                                Check coverage checklist
                              </p>
                            </div>
                          </div>
                          <ArrowRight className="size-icon-sm shrink-0 text-muted-foreground" strokeWidth={1.5} aria-hidden="true" />
                        </Link>
                      </li>
                    ) : null}
                  </ul>
                )}
              </WidgetCard>

              <WidgetCard
                title="Open loans"
                subtitle="Excluded from spending and income"
                action={
                  <Link
                    to="/loans"
                    className="tt-transition-action inline-flex items-center gap-1 rounded-md px-2 py-1 text-xs font-medium text-primary hover:bg-primary-soft focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-primary/30"
                  >
                    <span>Manage</span>
                    <ArrowRight className="size-icon-sm" strokeWidth={1.5} aria-hidden="true" />
                  </Link>
                }
                noPadding={openLoanAccounts.length > 0}
              >
                {openLoanAccounts.length === 0 ? (
                  <p className="text-sm text-muted-foreground">No unsettled personal loan balances.</p>
                ) : (
                  <div>
                    <ul className="divide-y divide-border">
                      {openLoanAccounts.slice(0, 5).map((account) => (
                        <li key={account.id}>
                          <Link
                            to="/loans"
                            className="tt-transition-action flex min-h-table-row-dense items-center justify-between gap-3 px-5 py-2.5 hover:bg-surface-raised"
                          >
                            <div className="min-w-0">
                              <p className="truncate text-sm font-medium text-foreground">
                                {account.name}
                              </p>
                              <p className="text-xs text-muted-foreground">
                                {account.loanGroup ?? "Ungrouped"}
                              </p>
                            </div>
                            <span className="shrink-0 text-sm font-medium text-foreground tabular-nums">
                              {formatInr(account.balance)}
                            </span>
                          </Link>
                        </li>
                      ))}
                    </ul>
                    <div className="flex items-center justify-between border-t border-border bg-surface-raised px-5 py-3 text-xs">
                      <span className="font-medium text-secondary-foreground">Total outstanding</span>
                      <span className="font-medium text-foreground tabular-nums">
                        {formatInr(totalOpenLoans)}
                      </span>
                    </div>
                  </div>
                )}
              </WidgetCard>
            </div>
          </div>

          {/* Recent ledger entries */}
          <WidgetCard
            title="Recent ledger entries"
            subtitle={`Latest entries in ${periodLabel}`}
            action={
              <Link
                to="/ledger"
                className="tt-transition-action inline-flex items-center gap-1 rounded-md px-2 py-1 text-xs font-medium text-primary hover:bg-primary-soft focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-primary/30"
              >
                <span>Full ledger</span>
                <ArrowRight className="size-icon-sm" strokeWidth={1.5} aria-hidden="true" />
              </Link>
            }
            noPadding={recentEntries.length > 0}
          >
            {recentEntriesQuery.isLoading ? (
              <p className="text-sm text-muted-foreground">Loading recent entries...</p>
            ) : recentEntries.length === 0 ? (
              <p className="text-sm text-muted-foreground">
                No ledger entries recorded in {periodLabel}.
              </p>
            ) : (
              <DataTable ariaLabel="Recent ledger entries">
                <DataTableHead>
                  <tr>
                    <DataTableHeaderCell className="pl-5">Date</DataTableHeaderCell>
                    <DataTableHeaderCell>Description</DataTableHeaderCell>
                    <DataTableHeaderCell>Kind</DataTableHeaderCell>
                    <DataTableHeaderCell>Source</DataTableHeaderCell>
                    <DataTableHeaderCell align="right" className="pr-5">
                      Amount
                    </DataTableHeaderCell>
                  </tr>
                </DataTableHead>
                <DataTableBody>
                  {recentEntries.map((entry) => {
                    const amount = formatEntryHeadlineAmount(entry);
                    return (
                      <DataTableRow key={entry.id} dense interactive>
                        <DataTableCell className="pl-5 whitespace-nowrap text-xs text-muted-foreground tabular-nums">
                          {formatDateOnly(entry.entryDate)}
                        </DataTableCell>
                        <DataTableCell className="truncate font-medium text-foreground">
                          {entry.description}
                        </DataTableCell>
                        <DataTableCell>
                          <span className="rounded-sm bg-surface-raised px-2 py-0.5 text-xs text-secondary-foreground">
                            {ENTRY_KIND_LABELS[entry.kind] ?? entry.kind}
                          </span>
                        </DataTableCell>
                        <DataTableCell className="text-xs text-muted-foreground tabular-nums">
                          {entry.source
                            ? `Line #${entry.source.accountId}`
                            : entry.origin === "manual"
                              ? "Manual"
                              : `Entry #${entry.id}`}
                        </DataTableCell>
                        <DataTableCell numeric className={cn("pr-5 font-medium", amount.toneClass)}>
                          {amount.text}
                        </DataTableCell>
                      </DataTableRow>
                    );
                  })}
                </DataTableBody>
              </DataTable>
            )}
          </WidgetCard>
        </>
      ) : null}
    </div>
  );
}
