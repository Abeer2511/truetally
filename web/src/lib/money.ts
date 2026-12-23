const MONEY_STRING_PATTERN = /^-?\d{1,16}(?:\.\d{2})?$/;

export interface FormatMoneyOptions {
  /** When false, omits ".00" when fractional digits are zero while preserving non-zero decimals. */
  decimals?: boolean;
}

interface ParsedMoneyParts {
  negative: boolean;
  intPart: string;
  fracPart: string;
  isZero: boolean;
}

function parseMoneyParts(value: string): ParsedMoneyParts {
  if (typeof value !== "string" || !MONEY_STRING_PATTERN.test(value)) {
    throw new Error(`Invalid decimal money string: "${String(value)}"`);
  }

  const negative = value.startsWith("-");
  const unsigned = negative ? value.slice(1) : value;
  const dotIndex = unsigned.indexOf(".");
  const rawInt = dotIndex === -1 ? unsigned : unsigned.slice(0, dotIndex);
  const fracPart = dotIndex === -1 ? "00" : unsigned.slice(dotIndex + 1);
  const intPart = rawInt.replace(/^0+(?=\d)/, "");
  const isZero = intPart === "0" && fracPart === "00";

  return {
    negative: negative && !isZero,
    intPart,
    fracPart,
    isZero,
  };
}

export function groupIndianDigits(intPart: string): string {
  if (intPart.length <= 3) {
    return intPart;
  }

  const lastThree = intPart.slice(-3);
  const leading = intPart.slice(0, -3);
  const groupedLeading = leading.replace(/\B(?=(\d{2})+(?!\d))/g, ",");
  return `${groupedLeading},${lastThree}`;
}

export function groupInternationalDigits(intPart: string): string {
  return intPart.replace(/\B(?=(\d{3})+(?!\d))/g, ",");
}

export function formatGroupedIntegerDigits(rawDigits: string, currency = "INR"): string {
  if (!rawDigits) {
    return "";
  }
  const normalized = rawDigits.replace(/^0+(?=\d)/, "");
  return currency === "INR"
    ? groupIndianDigits(normalized)
    : groupInternationalDigits(normalized);
}

export function isValidMoneyString(value: string): boolean {
  return typeof value === "string" && MONEY_STRING_PATTERN.test(value);
}

export function isZeroMoney(value: string): boolean {
  return parseMoneyParts(value).isZero;
}

export function isNegativeMoney(value: string): boolean {
  return parseMoneyParts(value).negative;
}

/**
 * Parses a decimal money string into exact signed integer minor units (paise) using BigInt.
 * Never converts money to a JavaScript number (D-093).
 */
export function parsePaise(value: string): bigint {
  const { negative, intPart, fracPart, isZero } = parseMoneyParts(value);
  if (isZero) {
    return 0n;
  }

  const magnitude = BigInt(intPart) * 100n + BigInt(fracPart);
  return negative ? -magnitude : magnitude;
}

/**
 * Formats an exact signed integer minor-unit (paise) value as a two-decimal API money string.
 */
export function formatPaise(paise: bigint): string {
  if (paise === 0n) {
    return "0.00";
  }

  const negative = paise < 0n;
  const abs = negative ? -paise : paise;
  const intPart = (abs / 100n).toString();
  const fracPart = (abs % 100n).toString().padStart(2, "0");
  return `${negative ? "-" : ""}${intPart}.${fracPart}`;
}

export function sumMoneyStrings(values: readonly string[]): string {
  let total = 0n;
  for (const value of values) {
    total += parsePaise(value);
  }
  return formatPaise(total);
}

export function subtractMoneyStrings(left: string, right: string): string {
  return formatPaise(parsePaise(left) - parsePaise(right));
}

export function compareMoneyStrings(left: string, right: string): number {
  const diff = parsePaise(left) - parsePaise(right);
  if (diff < 0n) {
    return -1;
  }
  if (diff > 0n) {
    return 1;
  }
  return 0;
}

/**
 * Computes a normalized 0..100 chart scale value from two exact money strings using BigInt.
 */
export function moneyToChartPercent(value: string, maxPositive: string): number {
  const v = parsePaise(value);
  const max = parsePaise(maxPositive);
  if (v <= 0n || max <= 0n) {
    return 0;
  }

  const clamped = v > max ? max : v;
  const basisPoints = (clamped * 10000n) / max;
  return Number(basisPoints) / 100;
}

export function formatSharePercent(share: number): string {
  const pct = Math.max(0, Math.min(1, share)) * 100;
  if (pct === 0 || pct >= 10) {
    return `${Math.round(pct)}%`;
  }
  return `${pct.toFixed(1)}%`;
}

/**
 * Formats a decimal money string in Indian numbering grouping with the rupee symbol (₹).
 * Never converts money to a JavaScript number (D-093).
 */
export function formatInr(amount: string, options?: FormatMoneyOptions): string {
  const { negative, intPart, fracPart } = parseMoneyParts(amount);
  const groupedInt = groupIndianDigits(intPart);
  const showDecimals = options?.decimals !== false || fracPart !== "00";
  const sign = negative ? "-" : "";
  return showDecimals
    ? `${sign}₹${groupedInt}.${fracPart}`
    : `${sign}₹${groupedInt}`;
}

/**
 * Formats a decimal money string according to its currency code without JavaScript number arithmetic.
 */
export function formatMoney(
  amount: string,
  currency = "INR",
  options?: FormatMoneyOptions,
): string {
  if (currency === "INR") {
    return formatInr(amount, options);
  }

  const { negative, intPart, fracPart } = parseMoneyParts(amount);
  const groupedInt = groupInternationalDigits(intPart);
  const showDecimals = options?.decimals !== false || fracPart !== "00";
  const suffix = showDecimals ? `.${fracPart}` : "";
  const sign = negative ? "-" : "";

  if (currency === "USD") {
    return `${sign}$${groupedInt}${suffix}`;
  }

  return `${sign}${currency} ${groupedInt}${suffix}`;
}

export function formatMoneyOrDash(
  amount: string | null | undefined,
  currency = "INR",
  options?: FormatMoneyOptions,
): string {
  if (amount === null || amount === undefined) {
    return "—";
  }

  return formatMoney(amount, currency, options);
}

const INPUT_MONEY_PATTERN = /^(-)?(\d{1,16})(?:\.(\d{1,2}))?$/;

/**
 * Normalizes a user-entered decimal money string to a canonical two-decimal API string
 * using BigInt (never JS float arithmetic). Returns null when invalid.
 */
export function normalizeMoneyInput(
  raw: string,
  options: { allowNegative?: boolean } = {},
): string | null {
  const trimmed = raw.trim();
  const match = INPUT_MONEY_PATTERN.exec(trimmed);
  if (!match) {
    return null;
  }

  const isNeg = Boolean(match[1]);
  if (isNeg && options.allowNegative === false) {
    return null;
  }

  const intPart = match[2];
  const fracPart = (match[3] ?? "").padEnd(2, "0");
  const normalized = `${isNeg ? "-" : ""}${intPart}.${fracPart}`;
  return formatPaise(parsePaise(normalized));
}

export function negateMoneyString(value: string): string {
  return formatPaise(-parsePaise(value));
}

export function absMoneyString(value: string): string {
  const paise = parsePaise(value);
  return formatPaise(paise < 0n ? -paise : paise);
}
