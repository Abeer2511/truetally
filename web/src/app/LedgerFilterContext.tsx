import { createContext, useCallback, useContext, useState, type ReactNode } from "react";

export interface SearchClauseItem {
  id: string;
  term: string;
  join: "and" | "or";
}

export type PolarityFilter = "any" | "D" | "C";

export interface LedgerFilterState {
  accountIds: number[];
  from: string;
  to: string;
  direction: PolarityFilter;
  searchClauses: SearchClauseItem[];
}

export interface LedgerFilterContextValue {
  filters: LedgerFilterState;
  setAccountIds: (accountIds: number[]) => void;
  setFrom: (from: string) => void;
  setTo: (to: string) => void;
  setDirection: (direction: PolarityFilter) => void;
  setSearchClauses: (clauses: SearchClauseItem[]) => void;
  resetSharedFilters: () => void;
}

export function createInitialSearchClauses(): SearchClauseItem[] {
  return [{ id: "clause-0", term: "", join: "and" }];
}

export function createInitialLedgerFilters(): LedgerFilterState {
  return {
    accountIds: [],
    from: "",
    to: "",
    direction: "any",
    searchClauses: createInitialSearchClauses(),
  };
}

export function serializeSearchClauses(clauses: SearchClauseItem[]): string | undefined {
  const nonEmpty = clauses
    .map((c) => ({ ...c, term: c.term.trim() }))
    .filter((c) => c.term.length > 0);
  if (nonEmpty.length === 0) {
    return undefined;
  }

  return JSON.stringify(
    nonEmpty.map((c, idx) =>
      idx === 0 ? { term: c.term } : { term: c.term, join: c.join },
    ),
  );
}

const LedgerFilterContext = createContext<LedgerFilterContextValue | null>(null);

export function useLedgerFilterStateValue(): LedgerFilterContextValue {
  const [filters, setFilters] = useState<LedgerFilterState>(createInitialLedgerFilters);

  const setAccountIds = useCallback((accountIds: number[]) => {
    setFilters((prev) => ({ ...prev, accountIds }));
  }, []);

  const setFrom = useCallback((from: string) => {
    setFilters((prev) => ({ ...prev, from }));
  }, []);

  const setTo = useCallback((to: string) => {
    setFilters((prev) => ({ ...prev, to }));
  }, []);

  const setDirection = useCallback((direction: PolarityFilter) => {
    setFilters((prev) => ({ ...prev, direction }));
  }, []);

  const setSearchClauses = useCallback((searchClauses: SearchClauseItem[]) => {
    setFilters((prev) => ({
      ...prev,
      searchClauses:
        searchClauses.length > 0 ? searchClauses : createInitialSearchClauses(),
    }));
  }, []);

  const resetSharedFilters = useCallback(() => {
    setFilters(createInitialLedgerFilters());
  }, []);

  return {
    filters,
    setAccountIds,
    setFrom,
    setTo,
    setDirection,
    setSearchClauses,
    resetSharedFilters,
  };
}

export function LedgerFilterProvider({ children }: { children: ReactNode }) {
  const value = useLedgerFilterStateValue();
  return (
    <LedgerFilterContext.Provider value={value}>
      {children}
    </LedgerFilterContext.Provider>
  );
}

export function useLedgerFilters(): LedgerFilterContextValue {
  const ctx = useContext(LedgerFilterContext);
  const fallback = useLedgerFilterStateValue();
  return ctx ?? fallback;
}
