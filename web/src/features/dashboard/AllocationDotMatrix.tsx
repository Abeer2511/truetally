import { useEffect, useMemo, useState } from "react";
import { motion, useReducedMotion } from "motion/react";
import { formatInr, parsePaise, sumMoneyStrings } from "@/lib/money";
import { cn } from "@/lib/utils";
import { TT_DURATION_ACTION_S, TT_EASE } from "@/ui/motion-tokens";

interface AllocationSlice {
  key: "need" | "want" | "savings" | "unclassified" | "buffer";
  label: string;
  amount: string;
  colorVar: string;
  patternId?: string;
}

interface AllocationDotMatrixProps {
  incomeBase: string;
  need: string;
  want: string;
  savings: string;
  unclassified: string;
  onSelectKey?: (key: "need" | "want" | "savings" | "unclassified" | "buffer") => void;
}

const TOTAL_DOTS = 50; // 10 cols x 5 rows; each dot = 2%

function apportionDots(
  slices: AllocationSlice[],
  totalPaise: bigint,
): { dotCounts: number[]; percents: number[] } {
  if (totalPaise <= 0n) {
    return {
      dotCounts: slices.map(() => 0),
      percents: slices.map(() => 0),
    };
  }

  const apportion = (targetTotal: number) => {
    const raw = slices.map((slice, index) => {
      const p = parsePaise(slice.amount);
      const positive = p > 0n ? p : 0n;
      const scaled = positive * BigInt(targetTotal);
      const floor = Number(scaled / totalPaise);
      const remainder = scaled % totalPaise;
      return { index, floor, remainder };
    });

    const used = raw.reduce((acc, item) => acc + item.floor, 0);
    let remaining = Math.max(0, targetTotal - used);
    const byRemainder = [...raw].sort((a, b) =>
      a.remainder === b.remainder ? a.index - b.index : a.remainder > b.remainder ? -1 : 1,
    );

    const counts = raw.map((item) => item.floor);
    for (let i = 0; i < byRemainder.length && remaining > 0; i += 1) {
      if (byRemainder[i].remainder > 0n) {
        counts[byRemainder[i].index] += 1;
        remaining -= 1;
      }
    }
    return counts;
  };

  return {
    dotCounts: apportion(TOTAL_DOTS),
    percents: apportion(100),
  };
}

/**
 * Large, high-contrast 10x5 dot matrix where each dot encodes 2% of the month's income base.
 * Uses distinct colors + diagonal hatch patterns (D-093, D-111).
 */
