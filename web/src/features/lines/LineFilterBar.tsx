import { useEffect, useMemo, useRef, useState } from "react";
import { ChevronDown, Plus, RotateCcw, X } from "lucide-react";
import type { Account } from "@/api/client";
import type { PolarityFilter, SearchClauseItem } from "@/app/LedgerFilterContext";
import { filterAccountOptions } from "@/lib/accountPickers";
import { cn } from "@/lib/utils";
import { Button } from "@/ui/button";

export type LabelStateFilter = "any" | "unlabelled" | "ruled" | "manual" | "decide_later";

interface LineFilterBarProps {
  accounts: Account[];
  accountIds: number[];
  onAccountIdsChange: (ids: number[]) => void;
  from: string;
  onFromChange: (value: string) => void;
  to: string;
  onToChange: (value: string) => void;
  minAmount: string;
  onMinAmountChange: (value: string) => void;
  maxAmount: string;
  onMaxAmountChange: (value: string) => void;
  direction: PolarityFilter;
  onDirectionChange: (value: PolarityFilter) => void;
  searchClauses: SearchClauseItem[];
  onSearchClausesChange: (clauses: SearchClauseItem[]) => void;
  onReset: () => void;
  showLabelState?: boolean;
  labelState?: LabelStateFilter;
  onLabelStateChange?: (value: LabelStateFilter) => void;
  ariaLabel?: string;
}

function formatBooleanPreview(clauses: SearchClauseItem[]): string | null {
  const nonEmpty = clauses
    .map((c) => ({ ...c, term: c.term.trim() }))
    .filter((c) => c.term.length > 0);
  if (nonEmpty.length < 2) {
    return null;
  }

  const orGroups: string[][] = [];
  for (let i = 0; i < nonEmpty.length; i += 1) {
    const item = nonEmpty[i];
    if (i === 0 || item.join === "or") {
      orGroups.push([`"${item.term}"`]);
    } else {
      orGroups[orGroups.length - 1].push(`"${item.term}"`);
    }
  }

  return orGroups
    .map((group) => (group.length > 1 ? `(${group.join(" && ")})` : group[0]))
    .join(" || ");
}

