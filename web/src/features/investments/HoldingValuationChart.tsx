import { useMemo, useState } from "react";
import { AxisBottom, AxisLeft } from "@visx/axis";
import { GridRows } from "@visx/grid";
import { Group } from "@visx/group";
import { scaleLinear, scalePoint } from "@visx/scale";
import { LinePath } from "@visx/shape";
import type { InvestmentSnapshotPoint } from "@/api/client";
import { formatDateOnly } from "@/lib/dates";
import {
  formatInr,
  formatMoney,
  groupIndianDigits,
  isNegativeMoney,
  parsePaise,
  subtractMoneyStrings,
} from "@/lib/money";
import { cn } from "@/lib/utils";

interface HoldingValuationChartProps {
  holdingName: string;
  currency: string;
  snapshots: InvestmentSnapshotPoint[];
}

const CHART_WIDTH = 680;
const CHART_HEIGHT = 216;
const MARGIN = { top: 20, right: 20, bottom: 32, left: 68 };

function formatAxisInrCompact(paise: bigint): string {
  const negative = paise < 0n;
  const abs = negative ? -paise : paise;
  const sign = negative ? "-" : "";

  if (abs === 0n) {
    return "₹0";
  }

  // 1 Crore = 1,00,00,000 INR = 1,000,000,000 paise
  if (abs >= 1_000_000_000n) {
    const tenths = (abs * 10n + 500_000_000n) / 1_000_000_000n;
    const whole = tenths / 10n;
    const frac = tenths % 10n;
    return `${sign}₹${whole.toString()}${frac > 0n ? `.${frac.toString()}` : ""}Cr`;
  }

  // 1 Lakh = 1,00,000 INR = 10,000,000 paise
  if (abs >= 10_000_000n) {
    const tenths = (abs * 10n + 5_000_000n) / 10_000_000n;
    const whole = tenths / 10n;
    const frac = tenths % 10n;
    return `${sign}₹${whole.toString()}${frac > 0n ? `.${frac.toString()}` : ""}L`;
  }

  // 1 Thousand = 1,000 INR = 100,000 paise
  if (abs >= 100_000n) {
    const tenths = (abs * 10n + 50_000n) / 100_000n;
    const whole = tenths / 10n;
    const frac = tenths % 10n;
    return `${sign}₹${whole.toString()}${frac > 0n ? `.${frac.toString()}` : ""}K`;
  }

  const wholeRupees = (abs / 100n).toString();
  return `${sign}₹${groupIndianDigits(wholeRupees)}`;
}

function formatShortDate(isoDate: string): string {
  return formatDateOnly(isoDate);
}

function toChartUnit(valuePaise: bigint, minPaise: bigint, spanPaise: bigint): number {
  if (spanPaise <= 0n) {
    return 50;
  }
  const basisPoints = ((valuePaise - minPaise) * 10000n) / spanPaise;
  return Number(basisPoints) / 100;
}

function formatNativeAmount(value: string, currency: string): string {
  const neg = value.startsWith("-");
  const unsigned = neg ? value.slice(1) : value;
  const [intPart, fracRaw = ""] = unsigned.split(".");
  const fracPart = fracRaw.slice(0, 2).padEnd(2, "0");
  return formatMoney(`${neg ? "-" : ""}${intPart}.${fracPart}`, currency);
}

/**
 * Valuation-vs-cost trajectory rendered with @visx primitives and exact BigInt paise coordinates (D-093, D-114).
 */
