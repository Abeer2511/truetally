import { createContext, useContext, useState, type ReactNode } from "react";
import { getCurrentYearMonth } from "@/lib/dates";

interface MonthContextValue {
  selectedMonth: string;
  setSelectedMonth: (yearMonth: string) => void;
}

const MonthContext = createContext<MonthContextValue | null>(null);

export function MonthProvider({
  initialMonth,
  children,
}: {
  initialMonth?: string;
  children: ReactNode;
}) {
  const [selectedMonth, setSelectedMonth] = useState(
    () => initialMonth ?? getCurrentYearMonth(),
  );

  return (
    <MonthContext.Provider value={{ selectedMonth, setSelectedMonth }}>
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
