import { createContext, useCallback, useContext, useState, type ReactNode } from "react";
import type { EntryItem, LineItem } from "@/api/client";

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
  minAmount: string;
  maxAmount: string;
  direction: PolarityFilter;
  searchClauses: SearchClauseItem[];
}

export interface LedgerEntryFilterState {
  accountId: number | "";
  categoryId: number | "";
  kind: "" | EntryItem["kind"];
  origin: "" | "derived" | "manual";
  search: string;
  from: string;
  to: string;
}

export interface LedgerFilterContextValue {
  filters: LedgerFilterState;
  setAccountIds: (accountIds: number[]) => void;
  setFrom: (from: string) => void;
  setTo: (to: string) => void;
  setMinAmount: (minAmount: string) => void;
  setMaxAmount: (maxAmount: string) => void;
  setDirection: (direction: PolarityFilter) => void;
  setSearchClauses: (clauses: SearchClauseItem[]) => void;
  resetSharedFilters: () => void;
  ledgerFilters: LedgerEntryFilterState;
  setLedgerAccountId: (accountId: number | "") => void;
  setLedgerCategoryId: (categoryId: number | "") => void;
  setLedgerKind: (kind: "" | EntryItem["kind"]) => void;
  setLedgerOrigin: (origin: "" | "derived" | "manual") => void;
  setLedgerSearch: (search: string) => void;
  setLedgerFrom: (from: string) => void;
  setLedgerTo: (to: string) => void;
  openAccountInLedger: (accountId: number) => void;
  openPeriodInReviewLines: (from: string, to: string) => void;
  openAccountDateInReviewLines: (accountId: number, date: string) => void;
  resetLedgerFilters: () => void;
  stagedPairLines: LineItem[];
  toggleStagedPairLine: (line: LineItem) => void;
  stagePairLines: (lines: LineItem[]) => void;
  unstagePairLine: (accountId: number, lineKey: string) => void;
  clearStagedPairLines: () => void;
}

export function createInitialSearchClauses(): SearchClauseItem[] {
  return [{ id: "clause-0", term: "", join: "and" }];
}

export function createInitialLedgerFilters(): LedgerFilterState {
  return {
    accountIds: [],
    from: "",
    to: "",
    minAmount: "",
    maxAmount: "",
    direction: "any",
    searchClauses: createInitialSearchClauses(),
  };
}

export function createInitialLedgerEntryFilters(): LedgerEntryFilterState {
  return {
    accountId: "",
    categoryId: "",
    kind: "",
    origin: "",
    search: "",
    from: "",
    to: "",
  };
}

