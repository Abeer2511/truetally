import { useId, useMemo, useState } from "react";
import { AxisBottom, AxisLeft } from "@visx/axis";
import { GridRows } from "@visx/grid";
import { Group } from "@visx/group";
import { scaleLinear, scalePoint } from "@visx/scale";
import { AreaClosed, LinePath, Pie } from "@visx/shape";
import type { InvestmentHolding, PortfolioPerformancePoint } from "@/api/client";
import { formatDateOnly } from "@/lib/dates";
import {
  formatInr,
  groupIndianDigits,
  isNegativeMoney,
  isZeroMoney,
  parsePaise,
  subtractMoneyStrings,
  sumMoneyStrings,
} from "@/lib/money";
import { cn } from "@/lib/utils";

type PerformanceRange = "3m" | "6m" | "1y" | "all";
type PerformanceSeries = "all" | "mf" | "stock" | "us";
type AllocationMode = "market" | "sector" | "cap" | "asset";

const PERF_WIDTH = 660;
const PERF_HEIGHT = 224;
const PERF_MARGIN = { top: 24, right: 20, bottom: 32, left: 68 };

const MARKET_CAP_LABELS: Record<string, string> = {
  large_cap: "Large cap",
  mid_cap: "Mid cap",
  small_cap: "Small cap",
  multi_cap: "Flexi / Multi-cap",
  international: "International",
  debt: "Debt / Bonds",
  other: "Other",
};

const SERIES_COLORS = [
  "var(--chart-need)",
  "var(--chart-want)",
  "var(--chart-savings)",
  "var(--info)",
  "var(--chart-unclassified)",
  "var(--chart-empty-ring)",
] as const;

function formatAxisInrCompact(paise: bigint): string {
  const negative = paise < 0n;
  const abs = negative ? -paise : paise;
  const sign = negative ? "-" : "";

  if (abs === 0n) {
    return "₹0";
  }

  if (abs >= 1_000_000_000n) {
    const tenths = (abs * 10n + 500_000_000n) / 1_000_000_000n;
    const whole = tenths / 10n;
    const frac = tenths % 10n;
    return `${sign}₹${whole.toString()}${frac > 0n ? `.${frac.toString()}` : ""}Cr`;
  }

  if (abs >= 10_000_000n) {
    const tenths = (abs * 10n + 5_000_000n) / 10_000_000n;
    const whole = tenths / 10n;
    const frac = tenths % 10n;
    return `${sign}₹${whole.toString()}${frac > 0n ? `.${frac.toString()}` : ""}L`;
  }

  if (abs >= 100_000n) {
    const tenths = (abs * 10n + 50_000n) / 100_000n;
    const whole = tenths / 10n;
    const frac = tenths % 10n;
    return `${sign}₹${whole.toString()}${frac > 0n ? `.${frac.toString()}` : ""}K`;
  }

  return `${sign}₹${groupIndianDigits((abs / 100n).toString())}`;
}

function toChartUnit(valuePaise: bigint, minPaise: bigint, spanPaise: bigint): number {
  if (spanPaise <= 0n) {
    return 50;
  }
  const basisPoints = ((valuePaise - minPaise) * 10000n) / spanPaise;
  return Number(basisPoints) / 100;
}

function formatSignedInr(value: string): string {
  if (isZeroMoney(value)) {
    return formatInr("0.00");
  }
  return isNegativeMoney(value) ? formatInr(value) : `+${formatInr(value)}`;
}

function formatRatioPercent(numeratorStr: string, denominatorStr: string): string | null {
  const num = parsePaise(numeratorStr);
  const den = parsePaise(denominatorStr);
  if (den <= 0n) {
    return null;
  }
  const bp = (num * 10000n) / den;
  const pct = Number(bp) / 100;
  const sign = pct > 0 ? "+" : "";
  return `${sign}${pct.toFixed(1)}%`;
}

