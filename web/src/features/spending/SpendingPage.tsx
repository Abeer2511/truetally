import { useMemo } from "react";
import { useQuery } from "@tanstack/react-query";
import { AxisBottom, AxisLeft } from "@visx/axis";
import { GridRows } from "@visx/grid";
import { Group } from "@visx/group";
import { scaleBand, scaleLinear } from "@visx/scale";
import { Bar } from "@visx/shape";
import { Link } from "react-router";
import { useLedgerFilters } from "@/app/LedgerFilterContext";
import { useSelectedMonth } from "@/app/MonthContext";
import { MonthYearPicker } from "@/app/MonthYearPicker";
import { useInsideShell } from "@/app/ShellContext";
import {
  fetchAggregateSpending,
  fetchMonthlySpending,
  fetchSpendingTrend,
  type SpendingTrendPoint,
} from "@/api/client";
import { formatDateOnly, formatYearMonthLabel, getYearMonthBounds, shiftYearMonth } from "@/lib/dates";
import { toDisplayErrorMessage } from "@/lib/errors";
import {
  formatInr,
  formatPaise,
  formatSharePercent,
  moneyToChartPercent,
  parsePaise,
  sumMoneyStrings,
} from "@/lib/money";
import { cn } from "@/lib/utils";
import { StatusBadge } from "@/ui/status-badge";

const TREND_SVG_WIDTH = 720;
const TREND_SVG_HEIGHT = 240;
const TREND_MARGIN = { top: 16, right: 16, bottom: 32, left: 72 };
const MONTHLY_BAR_WIDTH = 600;
const MONTHLY_BAR_HEIGHT = 36;

const SERIES_META = [
  { key: "need", label: "Need", colorToken: "var(--chart-need)" },
  { key: "want", label: "Want", colorToken: "var(--chart-want)" },
  { key: "savings", label: "Savings", colorToken: "var(--chart-savings)" },
  { key: "unclassified", label: "Unclassified", colorToken: "var(--chart-unclassified)" },
] as const;

function pointTotalString(point: SpendingTrendPoint): string {
  return sumMoneyStrings([point.need, point.want, point.savings, point.unclassified]);
}

function roundUpAxisCeilingPaise(maxPaise: bigint): bigint {
  if (maxPaise <= 0n) {
    return 100000n; // ₹1,000.00 default scale when empty
  }

  const step = 100000n; // ₹1,000.00 increments
  return ((maxPaise + step - 1n) / step) * step;
}

