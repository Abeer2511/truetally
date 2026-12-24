import { useMemo, useState } from "react";
import { useQuery } from "@tanstack/react-query";
import {
  ArrowRight,
  CheckCircle2,
  ChevronRight,
  FileWarning,
  GitCompareArrows,
  Inbox,
  ShieldCheck,
} from "lucide-react";
import { Link } from "react-router";
import { useLedgerFilters } from "@/app/LedgerFilterContext";
import { useSelectedMonth } from "@/app/MonthContext";
import {
  fetchAccounts,
  fetchCategories,
  fetchEntries,
  fetchExtractionReviews,
  fetchMonthlySpending,
  fetchMonths,
  fetchSpendingTrend,
  fetchTransfers,
  type Account,
  type Category,
  type EntryItem,
} from "@/api/client";
import { ImportPreviewDialog, type ImportPreviewSource } from "@/features/import/ImportPreviewDialog";
import { formatDateOnly, formatYearMonthLabel, getYearMonthBounds, shiftYearMonth } from "@/lib/dates";
import { toDisplayErrorMessage } from "@/lib/errors";
import {
  absMoneyString,
  formatInr,
  formatSharePercent,
  isNegativeMoney,
  isZeroMoney,
  moneyToChartPercent,
  parsePaise,
  subtractMoneyStrings,
  sumMoneyStrings,
} from "@/lib/money";
import { cn } from "@/lib/utils";
import {
  DataTable,
  DataTableBody,
  DataTableCell,
  DataTableHead,
  DataTableHeaderCell,
  DataTableRow,
} from "@/ui/data-table";
import { MascotIllustration } from "@/ui/mascot";
import { MaskReveal } from "@/ui/mask-reveal";
import { MoneyFigure } from "@/ui/money-figure";
import { ErrorState, LoadingState } from "@/ui/state-panels";
import { StatusBadge } from "@/ui/status-badge";
import { VaultCard } from "@/ui/vault-card";
import { WidgetCard } from "@/ui/widget-card";
import { AllocationDotMatrix } from "./AllocationDotMatrix";
import { DashboardChartCard } from "./DashboardChartCard";
import { EntryDetailDrawer, MetricBreakdownDrawer, type MetricDrawerKind } from "./DashboardDrawers";

type RecentFilter = "all" | "spend" | "income" | "transfer" | "unclassified";

// Hairlines between tally cells: 2 x 2 on narrow screens, 1 x 4 on laptop width.
const TALLY_CELL_BORDERS = [
  "",
  "border-l border-rule",
  "border-t border-rule lg:border-t-0 lg:border-l",
  "border-l border-t border-rule lg:border-t-0",
];

const ENTRY_KIND_LABELS: Record<string, string> = {
  spend: "Spend",
  income: "Income",
  transfer: "Transfer",
  card_payment: "Card payment",
  investment: "Investment",
  refund: "Refund",
  opening_balance: "Opening balance",
  adjustment: "Adjustment",
  unclassified: "Unclassified",
};

function formatEntryHeadlineAmount(entry: EntryItem): { text: string; toneClass: string } {
  const positivePostings = entry.postings.filter((p) => !isNegativeMoney(p.amount) && !isZeroMoney(p.amount));
  const total = positivePostings.length > 0
    ? sumMoneyStrings(positivePostings.map((p) => p.amount))
    : "0.00";

  if (entry.kind === "income" || entry.kind === "refund") {
    return { text: `+${formatInr(total)}`, toneClass: "text-positive" };
  }
  if (entry.kind === "spend") {
    return { text: `-${formatInr(total)}`, toneClass: "text-foreground" };
  }
  if (entry.kind === "unclassified") {
    return { text: formatInr(total), toneClass: "text-warning" };
  }
  return { text: formatInr(total), toneClass: "text-secondary-foreground" };
}

function matchesRecentFilter(entry: EntryItem, filter: RecentFilter): boolean {
  if (filter === "all") {
    return true;
  }
  if (filter === "income") {
    return entry.kind === "income" || entry.kind === "refund";
  }
  if (filter === "transfer") {
    return entry.kind === "transfer" || entry.kind === "card_payment" || entry.kind === "investment";
  }
  return entry.kind === filter;
}