export function apportionWholePercents(amounts: readonly string[]): number[] {
  let total = 0n;
  const paiseList = amounts.map((amt) => {
    const p = parsePaise(amt);
    const positive = p > 0n ? p : 0n;
    total += positive;
    return positive;
  });

  if (total <= 0n) {
    return paiseList.map(() => 0);
  }

  const raw = paiseList.map((positive, index) => {
    const scaled = positive * 100n;
    const floor = Number(scaled / total);
    const remainder = scaled % total;
    return { index, floor, remainder };
  });

  const used = raw.reduce((acc, item) => acc + item.floor, 0);
  let remaining = Math.max(0, 100 - used);
  const byRemainder = [...raw].sort((a, b) =>
    a.remainder === b.remainder ? a.index - b.index : a.remainder > b.remainder ? -1 : 1,
  );

  const result = raw.map((item) => item.floor);
  for (let i = 0; i < byRemainder.length && remaining > 0; i += 1) {
    if (byRemainder[i].remainder > 0n) {
      result[byRemainder[i].index] += 1;
      remaining -= 1;
    }
  }
  return result;
}

function buildMonotonePath(
  points: Array<{ x: number; y: number }>,
  minY: number,
  maxY: number,
): string {
  if (points.length === 0) {
    return "";
  }
  if (points.length === 1) {
    return `M ${points[0].x} ${points[0].y}`;
  }

  const slopes: number[] = new Array(points.length).fill(0);
  for (let i = 0; i < points.length - 1; i += 1) {
    const dx = points[i + 1].x - points[i].x;
    const dy = points[i + 1].y - points[i].y;
    const segSlope = dx !== 0 ? dy / dx : 0;
    if (i === 0) {
      slopes[0] = segSlope;
    }
    if (i === points.length - 2) {
      slopes[points.length - 1] = segSlope;
    }
    if (i > 0) {
      const prevDx = points[i].x - points[i - 1].x;
      const prevSlope = prevDx !== 0 ? (points[i].y - points[i - 1].y) / prevDx : 0;
      slopes[i] = prevSlope * segSlope <= 0 ? 0 : (prevSlope + segSlope) / 2;
    }
  }

  let path = `M ${points[0].x} ${points[0].y}`;
  const clamp = (val: number) => Math.max(minY, Math.min(maxY, val));
  for (let i = 0; i < points.length - 1; i += 1) {
    const p0 = points[i];
    const p1 = points[i + 1];
    const dx = p1.x - p0.x;
    const c1x = p0.x + dx / 3;
    const c1y = clamp(p0.y + (slopes[i] * dx) / 3);
    const c2x = p1.x - dx / 3;
    const c2y = clamp(p1.y - (slopes[i + 1] * dx) / 3);
    path += ` C ${c1x} ${c1y}, ${c2x} ${c2y}, ${p1.x} ${p1.y}`;
  }
  return path;
}

function getSeriesPointValue(point: PortfolioPerformancePoint, series: PerformanceSeries): string {
  switch (series) {
    case "mf":
      return point.mfValueInr;
    case "stock":
      return point.stockValueInr;
    case "us":
      return point.usStockValueInr;
    default:
      return point.totalValueInr;
  }
}

function cutoffIsoDate(latestIso: string, range: PerformanceRange): string | null {
  if (range === "all") {
    return null;
  }
  const [yStr, mStr, dStr] = latestIso.split("-");
  const y = Number(yStr);
  const m = Number(mStr);
  const d = Number(dStr);
  if (!y || !m || !d) {
    return null;
  }
  const monthsBack = range === "3m" ? 3 : range === "6m" ? 6 : 12;
  const date = new Date(Date.UTC(y, m - 1 - monthsBack, d));
  return date.toISOString().slice(0, 10);
}

interface PortfolioPerformanceCardProps {
  holdings: InvestmentHolding[];
  performance: PortfolioPerformancePoint[];
  totalValueInr: string;
  costBasisTotal: string | null;
  costCoverageCount: number;
  totalGainInr: string | null;
  latestAsOf: string | null;
  topClassSummary: string;
}

