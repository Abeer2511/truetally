import { useMemo, useState, type FormEvent } from "react";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { Link } from "react-router";
import { ArrowUpRight, Plus, Search, Trash2, X } from "lucide-react";
import {
  createSip,
  deleteSip,
  fetchAccounts,
  fetchInvestmentDetail,
  fetchInvestments,
  updateSip,
  type InvestmentHolding,
  type Sip,
  type SipFrequency,
} from "@/api/client";
import { ImportPreviewDialog, type ImportPreviewSource } from "@/features/import/ImportPreviewDialog";
import { LineSourceInfo } from "@/features/lines/LineSourceInfo";
import { formatDateOnly } from "@/lib/dates";
import { toDisplayErrorMessage } from "@/lib/errors";
import {
  compareMoneyStrings,
  formatGroupedIntegerDigits,
  formatInr,
  formatMoney,
  isNegativeMoney,
  isValidMoneyString,
  isZeroMoney,
  parsePaise,
  subtractMoneyStrings,
  sumMoneyStrings,
} from "@/lib/money";
import { cn } from "@/lib/utils";
import { Button } from "@/ui/button";
import { ConfirmPulse, useConfirmPulse } from "@/ui/confirm-pulse";
import {
  DataTable,
  DataTableBody,
  DataTableCell,
  DataTableHead,
  DataTableHeaderCell,
  DataTableRow,
} from "@/ui/data-table";
import { DisclosurePanel } from "@/ui/disclosure-panel";
import { InrMoneyInput } from "@/ui/inr-money-input";
import { MascotIllustration } from "@/ui/mascot";
import { EmptyState, ErrorState, LoadingState } from "@/ui/state-panels";
import { StatusBadge, type StatusTone } from "@/ui/status-badge";
import { HoldingValuationChart } from "./HoldingValuationChart";

type HoldingTab = "mf" | "stock_in" | "bond" | "stock_us" | "other";
type HoldingSort = "value_desc" | "gain_desc" | "name_asc";

interface TabMeta {
  id: HoldingTab;
  label: string;
  colorVar: string;
}

const TABS: TabMeta[] = [
  { id: "mf", label: "Mutual funds", colorVar: "var(--chart-need)" },
  { id: "stock_in", label: "Stocks & ETFs", colorVar: "var(--chart-want)" },
  { id: "bond", label: "Bonds", colorVar: "var(--chart-savings)" },
  { id: "stock_us", label: "US stocks", colorVar: "var(--info)" },
  { id: "other", label: "NPS / Other", colorVar: "var(--chart-unclassified)" },
];

const HOLDING_KIND_LABELS: Record<string, string> = {
  mf: "Mutual fund",
  stock_in: "Indian stock",
  etf: "ETF",
  stock_us: "US stock",
  bond: "Bond",
  other: "Other",
};

const ENTRY_KIND_LABELS: Record<string, string> = {
  investment: "Investment",
  spend: "Spend",
  income: "Income",
  transfer: "Transfer",
  card_payment: "Card payment",
  refund: "Refund",
  adjustment: "Adjustment",
  opening_balance: "Opening balance",
  unclassified: "Unclassified",
};

const SNAPSHOT_ORIGIN_LABELS: Record<string, string> = {
  statement: "Statement",
  manual: "Manual",
  estimate: "Estimate",
};

const SIP_FREQUENCY_LABELS: Record<SipFrequency, string> = {
  monthly: "Monthly",
  quarterly: "Quarterly",
  weekly: "Weekly",
};

function formatHoldingKind(kind: string): string {
  return HOLDING_KIND_LABELS[kind] ?? kind;
}

function formatEntryKind(kind: string): string {
  return ENTRY_KIND_LABELS[kind] ?? kind;
}

function formatOriginLabel(origin: string): string {
  return SNAPSHOT_ORIGIN_LABELS[origin] ?? origin;
}

function originTone(origin: string): StatusTone {
  switch (origin) {
    case "statement":
      return "ok";
    case "manual":
    case "estimate":
      return "warn";
    default:
      return "neutral";
  }
}

function matchesTab(holding: InvestmentHolding, tab: HoldingTab): boolean {
  if (tab === "stock_in") {
    return holding.kind === "stock_in" || holding.kind === "etf";
  }
  return holding.kind === tab;
}

function isSipEligible(holding: InvestmentHolding): boolean {
  return holding.kind === "mf" || holding.kind === "etf";
}

function normalizeAmount(raw: string): string | null {
  const cleaned = raw.trim().replace(/,/g, "");
  if (!cleaned) {
    return null;
  }
  if (/^\d{1,16}$/.test(cleaned)) {
    return `${cleaned}.00`;
  }
  if (/^\d{1,16}\.\d$/.test(cleaned)) {
    return `${cleaned}0`;
  }
  return isValidMoneyString(cleaned) && !cleaned.startsWith("-") ? cleaned : null;
}

function formatUnits(raw: string | null, currency: string): string {
  if (!raw) {
    return "—";
  }
  const trimmed = raw.trim().replace(/(\.\d*?[1-9])0+$/, "$1").replace(/\.0+$/, "");
  const [intPart, fracPart] = trimmed.split(".");
  if (!/^\d+$/.test(intPart)) {
    return trimmed;
  }
  const groupedInt = formatGroupedIntegerDigits(intPart, currency);
  return fracPart ? `${groupedInt}.${fracPart}` : groupedInt;
}

function formatUnitPrice(raw: string | null, currency: string): string {
  if (!raw) {
    return "—";
  }
  const cleaned = raw.trim().replace(/(\.\d*?[1-9])0+$/, "$1").replace(/\.0+$/, "");
  const neg = cleaned.startsWith("-");
  const unsigned = neg ? cleaned.slice(1) : cleaned;
  const [intPart, fracPart = ""] = unsigned.split(".");
  const prefix = currency === "INR" ? "₹" : currency === "USD" ? "$" : `${currency} `;
  const sign = neg ? "-" : "";

  if (!/^\d+$/.test(intPart)) {
    return `${sign}${prefix}${unsigned}`;
  }
  const groupedInt = formatGroupedIntegerDigits(intPart, currency);
  return fracPart ? `${sign}${prefix}${groupedInt}.${fracPart}` : `${sign}${prefix}${groupedInt}`;
}

function formatSignedInr(value: string): string {
  if (isZeroMoney(value)) {
    return formatInr("0.00");
  }
  return isNegativeMoney(value) ? formatInr(value) : `+${formatInr(value)}`;
}

