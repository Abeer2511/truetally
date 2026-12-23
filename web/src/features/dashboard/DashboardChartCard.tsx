import { useMemo, useState } from "react";
import { AxisBottom, AxisLeft } from "@visx/axis";
import { GridRows } from "@visx/grid";
import { Group } from "@visx/group";
import { scaleBand, scaleLinear } from "@visx/scale";
import { BarRounded } from "@visx/shape";
import { ArrowRight, Table2 } from "lucide-react";
import { Link } from "react-router";
import type { SpendingTrendPoint } from "@/api/client";
import { formatYearMonthLabel } from "@/lib/dates";
import {
  formatInr,
  formatPaise,
  isZeroMoney,
  moneyToChartPercent,
  parsePaise,
  sumMoneyStrings,
} from "@/lib/money";
import { cn } from "@/lib/utils";
import { Button } from "@/ui/button";
import {
  DataTable,
  DataTableBody,
  DataTableCell,
  DataTableHead,
  DataTableHeaderCell,
  DataTableRow,
} from "@/ui/data-table";
import { DisclosurePanel } from "@/ui/disclosure-panel";
import { MascotIllustration } from "@/ui/mascot";
import { EmptyState } from "@/ui/state-panels";
import { WidgetCard } from "@/ui/widget-card";

type ChartMode = "allocation" | "trend" | "cashflow";

const TREND_SVG_WIDTH = 740;
const TREND_SVG_HEIGHT = 276;
const TREND_MARGIN = { top: 20, right: 20, bottom: 34, left: 68 };

const SERIES_META = [
  { key: "need", label: "Need", colorToken: "var(--primary)" },
  { key: "want", label: "Want", colorToken: "var(--info)" },
  { key: "savings", label: "Savings", colorToken: "var(--positive)" },
  { key: "unclassified", label: "Unclassified", colorToken: "var(--warning)" },
] as const;

function pointTotalString(point: SpendingTrendPoint): string {
  return sumMoneyStrings([point.need, point.want, point.savings, point.unclassified]);
}

function pointSpendString(point: SpendingTrendPoint): string {
  return sumMoneyStrings([point.need, point.want, point.unclassified]);
}

