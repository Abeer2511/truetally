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

function groupIndianDigits(intPart: string): string {
  if (intPart.length <= 3) {
    return intPart;
  }

  const lastThree = intPart.slice(-3);
  const leading = intPart.slice(0, -3);
  const groupedLeading = leading.replace(/\B(?=(\d{2})+(?!\d))/g, ",");
  return `${groupedLeading},${lastThree}`;
}

function groupInternationalDigits(intPart: string): string {
  return intPart.replace(/\B(?=(\d{3})+(?!\d))/g, ",");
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
