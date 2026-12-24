import { useEffect, useMemo, useState } from "react";
import { motion, useReducedMotion } from "motion/react";
import { formatInr, parsePaise, sumMoneyStrings } from "@/lib/money";
import { cn } from "@/lib/utils";
import { TT_DURATION_ACTION_S, TT_EASE } from "@/ui/motion-tokens";

type AllocationKey = "need" | "want" | "savings" | "unclassified" | "buffer";
type AllocationTone = "paper" | "vault";

interface AllocationSlice {
  key: AllocationKey;
  label: string;
  amount: string;
}

interface AllocationDotMatrixProps {
  incomeBase: string;
  need: string;
  want: string;
  savings: string;
  unclassified: string;
  tone?: AllocationTone;
  onSelectKey?: (key: AllocationKey) => void;
}

const TOTAL_DOTS = 50; // 10 columns x 5 rows; each note = 2%

const NOTE_WIDTH = 22;
const NOTE_HEIGHT = 14;
const NOTE_STEP_X = 26;
const NOTE_STEP_Y = 20;

const NOTE_FILL: Record<AllocationTone, Record<AllocationKey, string>> = {
  paper: {
    need: "var(--chart-need)",
    want: "var(--chart-want)",
    savings: "var(--chart-savings)",
    unclassified: "var(--chart-unclassified)",
    buffer: "var(--chart-empty)",
  },
  vault: {
    need: "var(--vault-chart-need)",
    want: "var(--vault-chart-want)",
    savings: "var(--vault-chart-savings)",
    unclassified: "var(--vault-chart-unclassified)",
    buffer: "var(--vault-chart-empty)",
  },
};

const NOTE_RING: Record<AllocationTone, string> = {
  paper: "var(--chart-empty-ring)",
  vault: "var(--vault-chart-empty-ring)",
};

const TONE_CLASSES: Record<
  AllocationTone,
  {
    container: string;
    body: string;
    list: string;
    title: string;
    counter: string;
    label: string;
    value: string;
    item: string;
    itemActive: string;
    focus: string;
  }