function formatPercent(value: number | null): string {
  if (value === null) {
    return "—";
  }
  const sign = value > 0 ? "+" : "";
  return `${sign}${value.toFixed(2)}%`;
}

function formatNativeMoney(value: string, currency: string): string {
  const neg = value.startsWith("-");
  const unsigned = neg ? value.slice(1) : value;
  const [intPart, fracRaw = ""] = unsigned.split(".");
  const fracPart = fracRaw.slice(0, 2).padEnd(2, "0");
  return formatMoney(`${neg ? "-" : ""}${intPart}.${fracPart}`, currency);
}

/**
 * Computes exact whole percentages summing to 100 using BigInt largest-remainder apportionment (D-093).
 */
function apportionWholePercents(amounts: readonly string[]): number[] {
  let total = 0n;
  const paiseList = amounts.map((amt) => {
    const p = parsePaise(amt);
    const positive = p > 0n ? p : 0n;
    total += positive;
    return positive;
  });

  if (total <= 0n) {
    return paiseList.map(() => 0);
  }

  const raw = paiseList.map((positive, index) => {
    const scaled = positive * 100n;
    const floor = Number(scaled / total);
    const remainder = scaled % total;
    return { index, floor, remainder };
  });

  const used = raw.reduce((acc, item) => acc + item.floor, 0);
  let remaining = Math.max(0, 100 - used);
  const byRemainder = [...raw].sort((a, b) =>
    a.remainder === b.remainder ? a.index - b.index : a.remainder > b.remainder ? -1 : 1,
  );

  const result = raw.map((item) => item.floor);
  for (let i = 0; i < byRemainder.length && remaining > 0; i += 1) {
    if (byRemainder[i].remainder > 0n) {
      result[byRemainder[i].index] += 1;
      remaining -= 1;
    }
  }
  return result;
}

function formatCostGainPercent(gain: string, cost: string): string | null {
  const gainPaise = parsePaise(gain);
  const costPaise = parsePaise(cost);
  if (costPaise <= 0n) {
    return null;
  }
  const basisPoints = (gainPaise * 10000n) / costPaise;
  const pct = Number(basisPoints) / 100;
  return formatPercent(pct);
}