export function HoldingValuationChart({
  holdingName,
  currency,
  snapshots,
}: HoldingValuationChartProps) {
  const ordered = useMemo(
    () => [...snapshots].sort((a, b) => a.asOf.localeCompare(b.asOf)),
    [snapshots],
  );

  const [inspectedIdx, setInspectedIdx] = useState<number | null>(null);
  const activeIdx =
    inspectedIdx !== null && inspectedIdx >= 0 && inspectedIdx < ordered.length
      ? inspectedIdx
      : ordered.length - 1;
  const activePoint = ordered[activeIdx] ?? null;

  const innerWidth = CHART_WIDTH - MARGIN.left - MARGIN.right;
  const innerHeight = CHART_HEIGHT - MARGIN.top - MARGIN.bottom;

  const chartModel = useMemo(() => {
    if (ordered.length < 2) {
      return null;
    }

    const candidates: bigint[] = [];
    for (const point of ordered) {
      candidates.push(parsePaise(point.valueInr));
      if (point.costInr) {
        candidates.push(parsePaise(point.costInr));
      }
    }

    let rawMin = candidates[0] ?? 0n;
    let rawMax = candidates[0] ?? 0n;
    for (const val of candidates) {
      if (val < rawMin) {
        rawMin = val;
      }
      if (val > rawMax) {
        rawMax = val;
      }
    }

    const rawSpan = rawMax - rawMin;
    const pad = rawSpan > 0n ? rawSpan / 8n : rawMax > 0n ? rawMax / 10n : 10_000n;
    const domainMin = rawMin > pad ? rawMin - pad : 0n;
    const domainMax = rawMax + pad;
    const domainSpan = domainMax > domainMin ? domainMax - domainMin : 10_000n;

    const xScale = scalePoint<string>({
      domain: ordered.map((s) => `${s.id}:${s.asOf}`),
      range: [0, innerWidth],
      padding: 0.25,
    });

    const yScale = scaleLinear<number>({
      domain: [0, 100],
      range: [innerHeight, 0],
    });

    const points = ordered.map((snap, index) => {
      const valuePaise = parsePaise(snap.valueInr);
      const costPaise = snap.costInr ? parsePaise(snap.costInr) : null;
      const x = xScale(`${snap.id}:${snap.asOf}`) ?? 0;
      const y = yScale(toChartUnit(valuePaise, domainMin, domainSpan));
      const costY =
        costPaise !== null ? yScale(toChartUnit(costPaise, domainMin, domainSpan)) : null;
      return {
        index,
        snap,
        x,
        y,
        costY,
      };
    });

    const tickPercents = [0, 33.33, 66.67, 100];
    const yTickValues = tickPercents;
    const formatYTick = (unit: number) => {
      const scaled = BigInt(Math.round(unit * 100));
      const tickPaise = domainMin + (domainSpan * scaled) / 10000n;
      return formatAxisInrCompact(tickPaise);
    };

    const hasCostSeries = points.some((p) => p.costY !== null);
    const labelStep = ordered.length <= 6 ? 1 : Math.ceil(ordered.length / 5);

    return {
      xScale,
      yScale,
      points,
      yTickValues,
      formatYTick,
      hasCostSeries,
      labelStep,
    };
  }, [ordered, innerWidth, innerHeight]);

  if (!chartModel || !activePoint) {
    return null;
  }

  const activeCoords = chartModel.points[activeIdx];
  const costDelta =
    activePoint.costInr !== null
      ? subtractMoneyStrings(activePoint.valueInr, activePoint.costInr)
      : null;

  return (
    <section
      aria-label={`Valuation history for ${holdingName}`}
      className="flex flex-col gap-3 rounded-lg border border-border bg-card p-4"
    >
      <div className="flex flex-wrap items-start justify-between gap-3">
        <div className="min-w-0">
          <h3 className="text-sm font-medium text-foreground">Valuation trajectory</h3>
          <p className="mt-1 text-xs text-muted-foreground tabular-nums">
            {formatShortDate(activePoint.asOf)} · Value{" "}
            <span className="font-medium text-foreground">{formatInr(activePoint.valueInr)}</span>
            {currency !== "INR" ? ` (${formatNativeAmount(activePoint.value, currency)})` : ""}
            {activePoint.costInr ? ` · Cost ${formatInr(activePoint.costInr)}` : ""}
            {costDelta !== null ? (
              <span
                className={cn(
                  "ml-2 font-medium",
                  isNegativeMoney(costDelta) ? "text-destructive" : "text-positive",
                )}
              >
                {isNegativeMoney(costDelta) ? formatInr(costDelta) : `+${formatInr(costDelta)}`}
              </span>
            ) : null}
          </p>
        </div>

        <div className="flex flex-wrap items-center gap-4 text-xs text-muted-foreground">
          <span className="inline-flex items-center gap-2">
            <span
              aria-hidden="true"
              className="inline-block h-1 w-4 rounded-sm bg-primary"
            />
            Market value
          </span>
          {chartModel.hasCostSeries ? (
            <span className="inline-flex items-center gap-2">
              <span
                aria-hidden="true"
                className="inline-block h-1 w-4 rounded-sm border border-dashed border-muted-foreground"
              />
              Invested cost
            </span>
          ) : null}
        </div>
      </div>

      <svg
        viewBox={`0 0 ${CHART_WIDTH} ${CHART_HEIGHT}`}
        className="w-full"
        role="img"
        aria-label={`Valuation chart across ${ordered.length} statement snapshots`}
        onMouseLeave={() => setInspectedIdx(null)}
      >
        <Group left={MARGIN.left} top={MARGIN.top}>
          <GridRows
            scale={chartModel.yScale}
            width={innerWidth}
            tickValues={chartModel.yTickValues}
            stroke="var(--chart-grid)"
            strokeOpacity={0.5}
            strokeDasharray="2 4"
          />

          <AxisLeft
            scale={chartModel.yScale}
            tickValues={chartModel.yTickValues}
            tickFormat={(value) => chartModel.formatYTick(Number(value))}
            hideAxisLine
            hideTicks
            tickLabelProps={{
              fill: "var(--muted-foreground)",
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
            tickFormat={(key) => {
              const idx = ordered.findIndex((s) => `${s.id}:${s.asOf}` === String(key));
              if (idx < 0) {
                return "";
              }
              if (
                idx === 0 ||
                idx === ordered.length - 1 ||
                idx % chartModel.labelStep === 0
              ) {
                return formatShortDate(ordered[idx].asOf);
              }
              return "";
            }}
            tickLabelProps={{
              fill: "var(--muted-foreground)",
              fontSize: 11,
              textAnchor: "middle",
              dy: "0.75em",
            }}
          />

          {chartModel.hasCostSeries ? (
            <LinePath
              data={chartModel.points.filter((p) => p.costY !== null)}
              x={(p) => p.x}
              y={(p) => p.costY ?? 0}
              stroke="var(--muted-foreground)"
              strokeWidth={1.5}
              strokeDasharray="4 4"
            />
          ) : null}

          <LinePath
            data={chartModel.points}
            x={(p) => p.x}
            y={(p) => p.y}
            stroke="var(--chart-need)"
            strokeWidth={2}
          />

          {activeCoords ? (
            <line
              x1={activeCoords.x}
              x2={activeCoords.x}
              y1={0}
              y2={innerHeight}
              stroke="var(--border)"
              strokeWidth={1}
              strokeDasharray="3 3"
            />
          ) : null}

          {chartModel.points.map((point) => {
            const isActive = point.index === activeIdx;
            return (
              <g key={point.snap.id}>
                <circle
                  cx={point.x}
                  cy={point.y}
                  r={isActive ? 5 : 3.5}
                  fill={isActive ? "var(--chart-need)" : "var(--card)"}
                  stroke="var(--chart-need)"
                  strokeWidth={2}
                />
                <circle
                  cx={point.x}
                  cy={point.y}
                  r={14}
                  fill="transparent"
                  tabIndex={0}
                  role="button"
                  aria-label={`${formatShortDate(point.snap.asOf)}: ${formatInr(point.snap.valueInr)}`}
                  onMouseEnter={() => setInspectedIdx(point.index)}
                  onFocus={() => setInspectedIdx(point.index)}
                  onClick={() => setInspectedIdx(point.index)}
                  onKeyDown={(event) => {
                    if (event.key === "ArrowLeft") {
                      event.preventDefault();
                      setInspectedIdx((prev) => Math.max(0, (prev ?? activeIdx) - 1));
                    } else if (event.key === "ArrowRight") {
                      event.preventDefault();
                      setInspectedIdx((prev) =>
                        Math.min(ordered.length - 1, (prev ?? activeIdx) + 1),
                      );
                    }
                  }}
                />
              </g>
            );
          })}
        </Group>
      </svg>
    </section>
  );
}
