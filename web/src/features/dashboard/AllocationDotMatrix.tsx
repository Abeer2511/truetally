import { useMemo, useState } from "react";
import { formatInr, parsePaise, sumMoneyStrings } from "@/lib/money";
import { cn } from "@/lib/utils";

interface AllocationSlice {
  key: "need" | "want" | "savings" | "unclassified" | "buffer";
  label: string;
  amount: string;
  colorVar: string;
}

interface AllocationDotMatrixProps {
  incomeBase: string;
  need: string;
  want: string;
  savings: string;
  unclassified: string;
  onSelectKey?: (key: "need" | "want" | "savings" | "unclassified" | "buffer") => void;
}

function apportionDots(slices: AllocationSlice[], totalPaise: bigint): number[] {
  if (totalPaise <= 0n) {
    return slices.map(() => 0);
  }

  const raw = slices.map((slice, index) => {
    const p = parsePaise(slice.amount);
    const positive = p > 0n ? p : 0n;
    const scaled = positive * 100n;
    const floor = Number(scaled / totalPaise);
    const remainder = scaled % totalPaise;
    return { index, floor, remainder };
  });

  const used = raw.reduce((acc, item) => acc + item.floor, 0);
  let remaining = Math.max(0, 100 - used);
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
}

/**
 * Data-bearing 10x10 dot matrix where each dot encodes 1% of the month's income base.
 * Derived strictly from BigInt paise arithmetic (D-093).
 */
export function AllocationDotMatrix({
  incomeBase,
  need,
  want,
  savings,
  unclassified,
  onSelectKey,
}: AllocationDotMatrixProps) {
  const [hoveredKey, setHoveredKey] = useState<string | null>(null);

  const { slices, counts, dots, denominatorPaise, hasIncome } = useMemo(() => {
    const incomePaise = parsePaise(incomeBase);
    const allocatedPaise = parsePaise(sumMoneyStrings([need, want, savings, unclassified]));
    const denom = incomePaise > allocatedPaise ? incomePaise : allocatedPaise;
    const bufferPaise = denom > allocatedPaise ? denom - allocatedPaise : 0n;

    const intPart = (bufferPaise / 100n).toString();
    const fracPart = (bufferPaise % 100n).toString().padStart(2, "0");
    const bufferStr = `${intPart}.${fracPart}`;

    const list: AllocationSlice[] = [
      { key: "need", label: "Need", amount: need, colorVar: "var(--primary)" },
      { key: "want", label: "Want", amount: want, colorVar: "var(--info)" },
      { key: "savings", label: "Savings", amount: savings, colorVar: "var(--positive)" },
      { key: "unclassified", label: "Unlabelled", amount: unclassified, colorVar: "var(--warning)" },
      { key: "buffer", label: incomePaise > 0n ? "Unspent" : "Open", amount: bufferStr, colorVar: "var(--border)" },
    ];

    const dotCounts = apportionDots(list, denom);
    const flat: Array<{ key: AllocationSlice["key"]; colorVar: string; label: string }> = [];
    list.forEach((slice, idx) => {
      for (let i = 0; i < dotCounts[idx]; i += 1) {
        flat.push({ key: slice.key, colorVar: slice.colorVar, label: slice.label });
      }
    });
    while (flat.length < 100) {
      flat.push({ key: "buffer", colorVar: "var(--border)", label: "Open" });
    }

    return {
      slices: list,
      counts: dotCounts,
      dots: flat.slice(0, 100),
      denominatorPaise: denom,
      hasIncome: denom > 0n,
    };
  }, [incomeBase, need, want, savings, unclassified]);

  return (
    <div
      className="flex flex-col gap-3 rounded-lg border border-border bg-surface-raised p-4"
      aria-label="Income allocation matrix (each dot equals 1%)"
      onMouseLeave={() => setHoveredKey(null)}
    >
      <div className="flex items-center justify-between gap-2">
        <span className="text-xs font-medium text-foreground">Allocation grid</span>
        <span className="text-xs text-muted-foreground tabular-nums">1 dot = 1%</span>
      </div>

      <div className="flex items-center gap-4">
        <svg
          width="116"
          height="116"
          viewBox="0 0 116 116"
          className="shrink-0"
          role="img"
          aria-label={
            hasIncome
              ? `Allocation across 100 dots: ${slices.map((s, i) => `${s.label} ${counts[i]}%`).join(", ")}`
              : "No income or spending recorded for this month"
          }
        >
          {dots.map((dot, idx) => {
            const col = idx % 10;
            const row = Math.floor(idx / 10);
            const cx = 6 + col * 11.5;
            const cy = 6 + row * 11.5;
            const dimmed = hoveredKey !== null && hoveredKey !== dot.key;
            return (
              <circle
                key={idx}
                cx={cx}
                cy={cy}
                r={3.5}
                fill={dot.colorVar}
                opacity={dimmed ? 0.25 : 1}
                className="tt-transition-action"
              />
            );
          })}
        </svg>

        <ul className="flex min-w-0 flex-1 flex-col gap-1 text-xs">
          {slices.map((slice, idx) => {
            const active = hoveredKey === slice.key;
            const dimmed = hoveredKey !== null && !active;
            const pct = denominatorPaise > 0n ? counts[idx] : 0;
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
                    active ? "bg-card" : "hover:bg-card",
                    dimmed && "tt-focus-dim",
                  )}
                >
                  <span className="flex min-w-0 items-center gap-2 text-secondary-foreground">
                    <svg width="8" height="8" aria-hidden="true" className="shrink-0">
                      <circle cx="4" cy="4" r="4" fill={slice.colorVar} />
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