export function InvestmentsPage() {
  const queryClient = useQueryClient();
  const [activeTab, setActiveTab] = useState<HoldingTab>("mf");
  const [selectedInstrumentId, setSelectedInstrumentId] = useState<number | null>(null);
  const [searchQuery, setSearchQuery] = useState("");
  const [sortBy, setSortBy] = useState<HoldingSort>("value_desc");
  const [showAddSip, setShowAddSip] = useState(false);
  const [previewSource, setPreviewSource] = useState<ImportPreviewSource | null>(null);
  const [sipFeedback, setSipFeedback] = useState<string | null>(null);
  const sipPulse = useConfirmPulse();

  // Add SIP form state
  const [sipPattern, setSipPattern] = useState("");
  const [sipAmount, setSipAmount] = useState("");
  const [sipMatchExact, setSipMatchExact] = useState(true);
  const [sipFrequency, setSipFrequency] = useState<SipFrequency>("monthly");
  const [sipDebitDay, setSipDebitDay] = useState("");
  const [sipSourceAccountId, setSipSourceAccountId] = useState("");
  const [sipStartDate, setSipStartDate] = useState("");
  const [sipError, setSipError] = useState<string | null>(null);

  const investmentsQuery = useQuery({
    queryKey: ["investments"],
    queryFn: fetchInvestments,
  });

  const accountsQuery = useQuery({
    queryKey: ["accounts", "all"],
    queryFn: () => fetchAccounts(true),
  });

  const holdings = investmentsQuery.data ?? [];

  const summary = useMemo(() => {
    const total = sumMoneyStrings(holdings.map((h) => h.valueInr));
    const withCost = holdings.filter((h) => h.costInr !== null);
    const costBasisTotal =
      withCost.length > 0 ? sumMoneyStrings(withCost.map((h) => h.costInr!)) : null;
    const valueOnCostBasis =
      withCost.length > 0 ? sumMoneyStrings(withCost.map((h) => h.valueInr)) : null;
    const totalGain =
      costBasisTotal !== null && valueOnCostBasis !== null
        ? subtractMoneyStrings(valueOnCostBasis, costBasisTotal)
        : null;
    const totalGainPct =
      totalGain !== null && costBasisTotal !== null
        ? formatCostGainPercent(totalGain, costBasisTotal)
        : null;

    const monthlySip = sumMoneyStrings(holdings.map((h) => h.monthlySipTotal));
    const activeSipCount = holdings.reduce((acc, h) => acc + h.activeSipCount, 0);
    const sipFundsCount = holdings.filter((h) => h.activeSipCount > 0).length;

    let latestAsOf: string | null = null;
    for (const h of holdings) {
      if (latestAsOf === null || h.asOf > latestAsOf) {
        latestAsOf = h.asOf;
      }
    }

    const tabTotals = TABS.map((tab) => {
      const items = holdings.filter((h) => matchesTab(h, tab.id));
      return {
        ...tab,
        count: items.length,
        total: sumMoneyStrings(items.map((h) => h.valueInr)),
      };
    });

    const percents = apportionWholePercents(tabTotals.map((t) => t.total));
    const tabBreakdown = tabTotals.map((tab, index) => ({
      ...tab,
      sharePct: percents[index] ?? 0,
    }));

    return {
      total,
      costBasisTotal,
      costCoverageCount: withCost.length,
      totalGain,
      totalGainPct,
      monthlySip,
      activeSipCount,
      sipFundsCount,
      latestAsOf,
      tabBreakdown,
    };
  }, [holdings]);

  const tabHoldings = useMemo(
    () => holdings.filter((h) => matchesTab(h, activeTab)),
    [holdings, activeTab],
  );

  const visibleHoldings = useMemo(() => {
    const trimmed = searchQuery.trim().toLowerCase();
    const filtered = trimmed
      ? tabHoldings.filter(
          (h) =>
            h.name.toLowerCase().includes(trimmed) ||
            (h.isin ?? "").toLowerCase().includes(trimmed) ||
            (h.symbol ?? "").toLowerCase().includes(trimmed) ||
            h.accountName.toLowerCase().includes(trimmed),
        )
      : tabHoldings;

    const sorted = [...filtered];
    sorted.sort((a, b) => {
      if (sortBy === "name_asc") {
        return a.name.localeCompare(b.name);
      }
      if (sortBy === "gain_desc") {
        const gainA = a.unrealisedGainInr ?? a.valueChangeInr;
        const gainB = b.unrealisedGainInr ?? b.valueChangeInr;
        if (gainA === null && gainB === null) {
          return compareMoneyStrings(b.valueInr, a.valueInr);
        }
        if (gainA === null) {
          return 1;
        }
        if (gainB === null) {
          return -1;
        }
        const cmp = compareMoneyStrings(gainB, gainA);
        return cmp !== 0 ? cmp : compareMoneyStrings(b.valueInr, a.valueInr);
      }
      const valueCmp = compareMoneyStrings(b.valueInr, a.valueInr);
      return valueCmp !== 0 ? valueCmp : a.name.localeCompare(b.name);
    });
    return sorted;
  }, [tabHoldings, searchQuery, sortBy]);

  const tabValueTotal = useMemo(
    () => sumMoneyStrings(tabHoldings.map((h) => h.valueInr)),
    [tabHoldings],
  );

  const holdingShareByInstrumentId = useMemo(() => {
    const percents = apportionWholePercents(visibleHoldings.map((h) => h.valueInr));
    const map = new Map<number, number>();
    visibleHoldings.forEach((h, idx) => {
      map.set(h.instrumentId, percents[idx] ?? 0);
    });
    return map;
  }, [visibleHoldings]);

  const effectiveSelectedId = useMemo(() => {
    if (
      selectedInstrumentId !== null &&
      visibleHoldings.some((h) => h.instrumentId === selectedInstrumentId)
    ) {
      return selectedInstrumentId;
    }
    return visibleHoldings[0]?.instrumentId ?? tabHoldings[0]?.instrumentId ?? null;
  }, [selectedInstrumentId, visibleHoldings, tabHoldings]);

  const detailQuery = useQuery({
    queryKey: ["investments", "detail", effectiveSelectedId],
    queryFn: () => fetchInvestmentDetail(effectiveSelectedId!),
    enabled: effectiveSelectedId !== null,
  });

  const bankAccounts = useMemo(
    () => (accountsQuery.data ?? []).filter((a) => !a.archived && a.kind === "savings"),
    [accountsQuery.data],
  );

  function resetSipForm() {
    setSipPattern("");
    setSipAmount("");
    setSipMatchExact(true);
    setSipFrequency("monthly");
    setSipDebitDay("");
    setSipSourceAccountId("");
    setSipStartDate("");
    setSipError(null);
  }

  function invalidateInvestments() {
    void queryClient.invalidateQueries({ queryKey: ["investments"] });
    if (effectiveSelectedId !== null) {
      void queryClient.invalidateQueries({ queryKey: ["investments", "detail", effectiveSelectedId] });
    }
  }

  const createSipMutation = useMutation({
    mutationFn: createSip,
    onSuccess: (created) => {
      resetSipForm();
      setShowAddSip(false);
      setSipFeedback(`Saved SIP matching ${created.labelPattern}`);
      sipPulse.trigger();
      invalidateInvestments();
    },
    onError: (err) => {
      setSipError(toDisplayErrorMessage(err, "Could not add SIP"));
    },
  });

  const toggleSipMutation = useMutation({
    mutationFn: ({ sipId, active }: { sipId: number; active: boolean }) =>
      updateSip(sipId, { active }),
    onSuccess: (updated) => {
      setSipFeedback(updated.active ? "SIP resumed" : "SIP paused");
      sipPulse.trigger();
      invalidateInvestments();
    },
    onError: (err) => setSipError(toDisplayErrorMessage(err, "Could not update SIP")),
  });

  const deleteSipMutation = useMutation({
    mutationFn: (sipId: number) => deleteSip(sipId),
    onSuccess: () => {
      setSipFeedback("Removed SIP rule");
      sipPulse.trigger();
      invalidateInvestments();
    },
    onError: (err) => setSipError(toDisplayErrorMessage(err, "Could not delete SIP")),
  });

  function handleAddSip(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    setSipError(null);

    if (effectiveSelectedId === null) {
      return;
    }

    const pattern = sipPattern.trim();
    if (!pattern) {
      setSipError("Enter statement text to match, such as ICCL or the fund name.");
      return;
    }

    const normalizedAmount = normalizeAmount(sipAmount);
    if (!normalizedAmount || normalizedAmount === "0.00") {
      setSipError("Enter a valid positive SIP amount.");
      return;
    }

    let debitDay: number | null = null;
    if (sipDebitDay.trim()) {
      const parsedDay = Number.parseInt(sipDebitDay.trim(), 10);
      if (!Number.isFinite(parsedDay) || parsedDay < 1 || parsedDay > 31) {
        setSipError("Debit day must be between 1 and 31.");
        return;
      }
      debitDay = parsedDay;
    }

    createSipMutation.mutate({
      instrumentId: effectiveSelectedId,
      accountId: detailQuery.data?.holding.accountId ?? null,
      sourceAccountId: sipSourceAccountId ? Number.parseInt(sipSourceAccountId, 10) : null,
      labelPattern: pattern,
      amount: normalizedAmount,
      matchExactAmount: sipMatchExact,
      debitDay,
      frequency: sipFrequency,
      active: true,
      startDate: sipStartDate.trim() || null,
      endDate: null,
    });
  }

  const activeTabMeta = TABS.find((t) => t.id === activeTab) ?? TABS[0];
  const hasPortfolioValue = parsePaise(summary.total) > 0n;

  return (
    <div className="tt-reveal flex flex-col gap-6">
      <header className="flex flex-col gap-4 sm:flex-row sm:items-start sm:justify-between">
        <div className="min-w-0 flex-1">
          <h1 className="text-title font-medium text-foreground">Investments</h1>
          <p className="mt-1 text-sm text-secondary-foreground">
            Track mutual fund, stock, bond, and NPS holdings from your imported statements, and link recurring SIP
            debits to the mutual funds they fund.
          </p>
        </div>
        <Button asChild variant="outline" size="sm" className="shrink-0 self-start">
          <Link to="/import">
            <span>Import CAS / Holdings</span>
            <ArrowUpRight className="size-icon-sm" strokeWidth={1.5} aria-hidden="true" />
          </Link>
        </Button>
      </header>

      {investmentsQuery.isError ? (
        <ErrorState
          title="Could not load investments"
          message={toDisplayErrorMessage(investmentsQuery.error, "Unable to fetch holdings right now.")}
          onRetry={() => void investmentsQuery.refetch()}
        />
      ) : null}

      {/* Asymmetric Portfolio Overview Band */}
      <section
        aria-label="Portfolio summary"
        className="grid grid-cols-1 gap-4 lg:grid-cols-12"
      >
        <div className="tt-glass-card flex flex-col justify-between gap-5 rounded-xl border border-border p-5 lg:col-span-8">
          <div className="flex flex-wrap items-start justify-between gap-4">
            <div className="min-w-0">
              <div className="flex flex-wrap items-center gap-2 text-xs text-muted-foreground">
                <span>Total holdings</span>
                {summary.latestAsOf ? (
                  <span className="tabular-nums">· As of {formatDateOnly(summary.latestAsOf)}</span>
                ) : null}
              </div>
              <p className="mt-1 text-title font-medium tabular-nums text-foreground sm:text-hero">
                {formatInr(summary.total)}
              </p>
            </div>

            {summary.totalGain !== null && summary.costBasisTotal !== null ? (
              <div className="rounded-lg border border-border bg-surface-raised px-4 py-3 text-right">
                <p className="text-xs text-muted-foreground">
                  Unrealised gain ({summary.costCoverageCount} of {holdings.length} with cost)
                </p>
                <p
                  className={cn(
                    "mt-1 text-base font-medium tabular-nums",
                    isNegativeMoney(summary.totalGain) ? "text-destructive" : "text-positive",
                  )}
                >
                  {formatSignedInr(summary.totalGain)}
                  {summary.totalGainPct ? ` (${summary.totalGainPct})` : ""}
                </p>
                <p className="mt-1 text-xs text-muted-foreground tabular-nums">
                  Invested {formatInr(summary.costBasisTotal)}
                </p>
              </div>
            ) : holdings.length > 0 ? (
              <p className="text-xs text-muted-foreground">
                Cost basis not reported in imported statements
              </p>
            ) : null}
          </div>

          {hasPortfolioValue ? (
            <div className="flex flex-col gap-3 border-t border-border pt-4">
              <div className="flex items-center justify-between gap-2 text-xs">
                <span className="font-medium text-foreground">Asset-class mix</span>
                <span className="text-muted-foreground tabular-nums">
                  {holdings.length} holding{holdings.length === 1 ? "" : "s"}
                </span>
              </div>

              <div
                className="flex h-2 w-full overflow-hidden rounded-sm bg-surface-raised"
                aria-hidden="true"
              >
                {summary.tabBreakdown
                  .filter((item) => parsePaise(item.total) > 0n)
                  .map((item) => (
                    <button
                      key={item.id}
                      type="button"
                      tabIndex={-1}
                      aria-label={`Select ${item.label}`}
                      onClick={() => {
                        setActiveTab(item.id);
                        setShowAddSip(false);
                        setSipError(null);
                      }}
                      style={{
                        width: `${Math.max(2, item.sharePct)}%`,
                        backgroundColor: item.colorVar,
                      }}
                      className="tt-transition-action h-full border-r border-card last:border-r-0 hover:opacity-85"
                    />
                  ))}
              </div>

              <div className="flex flex-wrap gap-x-5 gap-y-2 text-xs">
                {summary.tabBreakdown
                  .filter((item) => item.count > 0 || parsePaise(item.total) > 0n)
                  .map((item) => (
                    <button
                      key={item.id}
                      type="button"
                      onClick={() => {
                        setActiveTab(item.id);
                        setShowAddSip(false);
                        setSipError(null);
                      }}
                      className="tt-transition-action inline-flex items-center gap-2 rounded-sm text-left text-secondary-foreground hover:text-foreground focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-primary/30"
                    >
                      <span
                        aria-hidden="true"
                        style={{ backgroundColor: item.colorVar }}
                        className="inline-block size-2 shrink-0 rounded-sm"
                      />
                      <span>{item.label}</span>
                      <span className="font-medium tabular-nums text-foreground">
                        {formatInr(item.total)} ({item.sharePct}%)
                      </span>
                    </button>
                  ))}
              </div>
            </div>
          ) : null}
        </div>

        <div className="tt-glass-card flex flex-col justify-between gap-4 rounded-xl border border-border p-5 lg:col-span-4">
          <div>
            <p className="text-xs text-muted-foreground">Active SIPs</p>
            <p className="mt-1 text-figure font-medium tabular-nums text-foreground">
              {formatInr(summary.monthlySip)}/mo
            </p>
            <p className="mt-2 text-xs text-secondary-foreground tabular-nums">
              {summary.activeSipCount > 0
                ? `${summary.activeSipCount} active rule${summary.activeSipCount === 1 ? "" : "s"} linked across ${summary.sipFundsCount} fund${summary.sipFundsCount === 1 ? "" : "s"}`
                : "No active SIP rules linked yet"}
            </p>
          </div>

          <div className="border-t border-border pt-3 text-xs text-muted-foreground">
            Select any mutual fund or ETF below to match bank debits to statement installments.
          </div>
        </div>
      </section>

      {/* Spacious Asset-Class Selector Cards */}
      <div
        className="grid grid-cols-1 gap-3 sm:grid-cols-2 lg:grid-cols-3"
        role="tablist"
        aria-label="Investment categories"
      >
        {summary.tabBreakdown.map((tab) => {
          const isSelected = activeTab === tab.id;
          return (
            <button
              key={tab.id}
              type="button"
              role="tab"
              aria-selected={isSelected}
              onClick={() => {
                setActiveTab(tab.id);
                setShowAddSip(false);
                setSipError(null);
              }}
              className={cn(
                "tt-transition-action flex min-w-0 flex-col gap-2 rounded-lg border p-4 text-left outline-none focus-visible:ring-2 focus-visible:ring-primary/30",
                isSelected
                  ? "border-primary bg-primary-soft"
                  : "tt-glass-card border-border hover:bg-surface-raised",
              )}
            >
              <div className="flex w-full items-center justify-between gap-2">
                <span className="inline-flex min-w-0 items-center gap-2 text-sm font-medium text-foreground">
                  <span
                    aria-hidden="true"
                    style={{ backgroundColor: tab.colorVar }}
                    className="inline-block size-2 shrink-0 rounded-sm"
                  />
                  <span>{tab.label}</span>
                </span>
                <span className="shrink-0 font-mono text-xs text-muted-foreground tabular-nums">
                  ({tab.count})
                </span>
              </div>

              <div className="flex w-full flex-wrap items-baseline justify-between gap-2">
                <span className="text-base font-medium tabular-nums text-foreground whitespace-nowrap">
                  {formatInr(tab.total)}
                </span>
                {hasPortfolioValue ? (
                  <span className="shrink-0 text-xs tabular-nums text-muted-foreground">
                    {tab.sharePct}% of portfolio
                  </span>
                ) : null}
              </div>
            </button>
          );
        })}
      </div>

      {investmentsQuery.isLoading ? (
        <LoadingState label="Loading holdings..." />
      ) : tabHoldings.length === 0 ? (
        <EmptyState
          illustration={<MascotIllustration size="md" />}
          title={`No ${activeTabMeta.label.toLowerCase()} imported yet`}
          description={
            <>
              Import a CDSL CAS PDF (or INDmoney holdings file for US stocks) on{" "}
              <Link to="/import" className="font-medium text-primary underline">
                Import
              </Link>{" "}
              to populate this category.
            </>
          }
        />
      ) : (
        <div className="grid grid-cols-1 gap-6 xl:grid-cols-12">
          {/* Holdings list */}
          <aside
            className="tt-glass-card flex flex-col overflow-hidden rounded-xl border border-border xl:col-span-5"
            aria-label="Holdings list"
          >
            <div className="flex flex-col gap-3 border-b border-border p-4">
              <div className="flex items-center justify-between gap-2">
                <h2 className="text-sm font-medium text-foreground">{activeTabMeta.label}</h2>
                <span className="text-xs text-muted-foreground tabular-nums">
                  {visibleHoldings.length} of {tabHoldings.length} · {formatInr(tabValueTotal)}
                </span>
              </div>

              <div className="grid grid-cols-1 gap-2 sm:grid-cols-2">
                <div className="tt-transition-action flex h-nav-row items-center gap-2 rounded-md border border-input bg-input-bg px-3 focus-within:border-primary focus-within:ring-2 focus-within:ring-primary/30">
                  <Search
                    className="size-icon-sm shrink-0 text-muted-foreground"
                    strokeWidth={1.5}
                    aria-hidden="true"
                  />
                  <input
                    type="text"
                    value={searchQuery}
                    onChange={(e) => setSearchQuery(e.target.value)}
                    aria-label="Search holdings"
                    placeholder="Search name or ISIN"
                    className="h-full min-w-0 flex-1 bg-transparent text-xs text-foreground placeholder:text-muted-foreground outline-none"
                  />
                  {searchQuery ? (
                    <button
                      type="button"
                      aria-label="Clear search"
                      onClick={() => setSearchQuery("")}
                      className="tt-transition-action shrink-0 text-muted-foreground hover:text-foreground"
                    >
                      <X className="size-icon-sm" strokeWidth={1.5} aria-hidden="true" />
                    </button>
                  ) : null}
                </div>

                <select
                  aria-label="Sort holdings"
                  value={sortBy}
                  onChange={(e) => setSortBy(e.target.value as HoldingSort)}
                  className="h-nav-row w-full rounded-md border border-input bg-input-bg px-3 text-xs text-foreground outline-none focus:border-primary focus:ring-2 focus:ring-primary/30"
                >
                  <option value="value_desc">Value: high to low</option>
                  <option value="gain_desc">Gain: high to low</option>
                  <option value="name_asc">Name: A to Z</option>
                </select>
              </div>
            </div>

            <div className="tt-rubberband-scroll flex max-h-review-panel flex-col gap-3 overflow-y-auto p-4">
              {visibleHoldings.length === 0 ? (
                <div className="rounded-lg border border-border bg-card p-5 text-sm text-secondary-foreground">
                  No holdings match the current search.{" "}
                  <button
                    type="button"
                    onClick={() => setSearchQuery("")}
                    className="font-medium text-primary underline"
                  >
                    Clear search
                  </button>
                </div>
              ) : (
                visibleHoldings.map((item) => {
                  const isSelected = item.instrumentId === effectiveSelectedId;
                  const classShare = holdingShareByInstrumentId.get(item.instrumentId) ?? 0;
                  return (
                    <button
                      key={item.instrumentId}
                      type="button"
                      aria-current={isSelected ? "true" : undefined}
                      onClick={() => {
                        setSelectedInstrumentId(item.instrumentId);
                        setShowAddSip(false);
                        setSipError(null);
                      }}
                      className={cn(
                        "tt-transition-action flex w-full min-w-0 flex-col gap-3 rounded-lg border p-4 text-left outline-none focus-visible:ring-2 focus-visible:ring-primary/30",
                        isSelected
                          ? "border-primary bg-primary-soft"
                          : "border-border bg-card hover:bg-surface-raised",
                      )}
                    >
                      <div className="flex items-start justify-between gap-3">
                        <div className="min-w-0 flex-1">
                          <span className="block text-sm font-medium text-foreground">
                            {item.name}
                          </span>
                          <span className="mt-1 block text-xs text-muted-foreground">
                            {item.accountName}
                            {item.symbol ? ` · ${item.symbol}` : ""}
                          </span>
                        </div>
                        <div className="shrink-0 text-right tabular-nums">
                          <span className="block text-sm font-medium text-foreground whitespace-nowrap">
                            {formatInr(item.valueInr)}
                          </span>
                          <span className="mt-1 block text-xs text-muted-foreground whitespace-nowrap">
                            {classShare}% of tab
                          </span>
                        </div>
                      </div>

                      <div className="flex flex-wrap items-center justify-between gap-2 border-t border-border pt-2 text-xs">
                        <span className="tabular-nums text-secondary-foreground">
                          {formatUnits(item.units, item.currency)} units @{" "}
                          {formatUnitPrice(item.price, item.currency)}
                        </span>
                        {item.unrealisedGainInr !== null ? (
                          <span
                            className={cn(
                              "font-medium tabular-nums whitespace-nowrap",
                              isNegativeMoney(item.unrealisedGainInr)
                                ? "text-destructive"
                                : "text-positive",
                            )}
                          >
                            {formatSignedInr(item.unrealisedGainInr)} (
                            {formatPercent(item.unrealisedGainPercent)})
                          </span>
                        ) : item.valueChangeInr !== null ? (
                          <span
                            className={cn(
                              "font-medium tabular-nums whitespace-nowrap",
                              isNegativeMoney(item.valueChangeInr)
                                ? "text-destructive"
                                : "text-positive",
                            )}
                          >
                            {formatSignedInr(item.valueChangeInr)} vs prev
                          </span>
                        ) : null}
                      </div>

                      {item.activeSipCount > 0 ? (
                        <div>
                          <StatusBadge
                            tone="info"
                            label={`${item.activeSipCount} SIP · ${formatInr(item.monthlySipTotal)}/mo`}
                          />
                        </div>
                      ) : null}
                    </button>
                  );
                })
              )}
            </div>
          </aside>

          {/* Holding detail */}
          <section className="tt-glass-card flex flex-col gap-5 rounded-xl border border-border p-5 xl:col-span-7">
            {detailQuery.isLoading || !detailQuery.data ? (
              <LoadingState label="Loading holding details..." />
            ) : (
              <>
                <div className="flex flex-wrap items-start justify-between gap-4 border-b border-border pb-4">
                  <div className="min-w-0 flex-1">
                    <div className="flex flex-wrap items-center gap-2">
                      <StatusBadge
                        tone="neutral"
                        label={formatHoldingKind(detailQuery.data.holding.kind)}
                      />
                      <StatusBadge
                        tone={originTone(detailQuery.data.holding.origin)}
                        label={formatOriginLabel(detailQuery.data.holding.origin)}
                      />
                      {detailQuery.data.holding.isin ? (
                        <span className="font-mono text-xs text-muted-foreground">
                          {detailQuery.data.holding.isin}
                        </span>
                      ) : null}
                      {detailQuery.data.holding.symbol ? (
                        <span className="font-mono text-xs text-muted-foreground">
                          {detailQuery.data.holding.symbol}
                        </span>
                      ) : null}
                    </div>
                    <h2 className="mt-2 text-base font-medium text-foreground">
                      {detailQuery.data.holding.name}
                    </h2>
                    <p className="mt-1 text-xs text-muted-foreground">
                      {detailQuery.data.holding.accountName} · As of{" "}
                      {formatDateOnly(detailQuery.data.holding.asOf)}
                    </p>
                  </div>

                  <div className="shrink-0 text-right">
                    <p className="text-xs text-muted-foreground">Current value</p>
                    <p className="mt-1 text-figure font-medium tabular-nums text-foreground whitespace-nowrap">
                      {formatInr(detailQuery.data.holding.valueInr)}
                    </p>
                    {detailQuery.data.holding.unrealisedGainInr !== null ? (
                      <p
                        className={cn(
                          "mt-1 text-xs font-medium tabular-nums",
                          isNegativeMoney(detailQuery.data.holding.unrealisedGainInr)
                            ? "text-destructive"
                            : "text-positive",
                        )}
                      >
                        {formatSignedInr(detailQuery.data.holding.unrealisedGainInr)} (
                        {formatPercent(detailQuery.data.holding.unrealisedGainPercent)})
                      </p>
                    ) : null}
                  </div>
                </div>

                {/* Spacious 2-column detail metrics so full numbers fit without wrapping */}
                <div className="grid grid-cols-1 gap-3 sm:grid-cols-2">
                  <div className="rounded-lg border border-border bg-card p-4">
                    <p className="text-xs text-muted-foreground">
                      Units &amp; {detailQuery.data.holding.kind === "mf" ? "NAV" : "price"}
                    </p>
                    <p className="mt-1 text-base font-medium tabular-nums text-foreground">
                      {formatUnits(
                        detailQuery.data.holding.units,
                        detailQuery.data.holding.currency,
                      )}{" "}
                      units
                    </p>
                    <p className="mt-1 text-xs tabular-nums text-muted-foreground">
                      At{" "}
                      {formatUnitPrice(
                        detailQuery.data.holding.price,
                        detailQuery.data.holding.currency,
                      )}
                    </p>
                  </div>

                  <div className="rounded-lg border border-border bg-card p-4">
                    <p className="text-xs text-muted-foreground">Invested cost</p>
                    <p className="mt-1 text-base font-medium tabular-nums text-foreground">
                      {detailQuery.data.holding.costInr
                        ? formatInr(detailQuery.data.holding.costInr)
                        : "Not in CAS"}
                    </p>
                    <p className="mt-1 text-xs tabular-nums text-muted-foreground">
                      {detailQuery.data.holding.unrealisedGainInr !== null
                        ? `Unrealised gain ${formatSignedInr(detailQuery.data.holding.unrealisedGainInr)}`
                        : "Cost basis unavailable in snapshot"}
                    </p>
                  </div>

                  <div className="rounded-lg border border-border bg-card p-4">
                    <p className="text-xs text-muted-foreground">Change vs previous</p>
                    <p
                      className={cn(
                        "mt-1 text-base font-medium tabular-nums",
                        detailQuery.data.holding.valueChangeInr === null
                          ? "text-muted-foreground"
                          : isNegativeMoney(detailQuery.data.holding.valueChangeInr)
                            ? "text-destructive"
                            : "text-positive",
                      )}
                    >
                      {detailQuery.data.holding.valueChangeInr !== null
                        ? formatSignedInr(detailQuery.data.holding.valueChangeInr)
                        : "—"}
                    </p>
                    <p className="mt-1 text-xs tabular-nums text-muted-foreground">
                      {detailQuery.data.holding.previousAsOf
                        ? `Since ${formatDateOnly(detailQuery.data.holding.previousAsOf)}`
                        : "Single snapshot recorded"}
                    </p>
                  </div>

                  <div className="rounded-lg border border-border bg-card p-4">
                    <p className="text-xs text-muted-foreground">Custody &amp; history</p>
                    <p className="mt-1 text-base font-medium text-foreground">
                      {detailQuery.data.holding.accountName}
                    </p>
                    <p className="mt-1 text-xs tabular-nums text-muted-foreground">
                      {detailQuery.data.holding.historyCount} snapshot
                      {detailQuery.data.holding.historyCount === 1 ? "" : "s"} ·{" "}
                      {detailQuery.data.holding.currency}
                    </p>
                  </div>
                </div>

                {/* Valuation trajectory chart when 2+ snapshots exist */}
                <HoldingValuationChart
                  holdingName={detailQuery.data.holding.name}
                  currency={detailQuery.data.holding.currency}
                  snapshots={detailQuery.data.snapshots}
                />

                {/* SIPs & matched bank lines (Mutual Funds & ETFs only) */}
                {isSipEligible(detailQuery.data.holding) ? (
                  <div className="flex flex-col gap-4 border-t border-border pt-4">
                    <div className="flex flex-wrap items-center justify-between gap-3">
                      <div className="min-w-0">
                        <h3 className="text-sm font-medium text-foreground">
                          SIPs &amp; linked statement lines
                        </h3>
                        <p className="mt-1 text-xs text-muted-foreground">
                          Connect recurring bank debits to this fund using statement text and amount.
                        </p>
                      </div>
                      <ConfirmPulse active={sipPulse.active} pulseKey={sipPulse.pulseKey}>
                        <Button
                          type="button"
                          size="sm"
                          variant={showAddSip ? "outline" : "default"}
                          onClick={() => {
                            setShowAddSip((prev) => !prev);
                            setSipError(null);
                          }}
                        >
                          <Plus className="size-icon-sm" strokeWidth={1.5} aria-hidden="true" />
                          {showAddSip ? "Close form" : "Add SIP"}
                        </Button>
                      </ConfirmPulse>
                    </div>

                    {sipFeedback ? (
                      <p role="status" className="text-xs font-medium text-positive">
                        {sipFeedback}
                      </p>
                    ) : null}

                    <DisclosurePanel open={showAddSip}>
                      <form
                        onSubmit={handleAddSip}
                        className="flex flex-col gap-4 rounded-lg border border-border bg-surface-raised p-4"
                      >
                        <div className="grid grid-cols-1 gap-3 sm:grid-cols-2">
                          <label className="flex flex-col gap-1 text-xs font-medium text-foreground">
                            Statement text to match
                            <input
                              type="text"
                              value={sipPattern}
                              onChange={(e) => setSipPattern(e.target.value)}
                              placeholder="ICCL, BSE StAR, or fund name"
                              className="h-nav-row rounded-md border border-input bg-input-bg px-3 text-xs font-normal text-foreground outline-none focus:border-primary focus:ring-2 focus:ring-primary/30"
                            />
                          </label>
                          <div className="flex flex-col gap-1">
                            <label
                              htmlFor="sip-amount-input"
                              className="text-xs font-medium text-foreground"
                            >
                              SIP amount (₹)
                            </label>
                            <InrMoneyInput
                              id="sip-amount-input"
                              size="sm"
                              placeholder="5,000"
                              value={sipAmount}
                              onChange={setSipAmount}
                            />
                          </div>
                          <label className="flex flex-col gap-1 text-xs font-medium text-foreground">
                            Frequency
                            <select
                              value={sipFrequency}
                              onChange={(e) => setSipFrequency(e.target.value as SipFrequency)}
                              className="h-nav-row rounded-md border border-input bg-input-bg px-2 text-xs font-normal text-foreground outline-none focus:border-primary focus:ring-2 focus:ring-primary/30"
                            >
                              <option value="monthly">Monthly</option>
                              <option value="quarterly">Quarterly</option>
                              <option value="weekly">Weekly</option>
                            </select>
                          </label>
                          <label className="flex flex-col gap-1 text-xs font-medium text-foreground">
                            Debit day (optional, 1–31)
                            <input
                              type="number"
                              min={1}
                              max={31}
                              value={sipDebitDay}
                              onChange={(e) => setSipDebitDay(e.target.value)}
                              placeholder="5"
                              className="h-nav-row rounded-md border border-input bg-input-bg px-3 text-xs font-normal text-foreground outline-none focus:border-primary focus:ring-2 focus:ring-primary/30"
                            />
                          </label>
                          <label className="flex flex-col gap-1 text-xs font-medium text-foreground">
                            Bank account (optional)
                            <select
                              value={sipSourceAccountId}
                              onChange={(e) => setSipSourceAccountId(e.target.value)}
                              className="h-nav-row rounded-md border border-input bg-input-bg px-2 text-xs font-normal text-foreground outline-none focus:border-primary focus:ring-2 focus:ring-primary/30"
                            >
                              <option value="">Any savings account</option>
                              {bankAccounts.map((acc) => (
                                <option key={acc.id} value={acc.id}>
                                  {acc.name}
                                </option>
                              ))}
                            </select>
                          </label>
                          <label className="flex flex-col gap-1 text-xs font-medium text-foreground">
                            Start date (optional)
                            <input
                              type="date"
                              value={sipStartDate}
                              onChange={(e) => setSipStartDate(e.target.value)}
                              className="h-nav-row rounded-md border border-input bg-input-bg px-3 text-xs font-normal text-foreground outline-none focus:border-primary focus:ring-2 focus:ring-primary/30"
                            />
                          </label>
                        </div>

                        <label className="flex items-center gap-2 text-xs text-foreground">
                          <input
                            type="checkbox"
                            checked={sipMatchExact}
                            onChange={(e) => setSipMatchExact(e.target.checked)}
                          />
                          Match exact amount (recommended when multiple SIPs share the same clearing text)
                        </label>

                        {sipError ? (
                          <p className="text-xs font-medium text-destructive" role="alert">
                            {sipError}
                          </p>
                        ) : null}

                        <div className="flex gap-2">
                          <Button type="submit" size="sm" disabled={createSipMutation.isPending}>
                            {createSipMutation.isPending ? "Saving..." : "Save SIP"}
                          </Button>
                          <Button
                            type="button"
                            size="sm"
                            variant="outline"
                            onClick={() => {
                              resetSipForm();
                              setShowAddSip(false);
                            }}
                          >
                            Cancel
                          </Button>
                        </div>
                      </form>
                    </DisclosurePanel>

                    {detailQuery.data.sips.length === 0 ? (
                      <p className="text-xs text-muted-foreground">
                        No SIP rules linked to this mutual fund yet.
                      </p>
                    ) : (
                      <div className="flex flex-col gap-2">
                        {detailQuery.data.sips.map((sip: Sip) => (
                          <div
                            key={sip.id}
                            className="flex flex-wrap items-center justify-between gap-3 rounded-lg border border-border bg-card p-3 text-xs"
                          >
                            <div className="flex min-w-0 flex-1 flex-wrap items-center gap-2">
                              <StatusBadge
                                tone={sip.active ? "ok" : "neutral"}
                                label={sip.active ? "Active" : "Paused"}
                              />
                              <span className="font-medium tabular-nums text-foreground whitespace-nowrap">
                                {formatInr(sip.amount)} · {SIP_FREQUENCY_LABELS[sip.frequency]}
                              </span>
                              {sip.debitDay ? (
                                <span className="text-muted-foreground tabular-nums">
                                  Day {sip.debitDay}
                                </span>
                              ) : null}
                              <span className="text-muted-foreground">
                                Match <code className="font-mono text-foreground">{sip.labelPattern}</code>
                                {sip.matchExactAmount ? " (exact)" : ""}
                              </span>
                              {sip.sourceAccountName ? (
                                <span className="text-muted-foreground">from {sip.sourceAccountName}</span>
                              ) : null}
                              <span className="text-muted-foreground tabular-nums">
                                · {sip.matchedLinesCount} matched line
                                {sip.matchedLinesCount === 1 ? "" : "s"}
                              </span>
                            </div>

                            <div className="flex shrink-0 items-center gap-2">
                              <Button
                                type="button"
                                size="xs"
                                variant="outline"
                                onClick={() =>
                                  toggleSipMutation.mutate({ sipId: sip.id, active: !sip.active })
                                }
                              >
                                {sip.active ? "Pause" : "Resume"}
                              </Button>
                              <Button
                                type="button"
                                size="xs"
                                variant="outline"
                                aria-label={`Delete SIP ${sip.labelPattern}`}
                                onClick={() => deleteSipMutation.mutate(sip.id)}
                              >
                                <Trash2
                                  className="size-icon-sm text-destructive"
                                  strokeWidth={1.5}
                                  aria-hidden="true"
                                />
                              </Button>
                            </div>
                          </div>
                        ))}
                      </div>
                    )}

                    {/* Matched bank statement SIP lines */}
                    <div>
                      <h4 className="mb-2 text-xs font-medium text-foreground">
                        Matched SIP statement lines ({detailQuery.data.matchedSipLines.length})
                      </h4>
                      {detailQuery.data.matchedSipLines.length === 0 ? (
                        <p className="text-xs text-muted-foreground">
                          No matching bank debit lines found yet. Check the statement text pattern or import
                          bank statements.
                        </p>
                      ) : (
                        <div className="overflow-hidden rounded-lg border border-border bg-card px-4 py-1">
                          <DataTable ariaLabel="Matched SIP statement lines" tableClassName="text-xs">
                            <DataTableHead>
                              <tr>
                                <DataTableHeaderCell>Date</DataTableHeaderCell>
                                <DataTableHeaderCell>Account</DataTableHeaderCell>
                                <DataTableHeaderCell>Description</DataTableHeaderCell>
                                <DataTableHeaderCell>Label</DataTableHeaderCell>
                                <DataTableHeaderCell align="right">Amount</DataTableHeaderCell>
                              </tr>
                            </DataTableHead>
                            <DataTableBody>
                              {detailQuery.data.matchedSipLines.map((line) => (
                                <DataTableRow
                                  key={`${line.sipId}-${line.statementLineId}`}
                                  dense
                                >
                                  <DataTableCell className="whitespace-nowrap tabular-nums text-foreground">
                                    {formatDateOnly(line.postingDate)}
                                  </DataTableCell>
                                  <DataTableCell className="whitespace-nowrap text-secondary-foreground">
                                    {line.accountName}
                                  </DataTableCell>
                                  <DataTableCell className="text-foreground">
                                    <div className="flex items-center gap-2">
                                      <span>{line.description}</span>
                                      <LineSourceInfo
                                        sourceDocumentId={line.sourceDocumentId}
                                        sourceFilename={line.sourceFilename}
                                        onOpenPreview={() =>
                                          setPreviewSource({
                                            documentId: line.sourceDocumentId,
                                            filename:
                                              line.sourceFilename ?? `Document #${line.sourceDocumentId}`,
                                            accountId: line.accountId,
                                            highlightLine: {
                                              postingDate: line.postingDate,
                                              amount: line.amount,
                                              direction: "D",
                                              description: line.description,
                                            },
                                          })
                                        }
                                      />
                                    </div>
                                  </DataTableCell>
                                  <DataTableCell>
                                    <StatusBadge
                                      tone={line.effectiveEntryKind === "investment" ? "ok" : "warn"}
                                      label={formatEntryKind(line.effectiveEntryKind)}
                                    />
                                  </DataTableCell>
                                  <DataTableCell align="right" numeric className="whitespace-nowrap text-foreground">
                                    {formatInr(line.amount)}
                                  </DataTableCell>
                                </DataTableRow>
                              ))}
                            </DataTableBody>
                          </DataTable>
                        </div>
                      )}
                    </div>
                  </div>
                ) : (
                  <p className="rounded-lg border border-border bg-surface-raised p-4 text-xs text-secondary-foreground">
                    Statement holding snapshot only (units, price, and market value from your imported
                    CAS/holdings).
                  </p>
                )}

                {/* Snapshot history table */}
                <div className="border-t border-border pt-4">
                  <h3 className="mb-2 text-sm font-medium text-foreground">
                    Snapshot history ({detailQuery.data.snapshots.length})
                  </h3>
                  <div className="overflow-hidden rounded-lg border border-border bg-card px-4 py-1">
                    <DataTable ariaLabel="Snapshot history" tableClassName="text-xs">
                      <DataTableHead>
                        <tr>
                          <DataTableHeaderCell>As of</DataTableHeaderCell>
                          <DataTableHeaderCell align="right">Units</DataTableHeaderCell>
                          <DataTableHeaderCell align="right">
                            {detailQuery.data.holding.kind === "mf" ? "NAV" : "Price"}
                          </DataTableHeaderCell>
                          <DataTableHeaderCell align="right">Cost</DataTableHeaderCell>
                          <DataTableHeaderCell align="right">Value</DataTableHeaderCell>
                          <DataTableHeaderCell>Source</DataTableHeaderCell>
                        </tr>
                      </DataTableHead>
                      <DataTableBody>
                        {detailQuery.data.snapshots.map((snap) => (
                          <DataTableRow key={snap.id} dense>
                            <DataTableCell className="whitespace-nowrap tabular-nums text-foreground">
                              {formatDateOnly(snap.asOf)}
                            </DataTableCell>
                            <DataTableCell align="right" numeric className="text-foreground">
                              {formatUnits(snap.units, snap.currency)}
                            </DataTableCell>
                            <DataTableCell align="right" numeric className="text-foreground">
                              {formatUnitPrice(snap.price, snap.currency)}
                            </DataTableCell>
                            <DataTableCell align="right" numeric className="text-muted-foreground">
                              {snap.costInr ? formatInr(snap.costInr) : "—"}
                            </DataTableCell>
                            <DataTableCell align="right" numeric className="font-medium text-foreground">
                              {formatInr(snap.valueInr)}
                              {snap.currency !== "INR" ? (
                                <span className="ml-2 font-normal text-muted-foreground">
                                  ({formatNativeMoney(snap.value, snap.currency)})
                                </span>
                              ) : null}
                            </DataTableCell>
                            <DataTableCell>
                              <StatusBadge
                                tone={originTone(snap.origin)}
                                label={formatOriginLabel(snap.origin)}
                              />
                            </DataTableCell>
                          </DataTableRow>
                        ))}
                      </DataTableBody>
                    </DataTable>
                  </div>
                </div>
              </>
            )}
          </section>
        </div>
      )}

      <ImportPreviewDialog
        source={previewSource}
        accounts={accountsQuery.data ?? []}
        onClose={() => setPreviewSource(null)}
      />
    </div>
  );
}