function roundUpAxisCeilingPaise(maxPaise: bigint): bigint {
  if (maxPaise <= 0n) {
    return 100000n;
  }
  const step = 100000n;
  return ((maxPaise + step - 1n) / step) * step;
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

/**
 * Builds a smooth horizontal-tangent cubic Bezier SVG path through dimensionless plot coordinates.
 */
function buildSmoothPath(points: Array<{ x: number; y: number }>): string {
  if (points.length === 0) {
    return "";
  }
  if (points.length === 1) {
    return `M ${points[0].x} ${points[0].y}`;
  }
  let path = `M ${points[0].x} ${points[0].y}`;
  for (let i = 0; i < points.length - 1; i += 1) {
    const p0 = points[i];
    const p1 = points[i + 1];
    const cx = (p0.x + p1.x) / 2;
    path += ` C ${cx} ${p0.y}, ${cx} ${p1.y}, ${p1.x} ${p1.y}`;
  }
  return path;
}

interface DashboardChartCardProps {
  trend: SpendingTrendPoint[];
  trendLoading: boolean;
  trendFrom: string;
  selectedMonth: string;
  onSelectMonth: (yearMonth: string) => void;
}

export function DashboardChartCard({
  trend,
  trendLoading,
  trendFrom,
  selectedMonth,
  onSelectMonth,
}: DashboardChartCardProps) {
  const [mode, setMode] = useState<ChartMode>("allocation");
  const [focusedMonth, setFocusedMonth] = useState<string | null>(null);
  const [showTable, setShowTable] = useState(false);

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

  const averagePct = useMemo(() => {
    if (trend.length === 0 || trendCeilingPaise <= 0n) {
      return 0;
    }
    let sumPaise = 0n;
    for (const point of trend) {
      sumPaise += parsePaise(pointTotalString(point));
    }
    const avgPaise = sumPaise / BigInt(trend.length);
    return moneyToChartPercent(formatPaise(avgPaise), formatPaise(trendCeilingPaise));
  }, [trend, trendCeilingPaise]);

  const averageLabel = useMemo(() => {
    if (trend.length === 0) {
      return "₹0";
    }
    let sumPaise = 0n;
    for (const point of trend) {
      sumPaise += parsePaise(pointTotalString(point));
    }
    return formatInr(formatPaise(sumPaise / BigInt(trend.length)), { decimals: false });
  }, [trend]);

  const trendCeilingString = useMemo(() => formatPaise(trendCeilingPaise), [trendCeilingPaise]);
  const innerWidth = TREND_SVG_WIDTH - TREND_MARGIN.left - TREND_MARGIN.right;
  const innerHeight = TREND_SVG_HEIGHT - TREND_MARGIN.top - TREND_MARGIN.bottom;

  const xScale = useMemo(
    () =>
      scaleBand<string>({
        domain: trend.map((d) => d.month),
        range: [0, innerWidth],
        padding: 0.42,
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

  const trendLines = useMemo(() => {
    const spendPts = trend.map((point) => {
      const x = (xScale(point.month) ?? 0) + xScale.bandwidth() / 2;
      const pct = moneyToChartPercent(pointSpendString(point), trendCeilingString);
      return { month: point.month, x, y: yScale(pct), isPartial: point.isPartial };
    });
    const savingsPts = trend.map((point) => {
      const x = (xScale(point.month) ?? 0) + xScale.bandwidth() / 2;
      const pct = moneyToChartPercent(point.savings, trendCeilingString);
      return { month: point.month, x, y: yScale(pct), isPartial: point.isPartial };
    });

    const spendPath = buildSmoothPath(spendPts);
    const spendAreaPath =
      spendPts.length > 1
        ? `${spendPath} L ${spendPts[spendPts.length - 1].x} ${innerHeight} L ${spendPts[0].x} ${innerHeight} Z`
        : "";
    const savingsPath = buildSmoothPath(savingsPts);

    return { spendPts, savingsPts, spendPath, spendAreaPath, savingsPath };
  }, [trend, xScale, yScale, trendCeilingString, innerHeight]);

  return (
    <WidgetCard
      title="6-month spending studio"
      subtitle={`${trendFrom} to ${selectedMonth} · Click any month to focus · Dashed edge marks partial months`}
      action={
        <div className="flex flex-wrap items-center gap-2">
          <div
            role="tablist"
            aria-label="Chart view"
            className="inline-flex gap-1 rounded-md border border-border bg-surface-raised p-1"
          >
            {(
              [
                { id: "allocation", label: "Allocation" },
                { id: "trend", label: "Trend" },
                { id: "cashflow", label: "Compare" },
              ] as const
            ).map((tab) => (
              <button
                key={tab.id}
                type="button"
                role="tab"
                aria-selected={mode === tab.id}
                onClick={() => setMode(tab.id)}
                className={cn(
                  "tt-transition-action rounded-sm px-3 py-1 text-xs font-medium outline-none focus-visible:ring-2 focus-visible:ring-primary/30",
                  mode === tab.id
                    ? "bg-card text-foreground"
                    : "text-secondary-foreground hover:text-foreground",
                )}
              >
                {tab.label}
              </button>
            ))}
          </div>

          <Button
            type="button"
            variant={showTable ? "secondary" : "ghost"}
            size="xs"
            aria-expanded={showTable}
            onClick={() => setShowTable((prev) => !prev)}
          >
            <Table2 className="size-icon-sm" strokeWidth={1.5} aria-hidden="true" />
            <span>{showTable ? "Hide table" : "Table"}</span>
          </Button>

          <Link
            to="/spending"
            className="tt-transition-action inline-flex items-center gap-1 rounded-md px-2 py-1 text-xs font-medium text-primary hover:bg-primary-soft focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-primary/30"
          >
            <span>Breakdown</span>
            <ArrowRight className="size-icon-sm" strokeWidth={1.5} aria-hidden="true" />
          </Link>
        </div>
      }
    >
      {trendLoading ? (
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
          {/* Precision active-month readout bar */}
          <div className="flex flex-wrap items-center justify-between gap-3 rounded-md border border-border bg-surface-raised px-3 py-2 text-xs">
            <div className="flex flex-wrap items-center gap-3 text-secondary-foreground">
              {mode === "trend" ? (
                <>
                  <span className="inline-flex items-center gap-2">
                    <svg width="12" height="4" aria-hidden="true">
                      <line x1="0" y1="2" x2="12" y2="2" stroke="var(--primary)" strokeWidth="2" strokeLinecap="round" />
                    </svg>
                    <span>Spending outflow</span>
                  </span>
                  <span className="inline-flex items-center gap-2">
                    <svg width="12" height="4" aria-hidden="true">
                      <line x1="0" y1="2" x2="12" y2="2" stroke="var(--positive)" strokeWidth="2" strokeLinecap="round" />
                    </svg>
                    <span>Savings</span>
                  </span>
                </>
              ) : (
                SERIES_META.map((series) => (
                  <span key={series.key} className="inline-flex items-center gap-2">
                    <svg width="8" height="8" aria-hidden="true">
                      <circle cx="4" cy="4" r="4" fill={series.colorToken} />
                    </svg>
                    <span>{series.label}</span>
                  </span>
                ))
              )}
            </div>

            {activeTrendPoint ? (
              <div className="flex flex-wrap items-center gap-2 text-foreground tabular-nums">
                <span className="font-medium">{formatYearMonthLabel(activeTrendPoint.month)}</span>
                <span className="text-muted-foreground">·</span>
                <span>Need {formatInr(activeTrendPoint.need, { decimals: false })}</span>
                <span>Want {formatInr(activeTrendPoint.want, { decimals: false })}</span>
                <span className="text-positive">
                  Savings {formatInr(activeTrendPoint.savings, { decimals: false })}
                </span>
                {!isZeroMoney(activeTrendPoint.unclassified) ? (
                  <span className="text-warning">
                    Unclassified {formatInr(activeTrendPoint.unclassified, { decimals: false })}
                  </span>
                ) : null}
              </div>
            ) : null}
          </div>

          {mode === "cashflow" ? (
            <div className="flex flex-col gap-3">
              {trend.map((point) => {
                const total = pointTotalString(point);
                const isSelected = point.month === selectedMonth;
                const segs = SERIES_META.map((series) => ({
                  ...series,
                  pct: moneyToChartPercent(point[series.key], trendCeilingString),
                }));
                return (
                  <button
                    key={point.month}
                    type="button"
                    onClick={() => onSelectMonth(point.month)}
                    onMouseEnter={() => setFocusedMonth(point.month)}
                    onMouseLeave={() => setFocusedMonth(null)}
                    className={cn(
                      "tt-transition-action flex flex-col gap-2 rounded-lg border px-4 py-3 text-left outline-none focus-visible:ring-2 focus-visible:ring-primary/30",
                      isSelected
                        ? "border-primary bg-primary-soft"
                        : "border-border bg-card hover:bg-surface-raised",
                    )}
                  >
                    <div className="flex items-center justify-between gap-2 text-xs">
                      <span className="font-medium text-foreground tabular-nums">
                        {formatYearMonthLabel(point.month)}
                        {point.isPartial ? (
                          <span className="ml-2 rounded-sm bg-warning-soft px-2 py-0 font-medium text-warning">
                            Partial
                          </span>
                        ) : null}
                      </span>
                      <span className="font-medium text-foreground tabular-nums">
                        {formatInr(total)}
                      </span>
                    </div>
                    <svg
                      viewBox="0 0 100 3"
                      preserveAspectRatio="none"
                      className="h-bar-track w-full overflow-hidden rounded-sm bg-surface-raised"
                      aria-hidden="true"
                    >
                      {segs.reduce<{ cursor: number; nodes: React.ReactNode[] }>(
                        (acc, seg) => {
                          if (seg.pct > 0) {
                            acc.nodes.push(
                              <rect
                                key={seg.key}
                                x={acc.cursor}
                                y={0}
                                width={Math.max(0.4, seg.pct)}
                                height={3}
                                fill={seg.colorToken}
                              />,
                            );
                            acc.cursor += seg.pct;
                          }
                          return acc;
                        },
                        { cursor: 0, nodes: [] },
                      ).nodes}
                    </svg>
                  </button>
                );
              })}
            </div>
          ) : (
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
                  strokeDasharray="2 4"
                />

                {mode === "allocation" ? (
                  <>
                    {/* Horizontal 6-month average reference guide */}
                    {averagePct > 0 ? (
                      <g aria-hidden="true">
                        <line
                          x1={0}
                          x2={innerWidth}
                          y1={yScale(averagePct)}
                          y2={yScale(averagePct)}
                          stroke="var(--muted-foreground)"
                          strokeWidth={1}
                          strokeDasharray="4 4"
                          opacity={0.65}
                        />
                        <text
                          x={innerWidth}
                          y={yScale(averagePct) - 5}
                          textAnchor="end"
                          fill="var(--muted-foreground)"
                          fontSize={10}
                        >
                          Avg {averageLabel}
                        </text>
                      </g>
                    ) : null}

                    {trend.map((point, index) => {
                      const barX = xScale(point.month) ?? 0;
                      const barWidth = xScale.bandwidth();
                      const isActive = activeTrendPoint?.month === point.month;
                      const isDimmed = focusedMonth !== null && focusedMonth !== point.month;

                      let stackedPct = 0;
                      const rawSegments = SERIES_META.map((series) => {
                        const pct = moneyToChartPercent(point[series.key], trendCeilingString);
                        const yBottom = yScale(stackedPct);
                        const yTop = yScale(stackedPct + pct);
                        stackedPct += pct;
                        return {
                          ...series,
                          y: yTop,
                          height: Math.max(0, yBottom - yTop),
                        };
                      }).filter((seg) => seg.height > 0);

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
                          onClick={() => onSelectMonth(point.month)}
                          onKeyDown={(event) => {
                            if (event.key === "ArrowRight" && index < trend.length - 1) {
                              setFocusedMonth(trend[index + 1].month);
                            } else if (event.key === "ArrowLeft" && index > 0) {
                              setFocusedMonth(trend[index - 1].month);
                            } else if (event.key === "Enter" || event.key === " ") {
                              event.preventDefault();
                              onSelectMonth(point.month);
                            }
                          }}
                        >
                          {/* Subtle background column rail for visual rhythm */}
                          <BarRounded
                            x={barX}
                            y={0}
                            width={barWidth}
                            height={innerHeight}
                            radius={6}
                            all
                            fill="var(--surface-raised)"
                            opacity={isActive ? 0.9 : 0.45}
                          />

                          {/* Active crosshair hairline */}
                          {isActive ? (
                            <line
                              x1={barX + barWidth / 2}
                              x2={barX + barWidth / 2}
                              y1={0}
                              y2={totalTopY}
                              stroke="var(--border)"
                              strokeWidth={1}
                              strokeDasharray="2 3"
                            />
                          ) : null}

                          {rawSegments.map((seg, segIndex) => {
                            const isTop = segIndex === rawSegments.length - 1;
                            const isBottom = segIndex === 0;
                            const gapAdjustedHeight = Math.max(1, seg.height - (isTop ? 0 : 1.5));
                            return (
                              <BarRounded
                                key={seg.key}
                                x={barX}
                                y={seg.y}
                                width={barWidth}
                                height={gapAdjustedHeight}
                                radius={6}
                                top={isTop}
                                bottom={isBottom}
                                fill={seg.colorToken}
                              />
                            );
                          })}

                          {point.isPartial && totalHeight > 0 ? (
                            <rect
                              x={barX - 1}
                              y={totalTopY - 1}
                              width={barWidth + 2}
                              height={totalHeight + 2}
                              rx={7}
                              fill="none"
                              stroke="var(--warning)"
                              strokeWidth={1.5}
                              strokeDasharray="4 3"
                            />
                          ) : null}

                          {isActive ? (
                            <circle
                              cx={barX + barWidth / 2}
                              cy={innerHeight + 26}
                              r={2.5}
                              fill="var(--primary)"
                            />
                          ) : null}
                        </Group>
                      );
                    })}
                  </>
                ) : (
                  <>
                    {trendLines.spendAreaPath ? (
                      <path
                        d={trendLines.spendAreaPath}
                        fill="var(--primary-soft)"
                        opacity={0.7}
                      />
                    ) : null}
                    <path
                      d={trendLines.spendPath}
                      fill="none"
                      stroke="var(--primary)"
                      strokeWidth={2.5}
                      strokeLinecap="round"
                    />
                    <path
                      d={trendLines.savingsPath}
                      fill="none"
                      stroke="var(--positive)"
                      strokeWidth={2}
                      strokeLinecap="round"
                      strokeDasharray="5 4"
                    />
                    {trend.map((point, index) => {
                      const sp = trendLines.spendPts[index];
                      const sv = trendLines.savingsPts[index];
                      const isActive = activeTrendPoint?.month === point.month;
                      return (
                        <Group
                          key={point.month}
                          role="button"
                          tabIndex={0}
                          aria-label={`${formatYearMonthLabel(point.month)}: Need ${formatInr(point.need)}, Want ${formatInr(point.want)}, Savings ${formatInr(point.savings)}`}
                          className="cursor-pointer outline-none"
                          onMouseEnter={() => setFocusedMonth(point.month)}
                          onFocus={() => setFocusedMonth(point.month)}
                          onBlur={() => setFocusedMonth(null)}
                          onClick={() => onSelectMonth(point.month)}
                          onKeyDown={(event) => {
                            if (event.key === "ArrowRight" && index < trend.length - 1) {
                              setFocusedMonth(trend[index + 1].month);
                            } else if (event.key === "ArrowLeft" && index > 0) {
                              setFocusedMonth(trend[index - 1].month);
                            }
                          }}
                        >
                          <line
                            x1={sp.x}
                            x2={sp.x}
                            y1={0}
                            y2={innerHeight}
                            stroke={isActive ? "var(--border)" : "transparent"}
                            strokeDasharray="2 3"
                          />
                          <rect
                            x={sp.x - xScale.bandwidth() / 2}
                            y={0}
                            width={xScale.bandwidth()}
                            height={innerHeight}
                            fill="transparent"
                          />
                          <circle
                            cx={sv.x}
                            cy={sv.y}
                            r={isActive ? 5 : 3.5}
                            fill="var(--card)"
                            stroke="var(--positive)"
                            strokeWidth={2}
                          />
                          <circle
                            cx={sp.x}
                            cy={sp.y}
                            r={isActive ? 5.5 : 4}
                            fill="var(--card)"
                            stroke={point.isPartial ? "var(--warning)" : "var(--primary)"}
                            strokeWidth={2}
                          />
                        </Group>
                      );
                    })}
                  </>
                )}

                <AxisLeft
                  scale={yScale}
                  tickValues={[0, 25, 50, 75, 100]}
                  stroke="transparent"
                  tickStroke="transparent"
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
                  tickStroke="transparent"
                  tickFormat={(value) => formatShortMonth(String(value))}
                  tickLabelProps={() => ({
                    fill: "var(--muted-foreground)",
                    fontSize: 11,
                    textAnchor: "middle",
                  })}
                />
              </Group>
            </svg>
          )}

          <DisclosurePanel open={showTable}>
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
                    interactive
                    selected={pt.month === activeTrendPoint?.month}
                    dimmed={focusedMonth !== null && focusedMonth !== pt.month}
                    onClick={() => onSelectMonth(pt.month)}
                    className="cursor-pointer"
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
          </DisclosurePanel>
        </div>
      )}
    </WidgetCard>
  );
}