export function normalizeQueryMoney(raw: string): string | undefined {
  const trimmed = raw.trim().replace(/[₹$,\s]/g, "");
  if (!trimmed) {
    return undefined;
  }
  if (/^\d{1,16}$/.test(trimmed)) {
    return `${trimmed}.00`;
  }
  if (/^\d{1,16}\.\d$/.test(trimmed)) {
    return `${trimmed}0`;
  }
  if (/^\d{1,16}\.\d{2}$/.test(trimmed)) {
    return trimmed;
  }
  return undefined;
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
  const [ledgerFilters, setLedgerFilters] = useState<LedgerEntryFilterState>(
    createInitialLedgerEntryFilters,
  );
  const [stagedPairLines, setStagedPairLines] = useState<LineItem[]>([]);

  const setAccountIds = useCallback((accountIds: number[]) => {
    setFilters((prev) => ({ ...prev, accountIds }));
  }, []);

  const setFrom = useCallback((from: string) => {
    setFilters((prev) => ({ ...prev, from }));
  }, []);

  const setTo = useCallback((to: string) => {
    setFilters((prev) => ({ ...prev, to }));
  }, []);

  const setMinAmount = useCallback((minAmount: string) => {
    setFilters((prev) => ({ ...prev, minAmount }));
  }, []);

  const setMaxAmount = useCallback((maxAmount: string) => {
    setFilters((prev) => ({ ...prev, maxAmount }));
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

  const setLedgerAccountId = useCallback((accountId: number | "") => {
    setLedgerFilters((prev) => ({ ...prev, accountId }));
  }, []);

  const setLedgerCategoryId = useCallback((categoryId: number | "") => {
    setLedgerFilters((prev) => ({ ...prev, categoryId }));
  }, []);

  const setLedgerKind = useCallback((kind: "" | EntryItem["kind"]) => {
    setLedgerFilters((prev) => ({ ...prev, kind }));
  }, []);

  const setLedgerOrigin = useCallback((origin: "" | "derived" | "manual") => {
    setLedgerFilters((prev) => ({ ...prev, origin }));
  }, []);

  const setLedgerSearch = useCallback((search: string) => {
    setLedgerFilters((prev) => ({ ...prev, search }));
  }, []);

  const setLedgerFrom = useCallback((from: string) => {
    setLedgerFilters((prev) => ({ ...prev, from }));
  }, []);

  const setLedgerTo = useCallback((to: string) => {
    setLedgerFilters((prev) => ({ ...prev, to }));
  }, []);

  const openAccountInLedger = useCallback((accountId: number) => {
    setLedgerFilters({
      accountId,
      categoryId: "",
      kind: "",
      origin: "",
      search: "",
      from: "",
      to: "",
    });
  }, []);

  const openPeriodInReviewLines = useCallback((from: string, to: string) => {
    setFilters({
      ...createInitialLedgerFilters(),
      from,
      to,
    });
  }, []);

  const openAccountDateInReviewLines = useCallback((accountId: number, date: string) => {
    setFilters({
      ...createInitialLedgerFilters(),
      accountIds: [accountId],
      from: date,
      to: date,
    });
  }, []);

  const resetLedgerFilters = useCallback(() => {
    setLedgerFilters(createInitialLedgerEntryFilters());
  }, []);

  const toggleStagedPairLine = useCallback((line: LineItem) => {
    setStagedPairLines((prev) => {
      const exists = prev.some(
        (x) => x.accountId === line.accountId && x.lineKey === line.lineKey,
      );
      if (exists) {
        return prev.filter(
          (x) => !(x.accountId === line.accountId && x.lineKey === line.lineKey),
        );
      }
      return [...prev, line];
    });
  }, []);

  const stagePairLines = useCallback((linesToStage: LineItem[]) => {
    setStagedPairLines((prev) => {
      const seen = new Set(prev.map((x) => `${x.accountId}:${x.lineKey}`));
      const next = [...prev];
      for (const line of linesToStage) {
        const key = `${line.accountId}:${line.lineKey}`;
        if (!seen.has(key)) {
          seen.add(key);
          next.push(line);
        }
      }
      return next;
    });
  }, []);

  const unstagePairLine = useCallback((accountId: number, lineKey: string) => {
    setStagedPairLines((prev) =>
      prev.filter((x) => !(x.accountId === accountId && x.lineKey === lineKey)),
    );
  }, []);

  const clearStagedPairLines = useCallback(() => {
    setStagedPairLines([]);
  }, []);

  return {
    filters,
    setAccountIds,
    setFrom,
    setTo,
    setMinAmount,
    setMaxAmount,
    setDirection,
    setSearchClauses,
    resetSharedFilters,
    ledgerFilters,
    setLedgerAccountId,
    setLedgerCategoryId,
    setLedgerKind,
    setLedgerOrigin,
    setLedgerSearch,
    setLedgerFrom,
    setLedgerTo,
    openAccountInLedger,
    openPeriodInReviewLines,
    openAccountDateInReviewLines,
    resetLedgerFilters,
    stagedPairLines,
    toggleStagedPairLine,
    stagePairLines,
    unstagePairLine,
    clearStagedPairLines,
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
