import { createContext, useContext, useState, type ReactNode } from "react";
import { getCurrentYearMonth, shiftYearMonth } from "@/lib/dates";

interface MonthContextValue {
  selectedMonth: string;
  setSelectedMonth: (yearMonth: string) => void;
  selectedMonths: string[];
  setSelectedMonths: (yearMonths: string[]) => void;
}

const MonthContext = createContext<MonthContextValue | null>(null);

function normalizeMonths(months: string[]): string[] {
  const unique = Array.from(new Set(months.filter((m) => /^\d{4}-(0[1-9]|1[0-2])$/.test(m))));
  unique.sort();
  return unique.length > 0 ? unique : [getCurrentYearMonth()];
}

export function buildTrailingMonths(endMonth: string, count: number): string[] {
  const result: string[] = [];
  for (let offset = -(count - 1); offset <= 0; offset += 1) {
    result.push(shiftYearMonth(endMonth, offset));
  }
  return result;
}

export function MonthProvider({
  initialMonth,
  initialMonths,
  children,
}: {
  initialMonth?: string;
  initialMonths?: string[];
  children: ReactNode;
}) {
  const [selectedMonths, setSelectedMonthsState] = useState<string[]>(() =>
    normalizeMonths(initialMonths ?? (initialMonth ? [initialMonth] : [getCurrentYearMonth()])),
  );

  function setSelectedMonths(next: string[]) {
    setSelectedMonthsState(normalizeMonths(next));
  }

  function setSelectedMonth(yearMonth: string) {
    setSelectedMonthsState(normalizeMonths([yearMonth]));
  }

  const selectedMonth = selectedMonths[selectedMonths.length - 1] ?? getCurrentYearMonth();

  return (
    <MonthContext.Provider
      value={{
        selectedMonth,
        setSelectedMonth,
        selectedMonths,
        setSelectedMonths,
      }}
    >
      {children}
    </MonthContext.Provider>
  );
}

export function useSelectedMonth(): MonthContextValue {
  const ctx = useContext(MonthContext);
  if (!ctx) {
    throw new Error("useSelectedMonth must be used inside MonthProvider.");
  }
  return ctx;
}