export function PortfolioPerformanceCard({
  holdings,
  performance,
  totalValueInr,
  costBasisTotal,
  costCoverageCount,
  totalGainInr,
  latestAsOf,
  topClassSummary,
}: PortfolioPerformanceCardProps) {
  const [range, setRange] = useState<PerformanceRange>("all");
  const [series, setSeries] = useState<PerformanceSeries>("all");
  const [showCostLine, setShowCostLine] = useState(true);
  const [inspectedIndex, setInspectedIndex] = useState<number | null>(null);
  const areaGradientId = useId();

  const filteredPoints = useMemo(() => {
    if (performance.length === 0) {
      return [];
    }
    const cutoff = latestAsOf ? cutoffIsoDate(latestAsOf, range) : null;
    if (!cutoff) {
      return performance;
    }
    const sliced = performance.filter((p) => p.asOf >= cutoff);
    return sliced.length >= 2 ? sliced : performance;
  }, [performance, latestAsOf, range]);

  const activeIdx =
    inspectedIndex !== null && inspectedIndex >= 0 && inspectedIndex < filteredPoints.length
      ? inspectedIndex
      : filteredPoints.length - 1;
  const activePoint = filteredPoints[activeIdx] ?? null;

  const innerWidth = PERF_WIDTH - PERF_MARGIN.left - PERF_MARGIN.right;
  const innerHeight = PERF_HEIGHT - PERF_MARGIN.top - PERF_MARGIN.bottom;

  const chartModel = useMemo(() => {
    if (filteredPoints.length < 2) {
      return null;
    }

    const candidates: bigint[] = [];
    for (const pt of filteredPoints) {
      candidates.push(parsePaise(getSeriesPointValue(pt, series)));
      if (series === "all" && showCostLine && parsePaise(pt.totalCostInr) > 0n) {
        candidates.push(parsePaise(pt.totalCostInr));
      }
    }

    let minPaise = candidates[0] ?? 0n;
    let maxPaise = candidates[0] ?? 0n;
    for (const val of candidates) {
      if (val < minPaise) {
        minPaise = val;
      }
      if (val > maxPaise) {
        maxPaise = val;
      }
    }

    const span = maxPaise - minPaise;
    const pad = span > 0n ? span / 8n : maxPaise > 0n ? maxPaise / 10n : 10_000n;
    const domainMin = minPaise > pad ? minPaise - pad : 0n;
    const domainMax = maxPaise + pad;
    const domainSpan = domainMax > domainMin ? domainMax - domainMin : 10_000n;

    const xScale = scalePoint<string>({
      domain: filteredPoints.map((p) => p.asOf),
      range: [0, innerWidth],
      padding: 0.2,
    });

    const yScale = scaleLinear<number>({
      domain: [0, 100],
      range: [innerHeight, 0],
    });

    const mapped = filteredPoints.map((pt, index) => {
      const valStr = getSeriesPointValue(pt, series);
      const valPaise = parsePaise(valStr);
      const costPaise = parsePaise(pt.totalCostInr);
      const x = xScale(pt.asOf) ?? 0;
      const y = yScale(toChartUnit(valPaise, domainMin, domainSpan));
      const costY =
        series === "all" && showCostLine && costPaise > 0n
          ? yScale(toChartUnit(costPaise, domainMin, domainSpan))
          : null;
      return { index, pt, valStr, x, y, costY };
    });

    const hasCostSeries = mapped.some((m) => m.costY !== null);
    const labelStep = filteredPoints.length <= 5 ? 1 : Math.ceil(filteredPoints.length / 4);
    const yTickValues = [0, 33.33, 66.67, 100];
    const formatYTick = (unit: number) => {
      const scaled = BigInt(Math.round(unit * 100));
      const tickPaise = domainMin + (domainSpan * scaled) / 10000n;
      return formatAxisInrCompact(tickPaise);
    };

    const valuePath = buildMonotonePath(
      mapped.map((m) => ({ x: m.x, y: m.y })),
      0,
      innerHeight,
    );

    return {
      xScale,
      yScale,
      mapped,
      hasCostSeries,
      labelStep,
      yTickValues,
      formatYTick,
      valuePath,
    };
  }, [filteredPoints, series, showCostLine, innerWidth, innerHeight]);

  const gainPercent =
    totalGainInr !== null && costBasisTotal !== null
      ? formatRatioPercent(totalGainInr, costBasisTotal)
      : null;

  const activeCoords = chartModel && activeIdx >= 0 ? chartModel.mapped[activeIdx] : null;
  const pointDelta =
    filteredPoints.length >= 2 && activePoint
      ? subtractMoneyStrings(
          getSeriesPointValue(activePoint, series),
          getSeriesPointValue(filteredPoints[0], series),
        )
      : null;

  return (
    <section
      aria-label="Portfolio performance over time"
      className="tt-ink-card flex flex-col justify-between gap-4 rounded-xl border border-ink-card-border p-5 xl:col-span-7"
    >
      <div className="flex flex-wrap items-start justify-between gap-4">
        <div className="min-w-0">
          <div className="flex flex-wrap items-center gap-2 text-xs text-ink-card-muted">
            <span>Portfolio value</span>
            {latestAsOf ? <span className="tabular-nums">· As of {formatDateOnly(latestAsOf)}</span> : null}
          </div>
          <div className="mt-1 flex flex-wrap items-baseline gap-3">
            <p className="text-title font-medium tabular-nums text-ink-card-foreground sm:text-hero">
              {activePoint && inspectedIndex !== null
                ? formatInr(getSeriesPointValue(activePoint, series))
                : formatInr(totalValueInr)}
            </p>
            {totalGainInr !== null && inspectedIndex === null ? (
              <span
                className={cn(
                  "inline-flex items-center rounded-sm px-2 py-1 text-xs font-medium tabular-nums",
                  isNegativeMoney(totalGainInr)
                    ? "bg-destructive-soft text-destructive"
                    : "bg-ink-card-raised text-ink-accent",
                )}
              >
                {formatSignedInr(totalGainInr)}
                {gainPercent ? ` (${gainPercent})` : ""}
              </span>
            ) : null}
          </div>
          <p className="mt-1 text-xs text-ink-card-muted">
            {inspectedIndex !== null && activePoint
              ? `${formatDateOnly(activePoint.asOf)} snapshot · ${activePoint.holdingsCount} holdings${
                  pointDelta ? ` · Period change ${formatSignedInr(pointDelta)}` : ""
                }`
              : `${topClassSummary}${
                  costBasisTotal && costCoverageCount > 0
                    ? ` · Invested ${formatInr(costBasisTotal)} (${costCoverageCount} of ${holdings.length})`
                    : ""
                }`}
          </p>
        </div>

        <div className="flex flex-wrap items-center gap-2">
          <div
            className="inline-flex rounded-lg border border-ink-card-border bg-ink-card-raised p-1"
            role="group"
            aria-label="Performance timeframe"
          >
            {(
              [
                { id: "3m", label: "3M" },
                { id: "6m", label: "6M" },
                { id: "1y", label: "1Y" },
                { id: "all", label: "All" },
              ] as const
            ).map((opt) => (
              <button
                key={opt.id}
                type="button"
                aria-pressed={range === opt.id}
                onClick={() => {
                  setRange(opt.id);
                  setInspectedIndex(null);
                }}
                className={cn(
                  "tt-transition-action rounded-md px-2 py-1 text-xs font-medium",
                  range === opt.id
                    ? "bg-card text-foreground"
                    : "text-ink-card-muted hover:text-ink-card-foreground",
                )}
              >
                {opt.label}
              </button>
            ))}
          </div>
        </div>
      </div>

      <div className="flex flex-wrap items-center justify-between gap-2">
        <div className="flex flex-wrap items-center gap-2" role="group" aria-label="Chart series">
          {(
            [
              { id: "all", label: "All holdings" },
              { id: "mf", label: "Mutual funds" },
              { id: "stock", label: "Stocks & ETFs" },
              { id: "us", label: "US stocks" },
            ] as const
          ).map((item) => (
            <button
              key={item.id}
              type="button"
              aria-pressed={series === item.id}
              onClick={() => setSeries(item.id)}
              className={cn(
                "tt-transition-action rounded-md border px-2 py-1 text-xs font-medium",
                series === item.id
                  ? "border-ink-accent bg-ink-card-raised text-ink-card-foreground"
                  : "border-ink-card-border text-ink-card-muted hover:text-ink-card-foreground",
              )}
            >
              {item.label}
            </button>
          ))}
        </div>

        {series === "all" && chartModel?.hasCostSeries ? (
          <button
            type="button"
            aria-pressed={showCostLine}
            onClick={() => setShowCostLine((prev) => !prev)}
            className={cn(
              "tt-transition-action inline-flex items-center gap-2 rounded-md border px-2 py-1 text-xs",
              showCostLine
                ? "border-ink-card-border bg-ink-card-raised text-ink-card-foreground"
                : "border-ink-card-border text-ink-card-muted",
            )}
          >
            <span
              aria-hidden="true"
              className="inline-block h-1 w-3 rounded-sm border border-dashed border-ink-card-muted"
            />
            Cost basis
          </button>
        ) : null}
      </div>

      {chartModel ? (
        <div className="w-full">
          <svg
            viewBox={`0 0 ${PERF_WIDTH} ${PERF_HEIGHT}`}
            className="w-full"
            role="img"
            aria-label={`Portfolio performance across ${filteredPoints.length} valuation dates`}
            onMouseLeave={() => setInspectedIndex(null)}
          >
            <defs>
              <linearGradient id={areaGradientId} x1="0" y1="0" x2="0" y2="1">
                <stop offset="0%" stopColor="var(--ink-accent)" stopOpacity={0.28} />
                <stop offset="100%" stopColor="var(--ink-accent)" stopOpacity={0.0} />
              </linearGradient>
            </defs>

            <Group left={PERF_MARGIN.left} top={PERF_MARGIN.top}>
              <GridRows
                scale={chartModel.yScale}
                width={innerWidth}
                tickValues={chartModel.yTickValues}
                stroke="var(--ink-card-border)"
                strokeOpacity={0.7}
                strokeDasharray="2 4"
              />

              <AxisLeft
                scale={chartModel.yScale}
                tickValues={chartModel.yTickValues}
                tickFormat={(value) => chartModel.formatYTick(Number(value))}
                hideAxisLine
                hideTicks
                tickLabelProps={{
                  fill: "var(--ink-card-muted)",
                  fontSize: 11,
                  textAnchor: "end",
                  dy: "0.35em",
                }}
              />

              <AxisBottom
                top={innerHeight}
                scale={chartModel.xScale}
                hideAxisLine
                hideTicks
                tickFormat={(dateIso) => {
                  const idx = filteredPoints.findIndex((p) => p.asOf === String(dateIso));
                  if (idx < 0) {
                    return "";
                  }
                  if (
                    idx === 0 ||
                    idx === filteredPoints.length - 1 ||
                    idx % chartModel.labelStep === 0
                  ) {
                    return formatDateOnly(String(dateIso));
                  }
                  return "";
                }}
                tickLabelProps={{
                  fill: "var(--ink-card-muted)",
                  fontSize: 11,
                  textAnchor: "middle",
                  dy: "0.75em",
                }}
              />

              <AreaClosed
                data={chartModel.mapped}
                x={(d) => d.x}
                y={(d) => d.y}
                yScale={chartModel.yScale}
                fill={`url(#${areaGradientId})`}
              />

              {chartModel.hasCostSeries ? (
                <LinePath
                  data={chartModel.mapped.filter((m) => m.costY !== null)}
                  x={(d) => d.x}
                  y={(d) => d.costY ?? 0}
                  stroke="var(--ink-card-muted)"
                  strokeWidth={1.5}
                  strokeDasharray="4 4"
                />
              ) : null}

              <path
                d={chartModel.valuePath}
                fill="none"
                stroke="var(--ink-accent)"
                strokeWidth={2.5}
                strokeLinecap="round"
              />

              {activeCoords ? (
                <g>
                  <line
                    x1={activeCoords.x}
                    x2={activeCoords.x}
                    y1={0}
                    y2={innerHeight}
                    stroke="var(--ink-card-muted)"
                    strokeWidth={1}
                    strokeDasharray="3 3"
                  />
                  <rect
                    x={Math.max(4, Math.min(innerWidth - 136, activeCoords.x - 68))}
                    y={Math.max(0, activeCoords.y - 28)}
                    width={136}
                    height={22}
                    rx={6}
                    fill="var(--card)"
                  />
                  <text
                    x={Math.max(72, Math.min(innerWidth - 68, activeCoords.x))}
                    y={Math.max(15, activeCoords.y - 13)}
                    textAnchor="middle"
                    fill="var(--foreground)"
                    fontSize={11}
                    fontWeight={500}
                  >
                    {formatInr(activeCoords.valStr)}
                  </text>
                </g>
              ) : null}

              {chartModel.mapped.map((pt) => {
                const isActive = pt.index === activeIdx;
                return (
                  <g key={pt.pt.asOf}>
                    <circle
                      cx={pt.x}
                      cy={pt.y}
                      r={isActive ? 5 : 3}
                      fill={isActive ? "var(--ink-accent)" : "var(--ink-card)"}
                      stroke="var(--ink-accent)"
                      strokeWidth={2}
                    />
                    <circle
                      cx={pt.x}
                      cy={pt.y}
                      r={14}
                      fill="transparent"
                      tabIndex={0}
                      role="button"
                      aria-label={`${formatDateOnly(pt.pt.asOf)}: ${formatInr(pt.valStr)}`}
                      onMouseEnter={() => setInspectedIndex(pt.index)}
                      onFocus={() => setInspectedIndex(pt.index)}
                      onClick={() => setInspectedIndex(pt.index)}
                      onKeyDown={(event) => {
                        if (event.key === "ArrowLeft") {
                          event.preventDefault();
                          setInspectedIndex((prev) => Math.max(0, (prev ?? activeIdx) - 1));
                        } else if (event.key === "ArrowRight") {
                          event.preventDefault();
                          setInspectedIndex((prev) =>
                            Math.min(filteredPoints.length - 1, (prev ?? activeIdx) + 1),
                          );
                        }
                      }}
                    />
                  </g>
                );
              })}
            </Group>
          </svg>
        </div>
      ) : (
        <div className="rounded-lg border border-ink-card-border bg-ink-card-raised p-4 text-xs text-ink-card-muted">
          {filteredPoints.length === 1
            ? `One snapshot recorded on ${formatDateOnly(filteredPoints[0].asOf)}. Import a second CAS statement date to track portfolio growth over time.`
            : "Import a CDSL CAS PDF or holdings sheet to view portfolio valuation history over time."}
        </div>
      )}
    </section>
  );
}