export function AllocationDotMatrix({
  incomeBase,
  need,
  want,
  savings,
  unclassified,
  onSelectKey,
}: AllocationDotMatrixProps) {
  const reducedMotion = useReducedMotion();
  const [entered, setEntered] = useState(Boolean(reducedMotion));
  const [hoveredKey, setHoveredKey] = useState<string | null>(null);

  useEffect(() => {
    if (reducedMotion) {
      setEntered(true);
      return;
    }
    const timer = window.setTimeout(() => setEntered(true), 220);
    return () => window.clearTimeout(timer);
  }, [reducedMotion]);

  const { slices, percents, dots, denominatorPaise, hasIncome } = useMemo(() => {
    const incomePaise = parsePaise(incomeBase);
    const allocatedPaise = parsePaise(sumMoneyStrings([need, want, savings, unclassified]));
    const denom = incomePaise > allocatedPaise ? incomePaise : allocatedPaise;
    const bufferPaise = denom > allocatedPaise ? denom - allocatedPaise : 0n;

    const intPart = (bufferPaise / 100n).toString();
    const fracPart = (bufferPaise % 100n).toString().padStart(2, "0");
    const bufferStr = `${intPart}.${fracPart}`;

    const list: AllocationSlice[] = [
      { key: "need", label: "Need", amount: need, colorVar: "var(--chart-need)" },
      {
        key: "want",
        label: "Want",
        amount: want,
        colorVar: "var(--chart-want)",
        patternId: "tt-dot-want-hatch",
      },
      {
        key: "savings",
        label: "Savings",
        amount: savings,
        colorVar: "var(--chart-savings)",
        patternId: "tt-dot-savings-hatch",
      },
      {
        key: "unclassified",
        label: "Unlabelled",
        amount: unclassified,
        colorVar: "var(--chart-unclassified)",
      },
      {
        key: "buffer",
        label: incomePaise > 0n ? "Unspent" : "Unused",
        amount: bufferStr,
        colorVar: "var(--chart-empty)",
      },
    ];

    const { dotCounts, percents: pcts } = apportionDots(list, denom);
    const flat: Array<{
      key: AllocationSlice["key"];
      colorVar: string;
      patternId?: string;
      label: string;
    }> = [];
    list.forEach((slice, idx) => {
      for (let i = 0; i < dotCounts[idx]; i += 1) {
        flat.push({
          key: slice.key,
          colorVar: slice.colorVar,
          patternId: slice.patternId,
          label: slice.label,
        });
      }
    });
    while (flat.length < TOTAL_DOTS) {
      flat.push({
        key: "buffer",
        colorVar: "var(--chart-empty)",
        label: incomePaise > 0n ? "Unspent" : "Unused",
      });
    }

    return {
      slices: list,
      percents: pcts,
      dots: flat.slice(0, TOTAL_DOTS),
      denominatorPaise: denom,
      hasIncome: denom > 0n,
    };
  }, [incomeBase, need, want, savings, unclassified]);

  return (
    <div
      className="flex flex-col gap-3 rounded-xl border border-border bg-card p-4"
      aria-label="Income allocation matrix (each dot equals 2%)"
      onMouseLeave={() => setHoveredKey(null)}
    >
      <div className="flex items-center justify-between gap-2">
        <span className="text-xs font-medium text-foreground">Allocation grid</span>
        <span className="text-xs text-muted-foreground tabular-nums">50 dots · 1 dot = 2%</span>
      </div>

      <div className="flex flex-col gap-4 sm:flex-row sm:items-center">
        <svg
          width="224"
          height="112"
          viewBox="0 0 224 112"
          className="w-full max-w-64 shrink-0"
          role="img"
          aria-label={
            hasIncome
              ? `Allocation across 50 dots: ${slices.map((s, i) => `${s.label} ${percents[i]}%`).join(", ")}`
              : "No income or spending recorded for this month"
          }
        >
          <defs>
            <pattern
              id="tt-dot-want-hatch"
              width="6"
              height="6"
              patternUnits="userSpaceOnUse"
              patternTransform="rotate(45)"
            >
              <rect width="6" height="6" fill="var(--chart-want)" />
              <line x1="0" y1="0" x2="0" y2="6" stroke="var(--card)" strokeWidth="2" opacity="0.32" />
            </pattern>
            <pattern
              id="tt-dot-savings-hatch"
              width="6"
              height="6"
              patternUnits="userSpaceOnUse"
              patternTransform="rotate(-45)"
            >
              <rect width="6" height="6" fill="var(--chart-savings)" />
              <line x1="0" y1="0" x2="0" y2="6" stroke="var(--card)" strokeWidth="2" opacity="0.30" />
            </pattern>
          </defs>

          {dots.map((dot, idx) => {
            const col = idx % 10;
            const row = Math.floor(idx / 10);
            const cx = 12 + col * 22;
            const cy = 12 + row * 22;
            const dimmed = hoveredKey !== null && hoveredKey !== dot.key;
            const highlighted = hoveredKey !== null && hoveredKey === dot.key;
            const isBuffer = dot.key === "buffer";
            const staggerDelay = reducedMotion || entered ? 0 : Math.min((col + row) * 0.012, 0.16);
            return (
              <motion.circle
                key={idx}
                cx={cx}
                cy={cy}
                r={8.5}
                fill={dot.patternId ? `url(#${dot.patternId})` : dot.colorVar}
                stroke={isBuffer ? "var(--chart-empty-ring)" : "none"}
                strokeWidth={isBuffer ? 1 : 0}
                initial={reducedMotion ? false : { opacity: 0, scale: 0.65 }}
                animate={{
                  opacity: dimmed ? 0.25 : 1,
                  scale: highlighted ? 1.06 : 1,
                }}
                transition={{
                  duration: reducedMotion ? 0 : TT_DURATION_ACTION_S,
                  delay: staggerDelay,
                  ease: TT_EASE,
                }}
                style={{ transformOrigin: `${cx}px ${cy}px` }}
              />
            );
          })}
        </svg>

        <ul className="flex min-w-0 flex-1 flex-col gap-1 text-xs">
          {slices.map((slice, idx) => {
            const active = hoveredKey === slice.key;
            const dimmed = hoveredKey !== null && !active;
            const pct = denominatorPaise > 0n ? percents[idx] : 0;
            return (
              <li key={slice.key}>
                <button
                  type="button"
                  onMouseEnter={() => setHoveredKey(slice.key)}
                  onFocus={() => setHoveredKey(slice.key)}
                  onBlur={() => setHoveredKey(null)}
                  onClick={() => onSelectKey?.(slice.key)}
                  className={cn(
                    "tt-transition-action flex w-full items-center justify-between gap-2 rounded-sm px-2 py-1 text-left outline-none focus-visible:ring-2 focus-visible:ring-primary/30",
                    active ? "bg-surface-raised" : "hover:bg-surface-raised",
                    dimmed && "tt-focus-dim",
                  )}
                >
                  <span className="flex min-w-0 items-center gap-2 text-secondary-foreground">
                    <svg width="10" height="10" aria-hidden="true" className="shrink-0">
                      <circle
                        cx="5"
                        cy="5"
                        r="4.2"
                        fill={slice.colorVar}
                        stroke={slice.key === "buffer" ? "var(--chart-empty-ring)" : "none"}
                        strokeWidth={slice.key === "buffer" ? 1 : 0}
                      />
                    </svg>
                    <span className="truncate">{slice.label}</span>
                  </span>
                  <span className="shrink-0 font-medium text-foreground tabular-nums">
                    {pct}%
                    <span className="sr-only"> ({formatInr(slice.amount)})</span>
                  </span>
                </button>
              </li>
            );
          })}
        </ul>
      </div>
    </div>
  );
}