export function SpendingPage() {
  const insideShell = useInsideShell();
  const { selectedMonth, selectedMonths, setSelectedMonths } = useSelectedMonth();
  const { openPeriodInReviewLines } = useLedgerFilters();
  const isMultiMonth = selectedMonths.length > 1;
  const periodBounds = useMemo(() => getYearMonthBounds(selectedMonths), [selectedMonths]);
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

  function handleOpenUnlabelledLines() {
    if (periodBounds) {
      openPeriodInReviewLines(periodBounds.from, periodBounds.to);
    }
  }
  const earliestSelectedMonth = selectedMonths[0] ?? selectedMonth;
  const trendFrom = useMemo(() => {
    const trailingSixStart = shiftYearMonth(selectedMonth, -5);
    return earliestSelectedMonth < trailingSixStart ? earliestSelectedMonth : trailingSixStart;
  }, [earliestSelectedMonth, selectedMonth]);

  const singleSpendingQuery = useQuery({
    queryKey: ["spending", "monthly", selectedMonth],
    queryFn: () => fetchMonthlySpending(selectedMonth),
    enabled: !isMultiMonth,
    retry: false,
  });

  const aggregateSpendingQuery = useQuery({
    queryKey: ["spending", "aggregate", selectedMonths],
    queryFn: () => fetchAggregateSpending(selectedMonths),
    enabled: isMultiMonth,
    retry: false,
  });

  const trendQuery = useQuery({
    queryKey: ["spending", "trend", trendFrom, selectedMonth],
    queryFn: () => fetchSpendingTrend(trendFrom, selectedMonth),
    retry: false,
  });

  const spendingQuery = isMultiMonth ? aggregateSpendingQuery : singleSpendingQuery;
  const spending = isMultiMonth ? aggregateSpendingQuery.data : singleSpendingQuery.data;
  const trend = trendQuery.data ?? [];

  const periodLabel = useMemo(() => {
    if (selectedMonths.length === 1) {
      return formatYearMonthLabel(selectedMonths[0]);
    }
    if (selectedMonths.length === 2) {
      return `${formatYearMonthLabel(selectedMonths[0])} & ${formatYearMonthLabel(selectedMonths[1])}`;
    }
    return `${formatYearMonthLabel(selectedMonths[0])} – ${formatYearMonthLabel(selectedMonths[selectedMonths.length - 1])} (${selectedMonths.length} months)`;
  }, [selectedMonths]);

  const monthlyAllocatedTotal = useMemo(() => {
    if (!spending) {
      return "0.00";
    }
    return sumMoneyStrings([
      spending.byBucket.need,
      spending.byBucket.want,
      spending.byBucket.savings,
      spending.byBucket.unclassified,
    ]);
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

  const trendCeilingString = useMemo(
    () => formatPaise(trendCeilingPaise),
    [trendCeilingPaise],
  );

  const innerWidth = TREND_SVG_WIDTH - TREND_MARGIN.left - TREND_MARGIN.right;
  const innerHeight = TREND_SVG_HEIGHT - TREND_MARGIN.top - TREND_MARGIN.bottom;

  const xScale = useMemo(
    () =>
      scaleBand<string>({
        domain: trend.map((d) => d.month),
        range: [0, innerWidth],
        padding: 0.3,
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

  const monthlyBarScale = useMemo(
    () =>
      scaleLinear<number>({
        domain: [0, 100],
        range: [0, MONTHLY_BAR_WIDTH],
      }),
    [],
  );

  const monthlySegments = useMemo(() => {
    if (!spending || parsePaise(monthlyAllocatedTotal) <= 0n) {
      return [];
    }

    let cursorPct = 0;
    return SERIES_META.map((series) => {
      const rawAmount = spending.byBucket[series.key];
      const pct = moneyToChartPercent(rawAmount, monthlyAllocatedTotal);
      const x = monthlyBarScale(cursorPct);
      const width = monthlyBarScale(pct);
      cursorPct += pct;
      return {
        ...series,
        amount: rawAmount,
        x,
        width,
      };
    });
  }, [spending, monthlyAllocatedTotal, monthlyBarScale]);

  return (
    <div className="tt-reveal flex flex-col gap-6">
      <header className="flex flex-wrap items-start justify-between gap-4">
        <div>
          <h1 className="text-title font-medium text-foreground">Spending</h1>
          <p className="mt-1 text-sm text-secondary-foreground">
            {periodLabel} · Need, want, savings, and unclassified breakdown.
          </p>
        </div>

        <div className="flex flex-wrap items-center gap-2">
          <MonthYearPicker
            mode="multi"
            values={selectedMonths}
            onChangeMany={setSelectedMonths}
            ariaLabel={insideShell ? "Compare months" : "Selected month"}
          />
          {spending ? (
            <>
              <StatusBadge
                tone={spending.isPartial ? "warn" : "ok"}
                label={
                  spending.isPartial
                    ? isMultiMonth
                      ? "Partial period"
                      : "Partial month"
                    : isMultiMonth
                      ? "Full period covered"
                      : "Full month covered"
                }
              />
              <span className="rounded-md border border-border bg-card px-3 py-1 text-xs text-secondary-foreground tabular-nums">
                {spending.asOf
                  ? `As of ${formatDateOnly(spending.asOf)}`
                  : spending.total !== "0.00" || spending.incomeBase !== "0.00"
                    ? "Calculated from ledger"
                    : "No statements imported"}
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
        <section className="rounded-lg border border-border bg-card p-5">
          <p className="text-sm text-muted-foreground">Loading monthly spending...</p>
        </section>
      ) : spendingQuery.isError ? (
        <section className="rounded-lg border border-destructive bg-destructive-soft p-5 text-sm text-destructive" role="alert">
          {toDisplayErrorMessage(spendingQuery.error, "Could not load monthly spending.")}
        </section>
      ) : spending ? (
        <>
          <section className="grid grid-cols-1 gap-4 sm:grid-cols-2 lg:grid-cols-5">
            <article className="tt-glass-card rounded-xl border border-border p-4">
              <p className="text-xs text-muted-foreground">Total spend</p>
              <p className="mt-1 text-figure font-medium text-foreground tabular-nums">
                {formatInr(spending.total)}
              </p>
              <p className="mt-1 text-xs text-muted-foreground tabular-nums">
                {spending.asOf
                  ? `As of ${formatDateOnly(spending.asOf)}`
                  : spending.total !== "0.00" || spending.incomeBase !== "0.00"
                    ? "Calculated from ledger"
                    : "No statements imported"}
              </p>
            </article>

            <article className="tt-glass-card rounded-xl border border-border p-4">
              <p className="text-xs text-muted-foreground">Income base</p>
              <p className="mt-1 text-figure font-medium text-positive tabular-nums">
                {formatInr(spending.incomeBase)}
              </p>
              <p className="mt-1 text-xs text-muted-foreground">
                {"monthState" in spending ? `State: ${spending.monthState}` : `${spending.months.length} months combined`}
              </p>
            </article>

            <article className="tt-glass-card rounded-xl border border-border p-4">
              <p className="text-xs text-muted-foreground">Need · Want</p>
              <p className="mt-1 text-base font-medium text-foreground tabular-nums">
                {formatInr(spending.byBucket.need)} · {formatInr(spending.byBucket.want)}
              </p>
              <p className="mt-1 text-xs text-muted-foreground">
                Classified expense buckets
              </p>
            </article>

            <article className="tt-glass-card rounded-xl border border-border p-4">
              <p className="text-xs text-muted-foreground">Savings &amp; investments</p>
              <p className="mt-1 text-figure font-medium text-foreground tabular-nums">
                {formatInr(spending.byBucket.savings)}
              </p>
              <p className="mt-1 text-xs text-muted-foreground tabular-nums">
                Cash share: {formatSharePercent(spending.cashShare)}
              </p>
            </article>

            <article className="rounded-xl border border-warning bg-warning-soft p-4">
              <p className="text-xs font-medium text-warning">Unlabelled</p>
              <p className="mt-1 text-base font-medium text-warning tabular-nums">
                <span className="sr-only">Unlabelled </span>
                <span>{formatInr(spending.unlabelled.amount)}</span>{" "}
                <span className="whitespace-nowrap">
                  ({formatSharePercent(spending.unlabelled.share)})
                </span>
              </p>
              <p className="mt-1 text-xs text-warning tabular-nums">
                {spending.unlabelled.count} unlabelled outflow(s) ·{" "}
                <Link
                  to={reviewLinesHref}
                  onClick={handleOpenUnlabelledLines}
                  className="whitespace-nowrap underline"
                >
                  Review lines
                </Link>
              </p>
            </article>
          </section>

          <section className="tt-glass-card rounded-xl border border-border p-5">
            <div className="flex flex-wrap items-center justify-between gap-2">
              <h2 className="text-base font-medium text-foreground">
                Bucket distribution ({periodLabel})
              </h2>
              <div className="flex flex-wrap gap-3 text-xs text-secondary-foreground">
                {SERIES_META.map((series) => (
                  <span key={series.key} className="inline-flex items-center gap-1">
                    <svg width="10" height="10" aria-hidden="true">
                      <rect width="10" height="10" rx="2" fill={series.colorToken} />
                    </svg>
                    {series.label}: {formatInr(spending.byBucket[series.key])}
                  </span>
                ))}
              </div>
            </div>

            {monthlySegments.length > 0 ? (
              <div className="mt-4">
                <svg
                  viewBox={`0 0 ${MONTHLY_BAR_WIDTH} ${MONTHLY_BAR_HEIGHT}`}
                  className="w-full overflow-hidden rounded-md"
                  role="img"
                  aria-label="Monthly bucket distribution bar"
                >
                  <rect
                    x={0}
                    y={0}
                    width={MONTHLY_BAR_WIDTH}
                    height={MONTHLY_BAR_HEIGHT}
                    rx={6}
                    fill="var(--surface-raised)"
                  />
                  {monthlySegments.map((seg) =>
                    seg.width > 0 ? (
                      <Bar
                        key={seg.key}
                        x={seg.x}
                        y={0}
                        width={seg.width}
                        height={MONTHLY_BAR_HEIGHT}
                        fill={seg.colorToken}
                      />
                    ) : null,
                  )}
                </svg>
              </div>
            ) : (
              <p className="mt-3 text-sm text-muted-foreground">
                No spending or investment entries posted in {periodLabel}.
                Use the month selector above or{" "}
                <Link to="/import" className="text-primary underline">
                  import a statement
                </Link>
                .
              </p>
            )}

            <div className="mt-4 overflow-x-auto">
              <table className="w-full border-collapse text-left text-sm">
                <thead>
                  <tr className="h-table-row-dense border-b border-border text-xs text-muted-foreground">
                    <th className="pr-4 font-medium">Category</th>
                    <th className="pr-4 font-medium">Bucket</th>
                    <th className="pr-4 text-right font-medium">Postings</th>
                    <th className="text-right font-medium">Amount</th>
                  </tr>
                </thead>
                <tbody className="divide-y divide-border">
                  {spending.byCategory.map((cat) => (
                    <tr key={`${cat.categoryId}-${cat.bucket}`} className="h-table-row-dense">
                      <td className="pr-4 font-medium text-foreground">{cat.name}</td>
                      <td className="pr-4 text-secondary-foreground">{cat.bucket}</td>
                      <td className="pr-4 text-right text-secondary-foreground tabular-nums">
                        {cat.count}
                      </td>
                      <td className="text-right font-medium text-foreground tabular-nums">
                        {formatInr(cat.amount)}
                      </td>
                    </tr>
                  ))}
                  {parsePaise(spending.unlabelled.amount) > 0n ? (
                    <tr className="h-table-row-dense bg-warning-soft">
                      <td className="pl-2 pr-4 font-medium text-warning">Unclassified (Unlabelled)</td>
                      <td className="pr-4 text-warning">unclassified</td>
                      <td className="pr-4 text-right text-warning tabular-nums">
                        {spending.unlabelled.count}
                      </td>
                      <td className="pr-2 text-right font-medium text-warning tabular-nums">
                        {formatInr(spending.unlabelled.amount)}
                      </td>
                    </tr>
                  ) : null}
                </tbody>
              </table>
            </div>
          </section>

          <section className="tt-glass-card rounded-xl border border-border p-5">
            <div className="flex flex-wrap items-center justify-between gap-2">
              <div>
                <h2 className="text-base font-medium text-foreground">
                  {trend.length > 6 ? `${trend.length}-month trend` : "6-month trend"}
                </h2>
                <p className="mt-0.5 text-xs text-muted-foreground">
                  {trendFrom} to {selectedMonth} · Dashed outline indicates a partial month.
                </p>
              </div>
              <span className="text-xs text-muted-foreground tabular-nums">
                Scale ceiling: {formatInr(trendCeilingString, { decimals: false })}
              </span>
            </div>

            {trendQuery.isLoading ? (
              <p className="mt-3 text-sm text-muted-foreground">Loading spending trend...</p>
            ) : trend.length > 0 ? (
              <div className="mt-4 flex flex-col gap-4">
                <svg
                  viewBox={`0 0 ${TREND_SVG_WIDTH} ${TREND_SVG_HEIGHT}`}
                  className="w-full"
                  role="img"
                  aria-label="Six month spending trend chart"
                >
                  <Group left={TREND_MARGIN.left} top={TREND_MARGIN.top}>
                    <GridRows
                      scale={yScale}
                      width={innerWidth}
                      tickValues={[0, 25, 50, 75, 100]}
                      stroke="var(--border)"
                    />

                    {trend.map((point) => {
                      const barX = xScale(point.month) ?? 0;
                      const barWidth = xScale.bandwidth();
                      let stackedPct = 0;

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
                        <Group key={point.month}>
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
                      tickLabelProps={() => ({
                        fill: "var(--muted-foreground)",
                        fontSize: 11,
                        textAnchor: "middle",
                      })}
                    />
                  </Group>
                </svg>

                <div className="overflow-x-auto">
                  <table className="w-full border-collapse text-left text-xs">
                    <thead>
                      <tr className="h-table-row-dense border-b border-border text-muted-foreground">
                        <th className="pr-4 font-medium">Month</th>
                        <th className="pr-4 font-medium">Coverage</th>
                        <th className="pr-4 text-right font-medium">Need</th>
                        <th className="pr-4 text-right font-medium">Want</th>
                        <th className="pr-4 text-right font-medium">Savings</th>
                        <th className="text-right font-medium">Unclassified</th>
                      </tr>
                    </thead>
                    <tbody className="divide-y divide-border">
                      {trend.map((pt) => (
                        <tr
                          key={pt.month}
                          className={cn("h-table-row-dense", pt.month === selectedMonth && "bg-surface-raised")}
                        >
                          <td className="pr-4 font-medium text-foreground tabular-nums">{pt.month}</td>
                          <td className="pr-4 text-secondary-foreground">
                            {pt.isPartial ? "Partial" : "Complete"}
                          </td>
                          <td className="pr-4 text-right tabular-nums">{formatInr(pt.need)}</td>
                          <td className="pr-4 text-right tabular-nums">{formatInr(pt.want)}</td>
                          <td className="pr-4 text-right tabular-nums">{formatInr(pt.savings)}</td>
                          <td className="text-right text-warning tabular-nums">{formatInr(pt.unclassified)}</td>
                        </tr>
                      ))}
                    </tbody>
                  </table>
                </div>
              </div>
            ) : null}
          </section>
        </>
      ) : null}
    </div>
  );
}
