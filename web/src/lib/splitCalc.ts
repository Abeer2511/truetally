import { formatPaise } from "./money";

/**
 * Exact integer split calculators using BigInt so allocations always sum to the exact total
 * with zero floating-point drift (D-093).
 */
export function allocateEqualPaise(totalPaise: bigint, count: number): bigint[] {
  if (count <= 0) {
    return [];
  }

  const absTotal = totalPaise < 0n ? -totalPaise : totalPaise;
  const sign = totalPaise < 0n ? -1n : 1n;
  const n = BigInt(count);
  const base = absTotal / n;
  const remainder = absTotal % n;

  return Array.from({ length: count }, (_, idx) => {
    const extra = BigInt(idx) < remainder ? 1n : 0n;
    return sign * (base + extra);
  });
}

/**
 * Allocates totalPaise proportionally to positive BigInt weights (e.g. percentages in basis points
 * or arbitrary ratio numbers like 2 : 1 : 1) using largest-remainder rounding.
 */
export function allocateByWeightsPaise(totalPaise: bigint, weights: readonly bigint[]): bigint[] {
  if (weights.length === 0) {
    return [];
  }

  const totalWeight = weights.reduce((acc, w) => acc + w, 0n);
  if (totalWeight <= 0n || weights.some((w) => w <= 0n)) {
    throw new Error("All split weights must be positive.");
  }

  const absTotal = totalPaise < 0n ? -totalPaise : totalPaise;
  const sign = totalPaise < 0n ? -1n : 1n;

  const floors: bigint[] = [];
  const remainders: Array<{ remainder: bigint; index: number }> = [];
  let assigned = 0n;

  for (let i = 0; i < weights.length; i += 1) {
    const numerator = absTotal * weights[i];
    const floor = numerator / totalWeight;
    const rem = numerator % totalWeight;
    floors.push(floor);
    remainders.push({ remainder: rem, index: i });
    assigned += floor;
  }

  const leftover = absTotal - assigned;
  remainders.sort((a, b) => {
    if (b.remainder > a.remainder) {
      return 1;
    }
    if (b.remainder < a.remainder) {
      return -1;
    }
    return a.index - b.index;
  });

  for (let i = 0; BigInt(i) < leftover; i += 1) {
    floors[remainders[i].index] += 1n;
  }

  return floors.map((p) => sign * p);
}

/**
 * Parses a positive decimal weight/percentage string into scaled BigInt hundredths (e.g. "20.5" -> 2050n).
 */
export function parseScaledHundredths(raw: string): bigint | null {
  const cleaned = raw.trim().replace(/%$/, "").trim();
  if (!/^\d+(?:\.\d{1,2})?$/.test(cleaned)) {
    return null;
  }

  const dot = cleaned.indexOf(".");
  if (dot === -1) {
    const val = BigInt(cleaned) * 100n;
    return val > 0n ? val : null;
  }

  const intPart = cleaned.slice(0, dot);
  const fracPart = cleaned.slice(dot + 1).padEnd(2, "0");
  const val = BigInt(intPart) * 100n + BigInt(fracPart);
  return val > 0n ? val : null;
}

export function formatHundredthsAsPercent(scaled: bigint): string {
  const intPart = (scaled / 100n).toString();
  const fracPart = (scaled % 100n).toString().padStart(2, "0");
  return `${intPart}.${fracPart}`;
}

export function splitMoneyEqualStrings(totalPaise: bigint, count: number): string[] {
  return allocateEqualPaise(totalPaise, count).map(formatPaise);
}