export function LineFilterBar({
  accounts,
  accountIds,
  onAccountIdsChange,
  from,
  onFromChange,
  to,
  onToChange,
  minAmount,
  onMinAmountChange,
  maxAmount,
  onMaxAmountChange,
  direction,
  onDirectionChange,
  searchClauses,
  onSearchClausesChange,
  onReset,
  showLabelState = false,
  labelState = "any",
  onLabelStateChange,
  ariaLabel = "Filter statement lines",
}: LineFilterBarProps) {
  const [accountsOpen, setAccountsOpen] = useState(false);
  const [showAllAccounts, setShowAllAccounts] = useState(false);
  const accountsRef = useRef<HTMLDivElement | null>(null);

  useEffect(() => {
    if (!accountsOpen) {
      return;
    }

    function handlePointerDown(event: MouseEvent) {
      if (accountsRef.current && !accountsRef.current.contains(event.target as Node)) {
        setAccountsOpen(false);
      }
    }

    function handleKeyDown(event: KeyboardEvent) {
      if (event.key === "Escape") {
        setAccountsOpen(false);
      }
    }

    document.addEventListener("mousedown", handlePointerDown);
    window.addEventListener("keydown", handleKeyDown);
    return () => {
      document.removeEventListener("mousedown", handlePointerDown);
      window.removeEventListener("keydown", handleKeyDown);
    };
  }, [accountsOpen]);

  const accountSummaryLabel = useMemo(() => {
    if (accountIds.length === 0) {
      return "All accounts";
    }
    if (accountIds.length === 1) {
      return accounts.find((a) => a.id === accountIds[0])?.name ?? "1 account";
    }
    return `${accountIds.length} accounts`;
  }, [accountIds, accounts]);

  const booleanPreview = useMemo(() => formatBooleanPreview(searchClauses), [searchClauses]);

  const filteredFilterAccounts = useMemo(
    () =>
      filterAccountOptions(accounts, {
        mode: "everyday",
        showAll: showAllAccounts,
        selectedAccountIds: accountIds,
      }),
    [accounts, showAllAccounts, accountIds],
  );

  function toggleAccount(id: number) {
    if (accountIds.includes(id)) {
      onAccountIdsChange(accountIds.filter((x) => x !== id));
    } else {
      onAccountIdsChange([...accountIds, id]);
    }
  }

  function addSearchClause() {
    onSearchClausesChange([
      ...searchClauses,
      { id: `clause-${Date.now()}-${searchClauses.length}`, term: "", join: "and" },
    ]);
  }

  function updateClause(index: number, patch: Partial<SearchClauseItem>) {
    onSearchClausesChange(
      searchClauses.map((clause, idx) => (idx === index ? { ...clause, ...patch } : clause)),
    );
  }

  function removeClause(index: number) {
    if (searchClauses.length <= 1) {
      onSearchClausesChange([{ id: searchClauses[0]?.id ?? "clause-0", term: "", join: "and" }]);
      return;
    }
    const next = searchClauses.filter((_, idx) => idx !== index);
    onSearchClausesChange(next);
  }

  return (
    <section
      aria-label={ariaLabel}
      className="flex flex-col gap-3 rounded-xl border border-border bg-card p-4"
    >
      <div
        className={cn(
          "grid grid-cols-1 gap-3 sm:grid-cols-2",
          showLabelState ? "lg:grid-cols-7" : "lg:grid-cols-6",
        )}
      >
        <div ref={accountsRef} className="relative flex flex-col gap-1">
          <span className="text-xs font-medium text-secondary-foreground">Accounts</span>
          <button
            type="button"
            aria-label="Filter accounts"
            aria-expanded={accountsOpen}
            aria-haspopup="dialog"
            onClick={() => setAccountsOpen((prev) => !prev)}
            className="flex h-nav-row w-full items-center justify-between gap-2 rounded-md border border-input bg-input-bg px-3 text-sm text-foreground outline-none focus-visible:border-primary focus-visible:ring-2 focus-visible:ring-primary/30"
          >
            <span className="truncate">{accountSummaryLabel}</span>
            <ChevronDown className="size-icon-sm shrink-0 text-muted-foreground" aria-hidden="true" />
          </button>

          {accountsOpen ? (
            <div
              role="dialog"
              aria-label="Select accounts"
              className="absolute top-full left-0 z-30 mt-1 w-64 rounded-lg border border-border bg-card p-3"
            >
              <div className="mb-2 flex items-center justify-between border-b border-border pb-2 text-xs">
                <span className="font-medium text-secondary-foreground">Accounts</span>
                <button
                  type="button"
                  onClick={() => onAccountIdsChange([])}
                  className="font-medium text-primary hover:underline"
                >
                  All accounts
                </button>
              </div>
              {filteredFilterAccounts.visible.length === 0 ? (
                <p className="text-xs text-muted-foreground">No accounts available.</p>
              ) : (
                <div className="tt-rubberband-scroll flex max-h-scroll-sm flex-col gap-1 overflow-y-auto">
                  {filteredFilterAccounts.visible.map((acc) => {
                    const checked = accountIds.includes(acc.id);
                    return (
                      <label
                        key={acc.id}
                        className="flex cursor-pointer items-center gap-2 rounded-sm px-2 py-1 text-sm text-foreground hover:bg-surface-raised"
                      >
                        <input
                          type="checkbox"
                          checked={checked}
                          onChange={() => toggleAccount(acc.id)}
                        />
                        <span className="truncate">{acc.name}</span>
                      </label>
                    );
                  })}
                </div>
              )}
              {filteredFilterAccounts.hiddenDepositCount > 0 ? (
                <div className="mt-2 border-t border-border pt-2">
                  <button
                    type="button"
                    onClick={() => setShowAllAccounts((prev) => !prev)}
                    className="text-xs font-medium text-primary hover:underline"
                  >
                    {showAllAccounts ? "Hide deposit accounts" : "Show all accounts"}
                  </button>
                </div>
              ) : null}
            </div>
          ) : null}
        </div>

        <div className="flex flex-col gap-1">
          <label htmlFor={`${ariaLabel}-polarity`} className="text-xs font-medium text-secondary-foreground">
            Polarity
          </label>
          <select
            id={`${ariaLabel}-polarity`}
            value={direction}
            onChange={(event) => onDirectionChange(event.target.value as PolarityFilter)}
            className="h-nav-row rounded-md border border-input bg-input-bg px-3 text-sm text-foreground"
          >
            <option value="any">All directions</option>
            <option value="D">Debit (out)</option>
            <option value="C">Credit (in)</option>
          </select>
        </div>

        {showLabelState && onLabelStateChange ? (
          <div className="flex flex-col gap-1">
            <label htmlFor="lines-state-filter" className="text-xs font-medium text-secondary-foreground">
              Label state
            </label>
            <select
              id="lines-state-filter"
              value={labelState}
              onChange={(event) => onLabelStateChange(event.target.value as LabelStateFilter)}
              className="h-nav-row rounded-md border border-input bg-input-bg px-3 text-sm text-foreground"
            >
              <option value="any">Any</option>
              <option value="unlabelled">Unlabelled</option>
              <option value="manual">Manual</option>
              <option value="decide_later">Decide later</option>
              <option value="ruled">Ruled</option>
            </select>
          </div>
        ) : null}

        <div className="flex flex-col gap-1">
          <label htmlFor={`${ariaLabel}-from`} className="text-xs font-medium text-secondary-foreground">
            From date
          </label>
          <input
            id={`${ariaLabel}-from`}
            type="date"
            value={from}
            onChange={(event) => onFromChange(event.target.value)}
            className="h-nav-row rounded-md border border-input bg-input-bg px-3 text-sm text-foreground"
          />
        </div>

        <div className="flex flex-col gap-1">
          <label htmlFor={`${ariaLabel}-to`} className="text-xs font-medium text-secondary-foreground">
            To date
          </label>
          <input
            id={`${ariaLabel}-to`}
            type="date"
            value={to}
            onChange={(event) => onToChange(event.target.value)}
            className="h-nav-row rounded-md border border-input bg-input-bg px-3 text-sm text-foreground"
          />
        </div>

        <div className="flex flex-col gap-1">
          <label htmlFor={`${ariaLabel}-min-amount`} className="text-xs font-medium text-secondary-foreground">
            Min amount
          </label>
          <input
            id={`${ariaLabel}-min-amount`}
            type="text"
            inputMode="decimal"
            placeholder="0.00"
            value={minAmount}
            onChange={(event) => onMinAmountChange(event.target.value)}
            className="h-nav-row rounded-md border border-input bg-input-bg px-3 text-sm text-foreground tabular-nums"
          />
        </div>

        <div className="flex flex-col gap-1">
          <label htmlFor={`${ariaLabel}-max-amount`} className="text-xs font-medium text-secondary-foreground">
            Max amount
          </label>
          <input
            id={`${ariaLabel}-max-amount`}
            type="text"
            inputMode="decimal"
            placeholder="Any"
            value={maxAmount}
            onChange={(event) => onMaxAmountChange(event.target.value)}
            className="h-nav-row rounded-md border border-input bg-input-bg px-3 text-sm text-foreground tabular-nums"
          />
        </div>
      </div>

      <div className="flex flex-col gap-2 border-t border-border pt-3">
        <div className="flex flex-wrap items-center justify-between gap-2">
          <span className="text-xs font-medium text-secondary-foreground">
            Narration / VPA contains
          </span>
          <div className="flex items-center gap-2">
            <Button type="button" variant="outline" size="sm" onClick={addSearchClause}>
              <Plus className="size-icon-sm" aria-hidden="true" />
              Add contains term
            </Button>
            <Button type="button" variant="ghost" size="sm" onClick={onReset}>
              <RotateCcw className="size-icon-sm" aria-hidden="true" />
              Reset
            </Button>
          </div>
        </div>

        <div className="flex flex-col gap-2">
          {searchClauses.map((clause, idx) => (
            <div key={clause.id} className="flex flex-wrap items-center gap-2">
              {idx > 0 ? (
                <select
                  aria-label={`Chain operator ${idx}`}
                  value={clause.join}
                  onChange={(event) =>
                    updateClause(idx, { join: event.target.value as "and" | "or" })
                  }
                  className="h-nav-row rounded-md border border-input bg-surface-raised px-3 text-xs font-medium text-foreground"
                >
                  <option value="and">&amp;&amp; (AND)</option>
                  <option value="or">|| (OR)</option>
                </select>
              ) : null}

              <input
                type="search"
                aria-label={idx === 0 ? "Search narration or VPA" : `Search term ${idx + 1}`}
                placeholder="Contains narration, VPA, or ref..."
                value={clause.term}
                onChange={(event) => updateClause(idx, { term: event.target.value })}
                className="h-nav-row min-w-48 flex-1 rounded-md border border-input bg-input-bg px-3 text-sm text-foreground"
              />

              {searchClauses.length > 1 ? (
                <Button
                  type="button"
                  variant="ghost"
                  size="icon-sm"
                  aria-label={`Remove search term ${idx + 1}`}
                  onClick={() => removeClause(idx)}
                >
                  <X className="size-icon-sm" aria-hidden="true" />
                </Button>
              ) : null}
            </div>
          ))}
        </div>

        {booleanPreview ? (
          <p className="text-xs text-muted-foreground">
            Expression: <code className="text-foreground">{booleanPreview}</code>
          </p>
        ) : null}
      </div>
    </section>
  );
}