interface AllocationSlice {
  key: string;
  label: string;
  amount: string;
  count: number;
  sharePct: number;
  color: string;
}

function buildAllocationSlices(holdings: InvestmentHolding[], mode: AllocationMode): AllocationSlice[] {
  const buckets = new Map<string, { label: string; amounts: string[]; count: number }>();

  const add = (key: string, label: string, valueInr: string) => {
    const existing = buckets.get(key);
    if (existing) {
      existing.amounts.push(valueInr);
      existing.count += 1;
    } else {
      buckets.set(key, { label, amounts: [valueInr], count: 1 });
    }
  };

  for (const h of holdings) {
    if (parsePaise(h.valueInr) <= 0n) {
      continue;
    }

    if (mode === "market") {
      if (h.kind === "stock_us" || h.currency !== "INR") {
        add("us", "US equity market", h.valueInr);
      } else if (h.kind === "mf") {
        add("in_mf", "India mutual funds", h.valueInr);
      } else if (h.kind === "stock_in" || h.kind === "etf") {
        add("in_eq", "India stocks & ETFs", h.valueInr);
      } else {
        add("in_other", "India bonds & NPS", h.valueInr);
      }
    } else if (mode === "sector") {
      const sectorName = h.sector?.trim() ? h.sector.trim() : "Untagged";
      add(sectorName.toLowerCase(), sectorName, h.valueInr);
    } else if (mode === "cap") {
      const capKey = h.marketCap
        ? h.marketCap
        : h.kind === "stock_us"
          ? "international"
          : h.kind === "bond"
            ? "debt"
            : "untagged";
      const capLabel =
        capKey === "untagged"
          ? "Untagged"
          : MARKET_CAP_LABELS[capKey] ?? capKey;
      add(capKey, capLabel, h.valueInr);
    } else {
      if (h.kind === "mf") {
        add("mf", "Mutual funds", h.valueInr);
      } else if (h.kind === "stock_in" || h.kind === "etf") {
        add("stock_in", "Stocks & ETFs", h.valueInr);
      } else if (h.kind === "stock_us") {
        add("stock_us", "US stocks", h.valueInr);
      } else if (h.kind === "bond") {
        add("bond", "Bonds", h.valueInr);
      } else {
        add("other", "NPS / Other", h.valueInr);
      }
    }
  }

  const summed = Array.from(buckets.entries())
    .map(([key, bucket]) => ({
      key,
      label: bucket.label,
      amount: sumMoneyStrings(bucket.amounts),
      count: bucket.count,
    }))
    .sort((a, b) => {
      if (a.key === "untagged") {
        return 1;
      }
      if (b.key === "untagged") {
        return -1;
      }
      const diff = parsePaise(b.amount) - parsePaise(a.amount);
      return diff > 0n ? 1 : diff < 0n ? -1 : a.label.localeCompare(b.label);
    });

  // Group smaller tail slices when a sector view has many small tags so the donut stays crisp.
  const top = summed.slice(0, 5);
  const rest = summed.slice(5);
  if (rest.length > 0) {
    top.push({
      key: "more",
      label: `Other (${rest.length})`,
      amount: sumMoneyStrings(rest.map((r) => r.amount)),
      count: rest.reduce((acc, r) => acc + r.count, 0),
    });
  }

  const percents = apportionWholePercents(top.map((s) => s.amount));
  return top.map((slice, idx) => ({
    ...slice,
    sharePct: percents[idx] ?? 0,
    color:
      slice.key === "untagged"
        ? "var(--chart-empty-ring)"
        : SERIES_COLORS[idx % SERIES_COLORS.length],
  }));
}

