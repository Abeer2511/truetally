import { useState } from "react";
import { Calculator } from "lucide-react";
import { formatPaise } from "@/lib/money";
import {
  allocateByWeightsPaise,
  allocateEqualPaise,
  formatHundredthsAsPercent,
  parseScaledHundredths,
} from "@/lib/splitCalc";
import { Button } from "@/ui/button";

export function SplitCalculatorBar({
  mode,
  totalPaise,
  rowCount,
  onApplyValues,
}: {
  /** "fixed" outputs rupee decimal strings (e.g. "100.00"); "percent" outputs percent strings (e.g. "20.00"). */
  mode: "fixed" | "percent";
  totalPaise: bigint;
  rowCount: number;
  onApplyValues: (values: string[]) => void;
}) {
  const [ratioInput, setRatioInput] = useState("");
  const [calcError, setCalcError] = useState<string | null>(null);

  const canDivide = rowCount > 0 && (mode === "percent" || totalPaise > 0n);

  function handleEqualSplit() {
    setCalcError(null);
    if (!canDivide) {
      return;
    }

    if (mode === "percent") {
      const shares = allocateEqualPaise(10_000n, rowCount);
      onApplyValues(shares.map(formatHundredthsAsPercent));
      return;
    }

    const amounts = allocateEqualPaise(totalPaise, rowCount);
    onApplyValues(amounts.map(formatPaise));
  }

  function handleApplyRatios() {
    setCalcError(null);
    if (!canDivide) {
      return;
    }

    const tokens = ratioInput
      .split(/[,:/\s]+/)
      .map((t) => t.trim())
      .filter((t) => t.length > 0);

    if (tokens.length !== rowCount) {
      setCalcError(`Enter ${rowCount} numbers separated by commas or colons (for example ${Array(rowCount).fill("1").join(", ")}).`);
      return;
    }

    const weights: bigint[] = [];
    for (const token of tokens) {
      const parsed = parseScaledHundredths(token);
      if (parsed === null) {
        setCalcError("Each share or percentage must be a positive number (up to 2 decimal places).");
        return;
      }
      weights.push(parsed);
    }

    if (mode === "percent") {
      const shares = allocateByWeightsPaise(10_000n, weights);
      onApplyValues(shares.map(formatHundredthsAsPercent));
      return;
    }

    const amounts = allocateByWeightsPaise(totalPaise, weights);
    onApplyValues(amounts.map(formatPaise));
  }

  return (
    <div className="flex flex-col gap-2 rounded-md border border-border bg-surface-raised p-2.5">
      <div className="flex flex-wrap items-center gap-2">
        <span className="inline-flex items-center gap-1.5 text-xs font-medium text-foreground">
          <Calculator className="size-icon-sm text-primary" aria-hidden="true" />
          Split helper
        </span>
        <Button
          type="button"
          size="sm"
          variant="outline"
          disabled={!canDivide}
          onClick={handleEqualSplit}
        >
          Equal ÷ {rowCount}
        </Button>
        <input
          type="text"
          aria-label="Custom split ratios or percentages"
          value={ratioInput}
          onChange={(e) => {
            setRatioInput(e.target.value);
            if (calcError) {
              setCalcError(null);
            }
          }}
          placeholder={`Shares or % (e.g. ${Array.from({ length: Math.min(rowCount, 3) }, (_, i) => (i === 0 ? "2" : "1")).join(":")}${rowCount > 3 ? ":..." : ""})`}
          className="h-8 min-w-44 flex-1 rounded-md border border-input bg-background px-2 text-xs text-foreground placeholder:text-muted-foreground"
        />
        <Button
          type="button"
          size="sm"
          variant="outline"
          disabled={!canDivide || ratioInput.trim().length === 0}
          onClick={handleApplyRatios}
        >
          Apply shares
        </Button>
      </div>
      {calcError ? (
        <p className="text-xs text-destructive" role="alert">
          {calcError}
        </p>
      ) : null}
    </div>
  );
}
