import { useEffect, useMemo, useRef, useState } from "react";
import { ChevronDown, Plus, RotateCcw, X } from "lucide-react";
import type { Account } from "@/api/client";
import { normalizeQueryMoney, type PolarityFilter, type SearchClauseItem } from "@/app/LedgerFilterContext";
import { filterAccountOptions } from "@/lib/accountPickers";
import { formatInr, parsePaise } from "@/lib/money";
import { cn } from "@/lib/utils";
import { Button } from "@/ui/button";
import { CopyButton } from "@/ui/copy-button";
import { InrMoneyInput } from "@/ui/inr-money-input";

export type LabelStateFilter = "any" | "unlabelled" | "ruled" | "manual" | "decide_later";

const SLIDER_MAX_RUPEES = 100000;
const SLIDER_STEP_RUPEES = 500;

const ENTRY_KIND_FILTER_OPTIONS = [
  { value: "", label: "All types" },
  { value: "unclassified", label: "Unclassified" },
  { value: "spend", label: "Spend" },
  { value: "income", label: "Income" },
  { value: "transfer", label: "Transfer" },
  { value: "card_payment", label: "Card payment" },
  { value: "investment", label: "Investment" },
  { value: "refund", label: "Refund" },
] as const;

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
  showClassification?: boolean;
  entryKind?: string;
  onEntryKindChange?: (value: string) => void;
  layout?: "horizontal" | "sidebar";
  ariaLabel?: string;
}

function toSliderRupees(rawMoney: string, fallback: number): number {
  const normalized = normalizeQueryMoney(rawMoney);
  if (!normalized) {
    return fallback;
  }
  const whole = Number(parsePaise(normalized) / 100n);
  return Math.max(0, Math.min(SLIDER_MAX_RUPEES, whole));
}

