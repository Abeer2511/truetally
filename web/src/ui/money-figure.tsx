import { cn } from "@/lib/utils";

const MONEY_PATTERN = /^([-+]?)(₹?)([\d,]+)(\.\d+)?$/;

const SIZE_CLASSES = {
  vault: "text-banknote font-medium",
  hero: "text-hero font-medium",
  figure: "text-figure font-medium",
} as const;

export type MoneyFigureSize = keyof typeof SIZE_CLASSES;

interface MoneyFigureProps {
  /** An already formatted string, for example the output of `formatInr`. */
  value: string;
  size?: MoneyFigureSize;
  className?: string;
}

/** Displays a formatted rupee amount like a banknote denomination. Never does maths. */
export function MoneyFigure({ value, size = "figure", className }: MoneyFigureProps) {
  const classes = cn("tt-money block", SIZE_CLASSES[size], className);
  const match = MONEY_PATTERN.exec(value);

  if (!match) {
    return (
      <span data-slot="money-figure" data-size={size} className={classes}>
        {value}
      </span>
    );
  }

  const [, sign, currency, integer, fraction] = match;

  return (
    <span data-slot="money-figure" data-size={size} className={classes}>
      <span className="sr-only">{value}</span>
      <span aria-hidden="true">
        {sign ? <span className="tt-money-sign">{sign === "-" ? "−" : "+"}</span> : null}
        {currency ? <span className="tt-money-currency">{currency}</span> : null}
        {integer}
        {fraction ? <span className="tt-money-paise">{fraction}</span> : null}
      </span>
    </span>
  );
}