export function DashboardPage() {
  const { selectedMonth, setSelectedMonth } = useSelectedMonth();
  const { openPeriodInReviewLines } = useLedgerFilters();
  const [metricDrawer, setMetricDrawer] = useState<MetricDrawerKind>(null);
  const [selectedEntry, setSelectedEntry] = useState<EntryItem | null>(null);
  const [recentFilter, setRecentFilter] = useState<RecentFilter>("all");
  const [previewSource, setPreviewSource] = useState<ImportPreviewSource | null>(null);

  const periodBounds = useMemo(() => getYearMonthBounds([selectedMonth]), [selectedMonth]);
  const trendFrom = useMemo(() => shiftYearMonth(selectedMonth, -5), [selectedMonth]);
  const periodLabel = formatYearMonthLabel(selectedMonth);

  const reviewLinesHref = useMemo(() => {
    if (!periodBounds) {
      return "/review?tab=lines";
    }
    const params = new URLSearchParams({
      tab: "lines",
      from: periodBounds.from,
      to: periodBounds.to,
    });
    return `/review?${params.toString()}`;
  }, [periodBounds]);

  const spendingQuery = useQuery({
    queryKey: ["spending", "monthly", selectedMonth],
    queryFn: () => fetchMonthlySpending(selectedMonth),
    retry: false,
  });

  const trendQuery = useQuery({
    queryKey: ["spending", "trend", trendFrom, selectedMonth],
    queryFn: () => fetchSpendingTrend(trendFrom, selectedMonth),
    retry: false,
  });

  const accountsQuery = useQuery({
    queryKey: ["accounts", "active"],
    queryFn: () => fetchAccounts(false),
    retry: false,
  });

  const categoriesQuery = useQuery({
    queryKey: ["categories"],
    queryFn: fetchCategories,
    retry: false,
  });

  const transfersQuery = useQuery({
    queryKey: ["transfers", "suggested"],
    queryFn: () => fetchTransfers("suggested"),
    retry: false,
  });

  const extractionReviewsQuery = useQuery({
    queryKey: ["extraction-reviews", "open"],
    queryFn: () => fetchExtractionReviews("open"),
    retry: false,
  });

  const monthsQuery = useQuery({
    queryKey: ["months"],
    queryFn: fetchMonths,
    retry: false,
  });

  const recentEntriesQuery = useQuery({
    queryKey: ["entries", "recent", selectedMonth],
    queryFn: () =>
      fetchEntries({
        from: periodBounds?.from,
        to: periodBounds?.to,
        limit: 12,
      }),
    retry: false,
  });

  const spending = spendingQuery.data ?? null;
  const trend = trendQuery.data ?? [];
  const activeAccounts = accountsQuery.data ?? [];
  const pendingTransfersCount = transfersQuery.data?.length ?? 0;
  const openExtractionCount = extractionReviewsQuery.data?.length ?? 0;
  const allRecentEntries = recentEntriesQuery.data?.items ?? [];

  const accountsById = useMemo(() => {
    const map = new Map<number, Account>();
    for (const acc of activeAccounts) {
      map.set(acc.id, acc);
    }
    return map;
  }, [activeAccounts]);

  const categoriesById = useMemo(() => {
    const map = new Map<number, Category>();
    for (const cat of categoriesQuery.data ?? []) {
      map.set(cat.id, cat);
    }
    return map;
  }, [categoriesQuery.data]);

  const filteredRecentEntries = useMemo(
    () => allRecentEntries.filter((e) => matchesRecentFilter(e, recentFilter)).slice(0, 8),
    [allRecentEntries, recentFilter],
  );

  const currentMonthState = useMemo(
    () => monthsQuery.data?.find((m) => m.yearMonth === selectedMonth) ?? null,
    [monthsQuery.data, selectedMonth],
  );

  const openLoanAccounts = useMemo(
    () =>
      [...activeAccounts]
        .filter((account) => account.kind === "money_lent" && !isZeroMoney(account.balance))
        .sort((a, b) => {
          const absA = parsePaise(absMoneyString(a.balance));
          const absB = parsePaise(absMoneyString(b.balance));
          return absB > absA ? 1 : absB < absA ? -1 : 0;
        }),
    [activeAccounts],
  );

  const maxLoanAmount = useMemo(() => {
    if (openLoanAccounts.length === 0) {
      return "0.00";
    }
    return absMoneyString(openLoanAccounts[0].balance);
  }, [openLoanAccounts]);

  const totalOpenLoans = useMemo(
    () =>
      openLoanAccounts.length > 0
        ? sumMoneyStrings(openLoanAccounts.map((a) => a.balance))
        : "0.00",
    [openLoanAccounts],
  );

  const netCashflow = useMemo(() => {
    if (!spending) {
      return "0.00";
    }
    return subtractMoneyStrings(spending.incomeBase, spending.total);
  }, [spending]);

  const reviewItemsCount =
    (spending?.unlabelled.count ?? 0)
    + pendingTransfersCount
    + openExtractionCount
    + (currentMonthState && currentMonthState.state !== "closed" ? 1 : 0);

  function handleOpenUnlabelledLines() {
    if (periodBounds) {
      openPeriodInReviewLines(periodBounds.from, periodBounds.to);
    }
  }

  function handleOpenSourcePreview(entry: EntryItem) {
    if (entry.documentId === null) {
      return;
    }
    setPreviewSource({
      documentId: entry.documentId,
      filename: `Statement #${entry.documentId}`,
      accountId: entry.source?.accountId ?? null,
    });
  }

  const metricTiles = spending
    ? ([
        {
          id: "income" as const,
          label: "Income",
          value: formatInr(spending.incomeBase),
          caption: "View income entries",
          toneClass: "text-positive",
          dotClass: "bg-positive",
        },
        {
          id: "spending" as const,
          label: "Spending",
          value: formatInr(spending.total),
          caption: "View categories",
          toneClass: "text-foreground",
          dotClass: "bg-chart-need",
        },
        {
          id: "savings" as const,
          label: "Savings",
          value: formatInr(spending.byBucket.savings),
          caption: "View investments",
          toneClass: "text-foreground",
          dotClass: "bg-chart-savings",
        },
        {
          id: "loans" as const,
          label: "Open loans",
          value: formatInr(totalOpenLoans),
          caption:
            openLoanAccounts.length === 0
              ? "No open loans"
              : `${openLoanAccounts.length} unsettled`,
          toneClass: "text-secondary-foreground",
          dotClass: "bg-chart-unclassified",
        },
      ] as const)
    : [];

  return (
    <div className="tt-reveal flex min-w-0 flex-col gap-6">
      <header className="flex flex-wrap items-end justify-between gap-4">
        <div className="min-w-0">
          <h1 className="text-title font-medium text-foreground">Dashboard</h1>
          <p className="mt-1 text-sm text-secondary-foreground">
            {periodLabel}: income, spending, and what still needs labelling
          </p>
        </div>

        <div className="flex flex-wrap items-center gap-2">
          {spending ? (
            <>
              <StatusBadge
                tone={spending.isPartial ? "warn" : "ok"}
                label={spending.isPartial ? "Partial month" : "Full month covered"}
              />
              <span className="rounded-md border border-border bg-card px-3 py-1 text-xs text-secondary-foreground tabular-nums">
                {spending.asOf
                  ? `As of ${formatDateOnly(spending.asOf)}`
                  : spending.total !== "0.00" || spending.incomeBase !== "0.00"
                    ? "Calculated from ledger"
                    : "No statements imported"}
              </span>
              <Link
                to={reviewLinesHref}
                onClick={handleOpenUnlabelledLines}
                className="tt-transition-action rounded-md border border-warning bg-warning-soft px-3 py-1 text-xs font-medium text-warning tabular-nums hover:bg-card focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-primary/30"
              >
                Unlabelled {formatInr(spending.unlabelled.amount)} (
                {formatSharePercent(spending.unlabelled.share)})
              </Link>
            </>
          ) : null}
        </div>
      </header>

      {spendingQuery.isLoading ? (
        <LoadingState label="Loading dashboard figures..." />
      ) : spendingQuery.isError ? (
        <ErrorState
          message={toDisplayErrorMessage(spendingQuery.error, "Could not load monthly summary.")}
          onRetry={() => void spendingQuery.refetch()}
        />
      ) : spending ? (
        <>
          {/* Vault hero: the month's net cashflow printed like a banknote */}
          <MaskReveal delayIndex={0}>
            <VaultCard
              ariaLabel="Cashflow position"
              serial={`TT · ${selectedMonth.replace("-", " · ")}`}
            >
              <div className="grid grid-cols-1 gap-8 lg:grid-cols-12 lg:items-end">
                <div className="flex min-w-0 flex-col gap-4 lg:col-span-7">
                  <div className="flex flex-wrap items-center gap-2">
                    <p className="text-sm font-medium text-vault-muted">Net cashflow · {periodLabel}</p>
                    <span className="inline-flex items-center gap-1 rounded-sm border border-vault-border px-2 py-1 text-xs text-vault-muted">
                      <ShieldCheck
                        className="size-icon-sm shrink-0 text-vault-accent"
                        strokeWidth={1.5}
                        aria-hidden="true"
                      />
                      Transfers and loans excluded
                    </span>
                  </div>
                  <MoneyFigure
                    size="vault"
                    value={
                      isNegativeMoney(netCashflow)
                        ? `-${formatInr(absMoneyString(netCashflow))}`
                        : formatInr(netCashflow)
                    }
                    className={isNegativeMoney(netCashflow) ? "text-vault-deficit" : "text-vault-foreground"}
                  />
                  <p className="text-xs text-vault-muted tabular-nums">
                    {spending.asOf
                      ? `Income minus spending · As of ${formatDateOnly(spending.asOf)} · Cash share ${formatSharePercent(spending.cashShare)}`
                      : spending.total !== "0.00" || spending.incomeBase !== "0.00"
                        ? `Income minus spending · ${periodLabel} · Cash share ${formatSharePercent(spending.cashShare)}`
                        : "Import a statement for this month to see cashflow coverage"}
                  </p>
                </div>

                <div className="min-w-0 lg:col-span-5">
                  <AllocationDotMatrix
                    tone="vault"
                    incomeBase={spending.incomeBase}
                    need={spending.byBucket.need}
                    want={spending.byBucket.want}
                    savings={spending.byBucket.savings}
                    unclassified={spending.byBucket.unclassified}
                    onSelectKey={(key) => {
                      if (key === "savings") {
                        setMetricDrawer("savings");
                      } else if (key === "buffer") {
                        setMetricDrawer("income");
                      } else {
                        setMetricDrawer("spending");
                      }
                    }}
                  />
                </div>
              </div>
            </VaultCard>
          </MaskReveal>

          {/* Tally strip: four ruled cells, each opens its breakdown drawer */}
          <div className="tt-paper grid grid-cols-2 overflow-hidden rounded-xl border border-border lg:grid-cols-4">
            {metricTiles.map((tile, index) => {
              const active = metricDrawer === tile.id;
              return (
                <button
                  key={tile.id}
                  type="button"
                  onClick={() => setMetricDrawer(tile.id)}
                  aria-expanded={active}
                  className={cn(
                    "tt-transition-action flex min-w-0 flex-col items-start gap-2 p-5 text-left outline-none focus-visible:ring-2 focus-visible:ring-inset focus-visible:ring-primary/40",
                    TALLY_CELL_BORDERS[index],
                    active ? "bg-primary-soft" : "hover:bg-surface-raised",
                  )}
                >
                  <span className="flex items-center gap-2 text-xs font-medium text-secondary-foreground">
                    <span aria-hidden="true" className={cn("size-2 shrink-0 rounded-full", tile.dotClass)} />
                    {tile.label}
                  </span>
                  <MoneyFigure size="figure" value={tile.value} className={tile.toneClass} />
                  <span className="text-xs text-muted-foreground">{tile.caption}</span>
                </button>
              );
            })}
          </div>

          {/* Primary 2/3 interactive chart studio + 1/3 action rail */}
          <div className="grid grid-cols-1 gap-4 lg:grid-cols-12">
            <div className="min-w-0 lg:col-span-8">
              <MaskReveal delayIndex={1}>
                <DashboardChartCard
                  trend={trend}
                  trendLoading={trendQuery.isLoading}
                  trendFrom={trendFrom}
                  selectedMonth={selectedMonth}
                  onSelectMonth={setSelectedMonth}
                />
              </MaskReveal>
            </div>

            <div className="flex min-w-0 flex-col gap-4 lg:col-span-4">
              <WidgetCard
                title="Review queue"
                subtitle={periodLabel}
                status={
                  reviewItemsCount === 0 ? (
                    <StatusBadge tone="ok" label="Clear" />
                  ) : (
                    <StatusBadge tone="warn" label={`${reviewItemsCount} open`} />
                  )
                }
                noPadding={reviewItemsCount > 0}
              >
                {reviewItemsCount === 0 ? (
                  <div className="flex items-center gap-4">
                    <div className="shrink-0 rounded-lg border border-border bg-card p-2">
                      <MascotIllustration size="sm" />
                    </div>
                    <div className="min-w-0">
                      <p className="text-sm font-medium text-foreground">All caught up</p>
                      <p className="mt-1 text-xs text-secondary-foreground">
                        No unlabelled outflows, pending transfers, or open reviews for {periodLabel}.
                      </p>
                    </div>
                  </div>
                ) : (
                  <ul className="divide-y divide-border">
                    {spending.unlabelled.count > 0 ? (
                      <li>
                        <Link
                          to={reviewLinesHref}
                          onClick={handleOpenUnlabelledLines}
                          className="tt-transition-action flex min-h-table-row items-center justify-between gap-3 px-5 py-3 hover:bg-surface-raised focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-inset focus-visible:ring-primary/30"
                        >
                          <div className="flex min-w-0 items-center gap-2">
                            <Inbox className="size-icon-sm shrink-0 text-warning" strokeWidth={1.5} aria-hidden="true" />
                            <div className="min-w-0">
                              <p className="truncate text-sm font-medium text-foreground">
                                Unlabelled outflows
                              </p>
                              <p className="text-xs text-muted-foreground tabular-nums">
                                {spending.unlabelled.count} row{spending.unlabelled.count === 1 ? "" : "s"} · {formatInr(spending.unlabelled.amount)}
                              </p>
                            </div>
                          </div>
                          <ArrowRight className="size-icon-sm shrink-0 text-muted-foreground" strokeWidth={1.5} aria-hidden="true" />
                        </Link>
                      </li>
                    ) : null}

                    {pendingTransfersCount > 0 ? (
                      <li>
                        <Link
                          to="/transfers"
                          className="tt-transition-action flex min-h-table-row items-center justify-between gap-3 px-5 py-3 hover:bg-surface-raised focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-inset focus-visible:ring-primary/30"
                        >
                          <div className="flex min-w-0 items-center gap-2">
                            <GitCompareArrows className="size-icon-sm shrink-0 text-info" strokeWidth={1.5} aria-hidden="true" />
                            <div className="min-w-0">
                              <p className="truncate text-sm font-medium text-foreground">
                                Pending transfers
                              </p>
                              <p className="text-xs text-muted-foreground tabular-nums">
                                {pendingTransfersCount} suggestion{pendingTransfersCount === 1 ? "" : "s"} to confirm
                              </p>
                            </div>
                          </div>
                          <ArrowRight className="size-icon-sm shrink-0 text-muted-foreground" strokeWidth={1.5} aria-hidden="true" />
                        </Link>
                      </li>
                    ) : null}

                    {openExtractionCount > 0 ? (
                      <li>
                        <Link
                          to="/import"
                          className="tt-transition-action flex min-h-table-row items-center justify-between gap-3 px-5 py-3 hover:bg-surface-raised focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-inset focus-visible:ring-primary/30"
                        >
                          <div className="flex min-w-0 items-center gap-2">
                            <FileWarning className="size-icon-sm shrink-0 text-warning" strokeWidth={1.5} aria-hidden="true" />
                            <div className="min-w-0">
                              <p className="truncate text-sm font-medium text-foreground">
                                Extraction reviews
                              </p>
                              <p className="text-xs text-muted-foreground tabular-nums">
                                {openExtractionCount} document{openExtractionCount === 1 ? "" : "s"} need a check
                              </p>
                            </div>
                          </div>
                          <ArrowRight className="size-icon-sm shrink-0 text-muted-foreground" strokeWidth={1.5} aria-hidden="true" />
                        </Link>
                      </li>
                    ) : null}

                    {currentMonthState && currentMonthState.state !== "closed" ? (
                      <li>
                        <Link
                          to="/months"
                          className="tt-transition-action flex min-h-table-row items-center justify-between gap-3 px-5 py-3 hover:bg-surface-raised focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-inset focus-visible:ring-primary/30"
                        >
                          <div className="flex min-w-0 items-center gap-2">
                            <CheckCircle2 className="size-icon-sm shrink-0 text-muted-foreground" strokeWidth={1.5} aria-hidden="true" />
                            <div className="min-w-0">
                              <p className="truncate text-sm font-medium text-foreground">
                                {currentMonthState.state === "changed_after_close"
                                  ? "Month changed after close"
                                  : "Month open"}
                              </p>
                              <p className="text-xs text-muted-foreground">
                                Check coverage checklist
                              </p>
                            </div>
                          </div>
                          <ArrowRight className="size-icon-sm shrink-0 text-muted-foreground" strokeWidth={1.5} aria-hidden="true" />
                        </Link>
                      </li>
                    ) : null}
                  </ul>
                )}
              </WidgetCard>

              <WidgetCard
                title="Open loans"
                subtitle="Excluded from spending and income"
                action={
                  <button
                    type="button"
                    onClick={() => setMetricDrawer("loans")}
                    className="tt-transition-action inline-flex items-center gap-1 rounded-md px-2 py-1 text-xs font-medium text-primary hover:bg-primary-soft focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-primary/30"
                  >
                    <span>Details</span>
                    <ArrowRight className="size-icon-sm" strokeWidth={1.5} aria-hidden="true" />
                  </button>
                }
                noPadding={openLoanAccounts.length > 0}
              >
                {openLoanAccounts.length === 0 ? (
                  <p className="text-sm text-muted-foreground">No unsettled personal loan balances.</p>
                ) : (
                  <div>
                    <ul className="divide-y divide-border">
                      {openLoanAccounts.slice(0, 5).map((account) => {
                        const pct = moneyToChartPercent(absMoneyString(account.balance), maxLoanAmount);
                        return (
                          <li key={account.id}>
                            <button
                              type="button"
                              onClick={() => setMetricDrawer("loans")}
                              className="tt-transition-action flex w-full flex-col gap-2 px-5 py-3 text-left hover:bg-surface-raised focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-inset focus-visible:ring-primary/30"
                            >
                              <div className="flex w-full items-center justify-between gap-3">
                                <div className="min-w-0">
                                  <p className="truncate text-sm font-medium text-foreground">
                                    {account.name}
                                  </p>
                                  <p className="text-xs text-muted-foreground">
                                    {account.loanGroup ?? "Ungrouped"}
                                  </p>
                                </div>
                                <span className="shrink-0 text-sm font-medium text-foreground tabular-nums">
                                  {formatInr(account.balance)}
                                </span>
                              </div>
                              <svg
                                viewBox="0 0 100 3"
                                preserveAspectRatio="none"
                                className="h-bar-track w-full overflow-hidden rounded-sm bg-surface-raised"
                                aria-hidden="true"
                              >
                                <rect x={0} y={0} width={Math.max(2, pct)} height={3} fill="var(--info)" />
                              </svg>
                            </button>
                          </li>
                        );
                      })}
                    </ul>
                    <div className="flex items-center justify-between border-t border-border bg-surface-raised px-5 py-3 text-xs">
                      <span className="font-medium text-secondary-foreground">Total outstanding</span>
                      <span className="font-medium text-foreground tabular-nums">
                        {formatInr(totalOpenLoans)}
                      </span>
                    </div>
                  </div>
                )}
              </WidgetCard>
            </div>
          </div>

          {/* Filterable, clickable Recent ledger entries (responsive across 390px) */}
          <WidgetCard
            title="Recent ledger entries"
            subtitle={`Click any row in ${periodLabel} to inspect its balanced postings`}
            action={
              <div className="flex flex-wrap items-center gap-2">
                <div
                  role="tablist"
                  aria-label="Filter recent entries"
                  className="inline-flex flex-wrap gap-1 rounded-md border border-border bg-surface-raised p-1"
                >
                  {(
                    [
                      { id: "all", label: "All" },
                      { id: "spend", label: "Spend" },
                      { id: "income", label: "Income" },
                      { id: "transfer", label: "Transfers" },
                      { id: "unclassified", label: "Unlabelled" },
                    ] as const
                  ).map((filter) => (
                    <button
                      key={filter.id}
                      type="button"
                      role="tab"
                      aria-selected={recentFilter === filter.id}
                      onClick={() => setRecentFilter(filter.id)}
                      className={cn(
                        "tt-transition-action rounded-sm px-2 py-1 text-xs font-medium outline-none focus-visible:ring-2 focus-visible:ring-primary/30",
                        recentFilter === filter.id
                          ? "bg-card text-foreground"
                          : "text-secondary-foreground hover:text-foreground",
                      )}
                    >
                      {filter.label}
                    </button>
                  ))}
                </div>
                <Link
                  to="/ledger"
                  className="tt-transition-action inline-flex items-center gap-1 rounded-md px-2 py-1 text-xs font-medium text-primary hover:bg-primary-soft focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-primary/30"
                >
                  <span>Full ledger</span>
                  <ArrowRight className="size-icon-sm" strokeWidth={1.5} aria-hidden="true" />
                </Link>
              </div>
            }
            noPadding={filteredRecentEntries.length > 0}
          >
            {recentEntriesQuery.isLoading ? (
              <p className="text-sm text-muted-foreground">Loading recent entries...</p>
            ) : filteredRecentEntries.length === 0 ? (
              <p className="text-sm text-muted-foreground">
                No matching ledger entries in {periodLabel}.
              </p>
            ) : (
              <DataTable ariaLabel="Recent ledger entries">
                <DataTableHead>
                  <tr>
                    <DataTableHeaderCell className="pl-4 sm:pl-5">Date</DataTableHeaderCell>
                    <DataTableHeaderCell>Description</DataTableHeaderCell>
                    <DataTableHeaderCell className="hidden sm:table-cell">Kind</DataTableHeaderCell>
                    <DataTableHeaderCell className="hidden md:table-cell">Source</DataTableHeaderCell>
                    <DataTableHeaderCell align="right">Amount</DataTableHeaderCell>
                    <DataTableHeaderCell className="pr-4 sm:pr-5" aria-label="Inspect" />
                  </tr>
                </DataTableHead>
                <DataTableBody>
                  {filteredRecentEntries.map((entry) => {
                    const amount = formatEntryHeadlineAmount(entry);
                    const isSelected = selectedEntry?.id === entry.id;
                    const accountName =
                      entry.source ? accountsById.get(entry.source.accountId)?.name : null;
                    return (
                      <DataTableRow
                        key={entry.id}
                        dense
                        interactive
                        selected={isSelected}
                        tabIndex={0}
                        role="button"
                        aria-label={`Inspect ${entry.description}`}
                        onClick={() => setSelectedEntry(entry)}
                        onKeyDown={(event) => {
                          if (event.key === "Enter" || event.key === " ") {
                            event.preventDefault();
                            setSelectedEntry(entry);
                          }
                        }}
                        className="cursor-pointer outline-none focus-visible:bg-surface-raised focus-visible:ring-2 focus-visible:ring-inset focus-visible:ring-primary/30"
                      >
                        <DataTableCell className="pl-4 sm:pl-5 whitespace-nowrap text-xs text-muted-foreground tabular-nums">
                          {formatDateOnly(entry.entryDate)}
                        </DataTableCell>
                        <DataTableCell className="max-w-44 truncate font-medium text-foreground sm:max-w-none">
                          {entry.description}
                        </DataTableCell>
                        <DataTableCell className="hidden sm:table-cell">
                          <span className="rounded-sm bg-surface-raised px-2 py-0 text-xs text-secondary-foreground">
                            {ENTRY_KIND_LABELS[entry.kind] ?? entry.kind}
                          </span>
                        </DataTableCell>
                        <DataTableCell className="hidden text-xs text-muted-foreground md:table-cell">
                          {accountName ?? (entry.origin === "manual" ? "Manual" : "Statement")}
                        </DataTableCell>
                        <DataTableCell numeric className={cn("font-medium whitespace-nowrap", amount.toneClass)}>
                          {amount.text}
                        </DataTableCell>
                        <DataTableCell align="right" className="pr-4 sm:pr-5 text-muted-foreground">
                          <ChevronRight className="ml-auto size-icon-sm" strokeWidth={1.5} aria-hidden="true" />
                        </DataTableCell>
                      </DataTableRow>
                    );
                  })}
                </DataTableBody>
              </DataTable>
            )}
          </WidgetCard>
        </>
      ) : null}

      {/* Drill-down drawers (portaled to document.body) */}
      <MetricBreakdownDrawer
        kind={metricDrawer}
        onClose={() => setMetricDrawer(null)}
        selectedMonth={selectedMonth}
        periodBounds={periodBounds}
        spending={spending}
        openLoanAccounts={openLoanAccounts}
        totalOpenLoans={totalOpenLoans}
        accountsById={accountsById}
        categoriesById={categoriesById}
        onSelectEntry={(entry) => setSelectedEntry(entry)}
      />

      <EntryDetailDrawer
        entry={selectedEntry}
        onClose={() => setSelectedEntry(null)}
        accountsById={accountsById}
        categoriesById={categoriesById}
        onOpenSourcePreview={handleOpenSourcePreview}
      />

      <ImportPreviewDialog
        source={previewSource}
        accounts={activeAccounts}
        onClose={() => setPreviewSource(null)}
      />
    </div>
  );
}
