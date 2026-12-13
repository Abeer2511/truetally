const YEAR_MONTH_PATTERN = /^(\d{4})-(0[1-9]|1[0-2])$/;
const ISO_DATE_PATTERN = /^(\d{4})-(\d{2})-(\d{2})$/;

const monthYearFormatter = new Intl.DateTimeFormat("en-IN", {
  month: "long",
  year: "numeric",
  timeZone: "UTC",
});

const dateOnlyFormatter = new Intl.DateTimeFormat("en-IN", {
  day: "2-digit",
  month: "short",
  year: "numeric",
  timeZone: "UTC",
});

const timestampFormatter = new Intl.DateTimeFormat("en-IN", {
  day: "2-digit",
  month: "short",
  year: "numeric",
  hour: "2-digit",
  minute: "2-digit",
  hour12: false,
});

export function getCurrentYearMonth(now = new Date()): string {
  const year = now.getFullYear();
  const month = String(now.getMonth() + 1).padStart(2, "0");
  return `${year}-${month}`;
}

export function isValidYearMonth(value: string): boolean {
  return YEAR_MONTH_PATTERN.test(value);
}

export function shiftYearMonth(yearMonth: string, deltaMonths: number): string {
  const match = YEAR_MONTH_PATTERN.exec(yearMonth);
  if (!match) {
    return getCurrentYearMonth();
  }

  const year = Number(match[1]);
  const monthIndex = Number(match[2]) - 1;
  const shifted = new Date(Date.UTC(year, monthIndex + deltaMonths, 1));
  const nextYear = shifted.getUTCFullYear();
  const nextMonth = String(shifted.getUTCMonth() + 1).padStart(2, "0");
  return `${nextYear}-${nextMonth}`;
}

export function formatYearMonthLabel(yearMonth: string): string {
  const match = YEAR_MONTH_PATTERN.exec(yearMonth);
  if (!match) {
    return yearMonth;
  }

  const utcDate = new Date(Date.UTC(Number(match[1]), Number(match[2]) - 1, 1));
  return monthYearFormatter.format(utcDate);
}

export function buildYearMonthOptions(
  selectedYearMonth: string,
  monthsBefore = 18,
  monthsAfter = 3,
): string[] {
  const baseMonth = getCurrentYearMonth();
  const values = new Set<string>();
  for (let offset = monthsAfter; offset >= -monthsBefore; offset -= 1) {
    values.add(shiftYearMonth(baseMonth, offset));
  }

  if (isValidYearMonth(selectedYearMonth)) {
    values.add(selectedYearMonth);
  }

  return Array.from(values).sort((a, b) => b.localeCompare(a));
}

export function getYearMonthBounds(
  months: ReadonlyArray<string>,
): { from: string; to: string } | null {
  const valid = months.filter((m) => YEAR_MONTH_PATTERN.test(m)).sort();
  if (valid.length === 0) {
    return null;
  }

  const startMonth = valid[0];
  const endMonth = valid[valid.length - 1];
  const match = YEAR_MONTH_PATTERN.exec(endMonth);
  if (!match) {
    return null;
  }

  const endYear = Number(match[1]);
  const endMonthNumber = Number(match[2]);
  const lastDay = new Date(Date.UTC(endYear, endMonthNumber, 0)).getUTCDate();

  return {
    from: `${startMonth}-01`,
    to: `${endMonth}-${String(lastDay).padStart(2, "0")}`,
  };
}

export function formatDateOnly(isoDate: string | null | undefined, emptyLabel = "—"): string {
  if (!isoDate) {
    return emptyLabel;
  }

  const match = ISO_DATE_PATTERN.exec(isoDate);
  if (!match) {
    return isoDate;
  }

  const utcDate = new Date(Date.UTC(Number(match[1]), Number(match[2]) - 1, Number(match[3])));
  return dateOnlyFormatter.format(utcDate);
}

export function parseIsoDateUtcMs(isoDate: string | null | undefined): number | null {
  if (!isoDate) {
    return null;
  }

  const match = ISO_DATE_PATTERN.exec(isoDate.trim());
  if (!match) {
    return null;
  }

  const year = Number(match[1]);
  const month = Number(match[2]) - 1;
  const day = Number(match[3]);
  const utc = Date.UTC(year, month, day);
  const check = new Date(utc);
  if (
    check.getUTCFullYear() !== year
    || check.getUTCMonth() !== month
    || check.getUTCDate() !== day
  ) {
    return null;
  }

  return utc;
}

export function shiftIsoDate(isoDate: string | null | undefined, deltaDays: number): string | null {
  const utcMs = parseIsoDateUtcMs(isoDate);
  if (utcMs === null) {
    return null;
  }

  const shifted = new Date(utcMs + deltaDays * 86_400_000);
  const year = shifted.getUTCFullYear();
  const month = String(shifted.getUTCMonth() + 1).padStart(2, "0");
  const day = String(shifted.getUTCDate()).padStart(2, "0");
  return `${year}-${month}-${day}`;
}

export function diffIsoDays(a: string | null | undefined, b: string | null | undefined): number | null {
  const msA = parseIsoDateUtcMs(a);
  const msB = parseIsoDateUtcMs(b);
  if (msA === null || msB === null) {
    return null;
  }

  return Math.round((msA - msB) / 86_400_000);
}

export function formatTimestamp(
  isoTimestamp: string | null | undefined,
  emptyLabel = "None yet",
): string {
  if (!isoTimestamp) {
    return emptyLabel;
  }

  const parsed = new Date(isoTimestamp);
  if (Number.isNaN(parsed.getTime())) {
    return isoTimestamp;
  }

  return timestampFormatter.format(parsed);
}

export function formatBytes(bytes: number | null | undefined): string {
  if (bytes === null || bytes === undefined) {
    return "—";
  }

  if (bytes < 1024) {
    return `${bytes} B`;
  }

  const kb = bytes / 1024;
  if (kb < 1024) {
    return `${kb.toFixed(1)} KB`;
  }

  const mb = kb / 1024;
  if (mb < 1024) {
    return `${mb.toFixed(1)} MB`;
  }

  const gb = mb / 1024;
  return `${gb.toFixed(2)} GB`;
}