interface PortfolioAllocationCardProps {
  holdings: InvestmentHolding[];
  totalValueInr: string;
  onSelectSector?: (sectorLabel: string) => void;
}

export function PortfolioAllocationCard({
  holdings,
  totalValueInr,
  onSelectSector,
}: PortfolioAllocationCardProps) {
  const [mode, setMode] = useState<AllocationMode>("market");
  const [hoveredKey, setHoveredKey] = useState<string | null>(null);

  const slices = useMemo(() => buildAllocationSlices(holdings, mode), [holdings, mode]);
  const activeSlice = slices.find((s) => s.key === hoveredKey) ?? null;

  return (
    <section
      aria-label="Market and sector allocation"
      className="tt-glass-card flex flex-col justify-between gap-4 rounded-xl border border-border p-5 xl:col-span-5"
    >
      <div className="flex flex-wrap items-center justify-between gap-2">
        <div>
          <h2 className="text-base font-medium text-foreground">Allocation breakdown</h2>
          <p className="mt-1 text-xs text-muted-foreground">
            {mode === "market"
              ? "India vs US market split"
              : mode === "sector"
                ? "Grouped by holding sector tag"
                : mode === "cap"
                  ? "Grouped by market-cap tier"
                  : "By asset class"}
          </p>
        </div>

        <div
          className="inline-flex flex-wrap rounded-lg border border-border bg-surface-raised p-1"
          role="group"
          aria-label="Allocation breakdown view"
        >
          {(
            [
              { id: "market", label: "Market" },
              { id: "sector", label: "Sector" },
              { id: "cap", label: "Cap" },
              { id: "asset", label: "Asset" },
            ] as const
          ).map((opt) => (
            <button
              key={opt.id}
              type="button"
              aria-pressed={mode === opt.id}
              onClick={() => {
                setMode(opt.id);
                setHoveredKey(null);
              }}
              className={cn(
                "tt-transition-action rounded-md px-2 py-1 text-xs font-medium",
                mode === opt.id
                  ? "bg-card text-foreground"
                  : "text-secondary-foreground hover:text-foreground",
              )}
            >
              {opt.label}
            </button>
          ))}
        </div>
      </div>

      {slices.length === 0 ? (
        <p className="py-6 text-xs text-muted-foreground">
          No holdings available to chart yet.
        </p>
      ) : (
        <div className="grid grid-cols-1 items-center gap-4 sm:grid-cols-12">
          <div className="flex justify-center sm:col-span-5">
            <svg
              viewBox="0 0 180 180"
              className="w-36"
              role="img"
              aria-label={`Allocation donut chart by ${mode}`}
              onMouseLeave={() => setHoveredKey(null)}
            >
              <Group top={90} left={90}>
                <Pie
                  data={slices}
                  pieValue={(d) => Math.max(1, d.sharePct)}
                  outerRadius={78}
                  innerRadius={52}
                  cornerRadius={4}
                  padAngle={0.03}
                >
                  {(pie) =>
                    pie.arcs.map((arc) => {
                      const slice = arc.data;
                      const isDimmed = hoveredKey !== null && hoveredKey !== slice.key;
                      return (
                        <path
                          key={slice.key}
                          d={pie.path(arc) ?? ""}
                          fill={slice.color}
                          opacity={isDimmed ? 0.35 : 1}
                          className="tt-transition-action cursor-pointer"
                          onMouseEnter={() => setHoveredKey(slice.key)}
                          onClick={() => {
                            if (mode === "sector" && slice.key !== "untagged" && slice.key !== "more") {
                              onSelectSector?.(slice.label);
                            }
                          }}
                        />
                      );
                    })
                  }
                </Pie>

                <text
                  y={-4}
                  textAnchor="middle"
                  fill="var(--foreground)"
                  fontSize={16}
                  fontWeight={600}
                >
                  {activeSlice ? `${activeSlice.sharePct}%` : `${holdings.length}`}
                </text>
                <text
                  y={14}
                  textAnchor="middle"
                  fill="var(--muted-foreground)"
                  fontSize={11}
                >
                  {activeSlice
                    ? activeSlice.label.slice(0, 14)
                    : "Holdings"}
                </text>
              </Group>
            </svg>
          </div>

          <div className="flex flex-col gap-2 sm:col-span-7">
            {slices.map((slice) => {
              const isHighlighted = hoveredKey === slice.key;
              return (
                <button
                  key={slice.key}
                  type="button"
                  onMouseEnter={() => setHoveredKey(slice.key)}
                  onMouseLeave={() => setHoveredKey(null)}
                  onClick={() => {
                    if (mode === "sector" && slice.key !== "untagged" && slice.key !== "more") {
                      onSelectSector?.(slice.label);
                    }
                  }}
                  className={cn(
                    "tt-transition-action flex w-full items-center justify-between gap-2 rounded-md px-2 py-1 text-left text-xs",
                    isHighlighted ? "bg-surface-raised" : "hover:bg-surface-raised",
                  )}
                >
                  <span className="flex min-w-0 items-center gap-2">
                    <span
                      aria-hidden="true"
                      style={{ backgroundColor: slice.color }}
                      className="inline-block size-2 shrink-0 rounded-sm"
                    />
                    <span className="truncate font-medium text-foreground">{slice.label}</span>
                  </span>
                  <span className="shrink-0 tabular-nums text-secondary-foreground whitespace-nowrap">
                    {formatInr(slice.amount)} · {slice.sharePct}%
                  </span>
                </button>
              );
            })}
            <div className="border-t border-border pt-2 text-xs text-muted-foreground tabular-nums">
              Total mapped: {formatInr(totalValueInr)}
            </div>
          </div>
        </div>
      )}
    </section>
  );
}