> = {
  paper: {
    container: "flex flex-col gap-3 rounded-xl border border-border bg-card p-4",
    body: "flex flex-col gap-4 sm:flex-row sm:items-center",
    list: "flex min-w-0 flex-1 flex-col gap-1 text-xs",
    title: "text-xs font-medium text-foreground",
    counter: "text-xs text-muted-foreground tabular-nums",
    label: "text-secondary-foreground",
    value: "text-foreground",
    item: "hover:bg-surface-raised",
    itemActive: "bg-surface-raised",
    focus: "focus-visible:ring-primary/30",
  },
  vault: {
    container: "flex flex-col gap-3",
    body: "flex flex-col gap-4",
    list: "grid min-w-0 grid-cols-2 gap-1 text-xs",
    title: "text-xs font-medium text-vault-foreground",
    counter: "text-xs text-vault-muted tabular-nums",
    label: "text-vault-muted",
    value: "text-vault-foreground",
    item: "hover:bg-vault-raised",
    itemActive: "bg-vault-raised",
    focus: "focus-visible:ring-vault-accent/60",
  },
};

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
* 10 x 5 grid of small banknotes; each note is 2% of the month's income base (D-116).
* `tone="vault"` is for use inside a VaultCard.
*/
export function AllocationDotMatrix({
  incomeBase,
  need,
  want,
  savings,
  unclassified,
  tone = "paper",
  onSelectKey,
}: AllocationDotMatrixProps) {
  const reducedMotion = useReducedMotion();
  const [entered, setEntered] = useState(Boolean(reducedMotion));
  const [hoveredKey, setHoveredKey] = useState<string | null>(null);
  const toneClasses = TONE_CLASSES[tone];
  const fills = NOTE_FILL[tone];
  const ring = NOTE_RING[tone];

  useEffect(() => {
    if (reducedMotion) {
      setEntered(true);
      return;
    }
    const timer = window.setTimeout(() => setEntered(true), 220);
    return () => window.clearTimeout(timer);
  }, [reducedMotion]);

  const { slices, percents, notes, denominatorPaise, hasIncome } = useMemo(() => {
    const incomePaise = parsePaise(incomeBase);
    const allocatedPaise = parsePaise(sumMoneyStrings([need, want, savings, unclassified]));
    const denom = incomePaise > allocatedPaise ? incomePaise : allocatedPaise;
    const bufferPaise = denom > allocatedPaise ? denom - allocatedPaise : 0n;

    const intPart = (bufferPaise / 100n).toString();
    const fracPart = (bufferPaise % 100n).toString().padStart(2, "0");
    const bufferStr = `${intPart}.${fracPart}`;
    const bufferLabel = incomePaise > 0n ? "Unspent" : "Unused";

    const list: AllocationSlice[] = [
      { key: "need", label: "Need", amount: need },
      { key: "want", label: "Want", amount: want },
      { key: "savings", label: "Savings", amount: savings },
      { key: "unclassified", label: "Unlabelled", amount: unclassified },
      { key: "buffer", label: bufferLabel, amount: bufferStr },
    ];

    const { dotCounts, percents: pcts } = apportionDots(list, denom);
    const flat: AllocationKey[] = [];
    list.forEach((slice, idx) => {
      for (let i = 0; i < dotCounts[idx]; i += 1) {
        flat.push(slice.key);
      }
    });
    while (flat.length < TOTAL_DOTS) {
      flat.push("buffer");
    }

    return {
      slices: list,
      percents: pcts,
      notes: flat.slice(0, TOTAL_DOTS),
      denominatorPaise: denom,
      hasIncome: denom > 0n,
    };
  }, [incomeBase, need, want, savings, unclassified]);

  return (
    <div
      className={toneClasses.container}
      aria-label="Income allocation (each note is 2%)"
      onMouseLeave={() => setHoveredKey(null)}
    >
      <div className="flex items-center justify-between gap-2">
        <span className={toneClasses.title}>Allocation grid</span>
        <span className={toneClasses.counter}>50 notes · each 2%</span>
      </div>

      <div className={toneClasses.body}>
        <svg
          width="258"
          height="96"
          viewBox="0 0 258 96"
          className="w-full max-w-64 shrink-0"
          role="img"
          aria-label={
            hasIncome
              ? `Allocation across 50 notes: ${slices.map((s, i) => `${s.label} ${percents[i]}%`).join(", ")}`
              : "No income or spending recorded for this month"
          }
        >
          {notes.map((key, idx) => {
            const col = idx % 10;
            const row = Math.floor(idx / 10);
            const x = 1 + col * NOTE_STEP_X;
            const y = 1 + row * NOTE_STEP_Y;
            const dimmed = hoveredKey !== null && hoveredKey !== key;
            const highlighted = hoveredKey !== null && hoveredKey === key;
            const isBuffer = key === "buffer";
            const staggerDelay = reducedMotion || entered ? 0 : Math.min((col + row) * 0.012, 0.16);
            return (
              <motion.rect
                key={idx}
                x={x}
                y={y}
                width={NOTE_WIDTH}
                height={NOTE_HEIGHT}
                rx={3}
                fill={fills[key]}
                stroke={isBuffer ? ring : "none"}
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
                style={{ transformOrigin: `${x + NOTE_WIDTH / 2}px ${y + NOTE_HEIGHT / 2}px` }}
              />
            );
          })}
        </svg>

        <ul className={toneClasses.list}>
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
                    "tt-transition-action flex w-full items-center justify-between gap-2 rounded-sm px-2 py-1 text-left outline-none focus-visible:ring-2",
                    toneClasses.focus,
                    active ? toneClasses.itemActive : toneClasses.item,
                    dimmed && "tt-focus-dim",
                  )}
                >
                  <span className={cn("flex min-w-0 items-center gap-2", toneClasses.label)}>
                    <svg width="12" height="8" viewBox="0 0 12 8" aria-hidden="true" className="shrink-0">
                      <rect
                        x="0.5"
                        y="0.5"
                        width="11"
                        height="7"
                        rx="2"
                        fill={fills[slice.key]}
                        stroke={slice.key === "buffer" ? ring : "none"}
                        strokeWidth={slice.key === "buffer" ? 1 : 0}
                      />
                    </svg>
                    <span className="truncate">{slice.label}</span>
                  </span>
                  <span className={cn("shrink-0 font-medium tabular-nums", toneClasses.value)}>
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