function formatSliderBadge(minAmount: string, maxAmount: string): string {
  const minNorm = normalizeQueryMoney(minAmount);
  const maxNorm = normalizeQueryMoney(maxAmount);
  if (!minNorm && !maxNorm) {
    return "Any";
  }
  const minText = minNorm ? formatInr(minNorm, { decimals: false }) : "₹0";
  const maxText = maxNorm ? formatInr(maxNorm, { decimals: false }) : "Any";
  return `${minText} – ${maxText}`;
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
  showClassification = false,
  entryKind = "",
  onEntryKindChange,
  layout = "horizontal",
  ariaLabel = "Filter statement lines",
}: LineFilterBarProps) {
  const isSidebar = layout === "sidebar";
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

  const sliderMin = toSliderRupees(minAmount, 0);
  const rawSliderMax = toSliderRupees(maxAmount, SLIDER_MAX_RUPEES);
  const sliderMax = Math.max(sliderMin, rawSliderMax);
  const minPct = (sliderMin / SLIDER_MAX_RUPEES) * 100;
  const maxPct = (sliderMax / SLIDER_MAX_RUPEES) * 100;
  const amountRangeSummary = formatSliderBadge(minAmount, maxAmount);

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
      className={cn(
        "tt-glass-card flex flex-col gap-3 rounded-xl border border-border p-4",
        isSidebar && "w-full shrink-0 xl:sticky xl:top-20 xl:w-filter-rail",
      )}
    >
      {isSidebar ? (
        <div className="flex items-center justify-between gap-2 border-b border-border pb-2">
          <span className="text-sm font-medium text-foreground">Filters</span>
          <Button type="button" variant="ghost" size="xs" onClick={onReset}>
            <RotateCcw className="size-icon-sm" aria-hidden="true" />
            Reset
          </Button>
        </div>
      ) : null}

      <div
        className={cn(
          "grid grid-cols-1 gap-3",
          isSidebar
            ? "sm:grid-cols-2 xl:grid-cols-1"
            : showLabelState
              ? "sm:grid-cols-2 lg:grid-cols-7"
              : "sm:grid-cols-2 lg:grid-cols-6",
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
              className="tt-glass-strong absolute top-full left-0 z-30 mt-1 w-64 max-w-full rounded-lg border border-border p-3"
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

        <div
          className={cn(
            "flex flex-col gap-2 border-t border-border pt-3",
            isSidebar ? "" : "sm:col-span-2 lg:col-span-2",
          )}
        >
          <div className="flex items-center justify-between gap-2">
            <span className="text-xs font-medium text-secondary-foreground">Amount range</span>
            <span className="text-xs font-medium text-foreground tabular-nums">
              {amountRangeSummary}
            </span>
          </div>

          <div className="flex flex-col gap-1">
            <div className="relative flex h-6 items-center">
              <div className="h-2 w-full rounded-full border border-border bg-surface-raised" />
              <div
                className="absolute h-2 rounded-full bg-primary"
                style={{
                  left: `${minPct}%`,
                  width: `${Math.max(0, maxPct - minPct)}%`,
                }}
              />
              <input
                type="range"
                min={0}
                max={SLIDER_MAX_RUPEES}
                step={SLIDER_STEP_RUPEES}
                value={sliderMin}
                aria-label="Minimum amount slider"
                onChange={(event) => {
                  const raw = Number(event.target.value);
                  const clamped = Math.min(raw, sliderMax);
                  onMinAmountChange(clamped === 0 ? "" : `${clamped}.00`);
                }}
                className="tt-range-input absolute inset-0 z-10 w-full"
              />
              <input
                type="range"
                min={0}
                max={SLIDER_MAX_RUPEES}
                step={SLIDER_STEP_RUPEES}
                value={sliderMax}
                aria-label="Maximum amount slider"
                onChange={(event) => {
                  const raw = Number(event.target.value);
                  const clamped = Math.max(raw, sliderMin);
                  onMaxAmountChange(clamped >= SLIDER_MAX_RUPEES ? "" : `${clamped}.00`);
                }}
                className="tt-range-input absolute inset-0 z-20 w-full"
              />
            </div>
            <div className="flex justify-between text-xs text-muted-foreground tabular-nums">
              <span>₹0</span>
              <span>₹50k</span>
              <span>₹1L+</span>
            </div>
          </div>

          <div className={cn("grid gap-2", isSidebar ? "grid-cols-1" : "grid-cols-2")}>
            <div className="flex min-w-0 flex-col gap-1">
              <label
                htmlFor={`${ariaLabel}-min-amount`}
                className="text-xs font-medium text-muted-foreground"
              >
                Min amount
              </label>
              <InrMoneyInput
                id={`${ariaLabel}-min-amount`}
                size="sm"
                ariaLabel="Min amount"
                placeholder="0"
                value={minAmount}
                onChange={onMinAmountChange}
              />
            </div>

            <div className="flex min-w-0 flex-col gap-1">
              <label
                htmlFor={`${ariaLabel}-max-amount`}
                className="text-xs font-medium text-muted-foreground"
              >
                Max amount
              </label>
              <InrMoneyInput
                id={`${ariaLabel}-max-amount`}
                size="sm"
                ariaLabel="Max amount"
                placeholder="Any"
                value={maxAmount}
                onChange={onMaxAmountChange}
              />
            </div>
          </div>
        </div>
      </div>

      {showClassification ? (
        <div className="flex flex-col gap-2 border-t border-border pt-3">
          <span className="text-xs font-medium text-secondary-foreground">Classification</span>
          <div className="flex min-w-0 flex-col gap-1">
            <label htmlFor={`${ariaLabel}-kind`} className="text-xs font-medium text-muted-foreground">
              Classification type
            </label>
            <select
              id={`${ariaLabel}-kind`}
              value={entryKind}
              onChange={(event) => onEntryKindChange?.(event.target.value)}
              className="h-nav-row w-full rounded-md border border-input bg-input-bg px-3 text-sm text-foreground"
            >
              {ENTRY_KIND_FILTER_OPTIONS.map((opt) => (
                <option key={opt.value || "all"} value={opt.value}>
                  {opt.label}
                </option>
              ))}
            </select>
          </div>
        </div>
      ) : null}

      <div className="flex flex-col gap-2 border-t border-border pt-3">
        <div className="flex flex-wrap items-center justify-between gap-2">
          <span className="text-xs font-medium text-secondary-foreground">
            Narration / VPA contains
          </span>
          <div className="flex items-center gap-2">
            <Button type="button" variant="outline" size="xs" onClick={addSearchClause}>
              <Plus className="size-icon-sm" aria-hidden="true" />
              Add contains term
            </Button>
            {!isSidebar ? (
              <Button type="button" variant="ghost" size="xs" onClick={onReset}>
                <RotateCcw className="size-icon-sm" aria-hidden="true" />
                Reset
              </Button>
            ) : null}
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
                className={cn(
                  "h-nav-row flex-1 rounded-md border border-input bg-input-bg px-3 text-sm text-foreground",
                  isSidebar ? "min-w-0" : "min-w-48",
                )}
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
          <div className="flex flex-wrap items-center gap-2 text-xs text-muted-foreground">
            <span>
              Expression: <code className="text-foreground">{booleanPreview}</code>
            </span>
            <CopyButton
              value={booleanPreview}
              variant="ghost"
              size="xs"
              ariaLabel="Copy boolean search expression"
            />
          </div>
        ) : null}
      </div>
    </section>
  );
}
