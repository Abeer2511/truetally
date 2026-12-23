import { useMemo } from "react";
import { useQuery } from "@tanstack/react-query";
import { ArrowRight, Copy, ExternalLink, RotateCcw } from "lucide-react";
import { Link } from "react-router";
import {
  fetchEntries,
  type Account,
  type Category,
  type EntryItem,
  type MonthlySpending,
} from "@/api/client";
import { formatDateOnly, formatYearMonthLabel } from "@/lib/dates";
import {
  formatInr,
  formatMoney,
  formatSharePercent,
  isNegativeMoney,
  isZeroMoney,
  moneyToChartPercent,
  parsePaise,
  sumMoneyStrings,
} from "@/lib/money";
import { cn } from "@/lib/utils";
import { Button } from "@/ui/button";
import { CopyButton } from "@/ui/copy-button";
import {
  DataTable,
  DataTableBody,
  DataTableCell,
  DataTableHead,
  DataTableHeaderCell,
  DataTableRow,
} from "@/ui/data-table";
import { Drawer } from "@/ui/dialog";
import { StatusBadge } from "@/ui/status-badge";

export type MetricDrawerKind = "income" | "spending" | "savings" | "loans" | null;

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

export function computeEntryPositiveTotal(entry: EntryItem): string {
  const positives = entry.postings.filter((p) => !isNegativeMoney(p.amount) && !isZeroMoney(p.amount));
  return positives.length > 0 ? sumMoneyStrings(positives.map((p) => p.amount)) : "0.00";
}

interface MetricBreakdownDrawerProps {
  kind: MetricDrawerKind;
  onClose: () => void;
  selectedMonth: string;
  periodBounds: { from: string; to: string } | null;
  spending: MonthlySpending | null;
  openLoanAccounts: Account[];
  totalOpenLoans: string;
  accountsById: Map<number, Account>;
  categoriesById: Map<number, Category>;
  onSelectEntry: (entry: EntryItem) => void;
}

function formatBucketLabel(bucket: string): string {
  switch (bucket) {
    case "need":
      return "Need";
    case "want":
      return "Want";
    case "savings":
      return "Savings";
    default:
      return "Other";
  }
}

export function MetricBreakdownDrawer({
  kind,
  onClose,
  selectedMonth,
  periodBounds,
  spending,
  openLoanAccounts,
  totalOpenLoans,
  onSelectEntry,
}: MetricBreakdownDrawerProps) {
  const periodLabel = formatYearMonthLabel(selectedMonth);

  const incomeQuery = useQuery({
    queryKey: ["entries", "drawer", "income", selectedMonth],
    queryFn: () =>
      fetchEntries({
        kind: "income",
        from: periodBounds?.from,
        to: periodBounds?.to,
        limit: 50,
      }),
    enabled: kind === "income",
    retry: false,
  });

  const investmentsQuery = useQuery({
    queryKey: ["entries", "drawer", "investment", selectedMonth],
    queryFn: () =>
      fetchEntries({
        kind: "investment",
        from: periodBounds?.from,
        to: periodBounds?.to,
        limit: 50,
      }),
    enabled: kind === "savings",
    retry: false,
  });

  const maxCategoryAmount = useMemo(() => {
    if (!spending) {
      return "0.00";
    }
    let maxPaise = parsePaise(spending.unlabelled.amount);
    for (const cat of spending.byCategory) {
      const p = parsePaise(cat.amount);
      if (p > maxPaise) {
        maxPaise = p;
      }
    }
    return maxPaise > 0n
      ? `${(maxPaise / 100n).toString()}.${(maxPaise % 100n).toString().padStart(2, "0")}`
      : "0.00";
  }, [spending]);

  const maxLoanAmount = useMemo(() => {
    let maxPaise = 0n;
    for (const acc of openLoanAccounts) {
      const p = parsePaise(acc.balance);
      const abs = p < 0n ? -p : p;
      if (abs > maxPaise) {
        maxPaise = abs;
      }
    }
    return maxPaise > 0n
      ? `${(maxPaise / 100n).toString()}.${(maxPaise % 100n).toString().padStart(2, "0")}`
      : "0.00";
  }, [openLoanAccounts]);

  const titles: Record<Exclude<MetricDrawerKind, null>, { title: string; description: string }> = {
    income: {
      title: `Income breakdown`,
      description: `${periodLabel} · Entries counted toward your income base`,
    },
    spending: {
      title: `Spending breakdown`,
      description: `${periodLabel} · Ranked categories plus unlabelled outflows`,
    },
    savings: {
      title: `Savings and investments`,
      description: `${periodLabel} · Transfers into investments and savings categories`,
    },
    loans: {
      title: `Open loans`,
      description: `Unsettled personal loan balances (excluded from income and spending)`,
    },
  };

  const activeMeta = kind ? titles[kind] : { title: "", description: "" };
  const expenseCategories = useMemo(
    () =>
      [...(spending?.byCategory ?? [])].sort((a, b) =>
        parsePaise(b.amount) > parsePaise(a.amount) ? 1 : parsePaise(b.amount) < parsePaise(a.amount) ? -1 : 0,
      ),
    [spending],
  );

  return (
    <Drawer
      open={kind !== null}
      onClose={onClose}
      title={activeMeta.title}
      description={activeMeta.description}
      closeLabel="Close breakdown"
      footer={
        kind ? (
          <div className="flex items-center justify-between gap-3">
            <span className="text-xs text-muted-foreground">
              {kind === "loans"
                ? `Total owed: ${formatInr(totalOpenLoans)}`
                : kind === "income" && spending
                  ? `Income base: ${formatInr(spending.incomeBase)}`
                  : kind === "spending" && spending
                    ? `Total spend: ${formatInr(spending.total)}`
                    : kind === "savings" && spending
                      ? `Savings total: ${formatInr(spending.byBucket.savings)}`
                      : ""}
            </span>
            <Button asChild variant="outline" size="sm">
              <Link
                to={
                  kind === "loans"
                    ? "/loans"
                    : kind === "savings"
                      ? "/investments"
                      : kind === "spending"
                        ? "/spending"
                        : "/ledger"
                }
                onClick={onClose}
              >
                <span>
                  {kind === "loans"
                    ? "Open Loan parties"
                    : kind === "savings"
                      ? "Open Investments"
                      : kind === "spending"
                        ? "Full spending page"
                        : "Open Ledger"}
                </span>
                <ArrowRight className="size-icon-sm" strokeWidth={1.5} aria-hidden="true" />
              </Link>
            </Button>
          </div>
        ) : undefined
      }
    >
      {kind === "income" ? (
        <div className="flex flex-col gap-4">
          {spending ? (
            <div className="rounded-lg border border-border bg-surface-raised p-4">
              <p className="text-xs text-muted-foreground">Income base ({periodLabel})</p>
              <p className="mt-1 text-figure font-medium text-positive tabular-nums">
                {formatInr(spending.incomeBase)}
              </p>
              <p className="mt-1 text-xs text-muted-foreground tabular-nums">
                {spending.asOf ? `As of ${formatDateOnly(spending.asOf)}` : "No statements imported yet"}
              </p>
            </div>
          ) : null}

          {incomeQuery.isLoading ? (
            <p className="text-sm text-muted-foreground">Loading income entries...</p>
          ) : (incomeQuery.data?.items.length ?? 0) === 0 ? (
            <p className="text-sm text-muted-foreground">No income entries posted in {periodLabel}.</p>
          ) : (
            <ul className="divide-y divide-border rounded-lg border border-border bg-card">
              {incomeQuery.data!.items.map((entry) => (
                <li key={entry.id}>
                  <button
                    type="button"
                    onClick={() => {
                      onClose();
                      onSelectEntry(entry);
                    }}
                    className="tt-transition-action flex w-full items-center justify-between gap-3 px-4 py-3 text-left hover:bg-surface-raised"
                  >
                    <div className="min-w-0">
                      <p className="truncate text-sm font-medium text-foreground">{entry.description}</p>
                      <p className="text-xs text-muted-foreground tabular-nums">
                        {formatDateOnly(entry.entryDate)}
                      </p>
                    </div>
                    <span className="shrink-0 text-sm font-medium text-positive tabular-nums">
                      +{formatInr(computeEntryPositiveTotal(entry))}
                    </span>
                  </button>
                </li>
              ))}
            </ul>
          )}
        </div>
      ) : null}

      {kind === "spending" && spending ? (
        <div className="flex flex-col gap-4">
          <div className="grid grid-cols-3 gap-2 rounded-lg border border-border bg-surface-raised p-4">
            <div>
              <p className="text-xs text-muted-foreground">Need</p>
              <p className="mt-1 text-sm font-medium text-foreground tabular-nums">
                {formatInr(spending.byBucket.need)}
              </p>
            </div>
            <div>
              <p className="text-xs text-muted-foreground">Want</p>
              <p className="mt-1 text-sm font-medium text-foreground tabular-nums">
                {formatInr(spending.byBucket.want)}
              </p>
            </div>
            <div>
              <p className="text-xs text-warning">Unlabelled</p>
              <p className="mt-1 text-sm font-medium text-warning tabular-nums">
                {formatInr(spending.unlabelled.amount)}
              </p>
            </div>
          </div>

          <div className="flex flex-col gap-3">
            {expenseCategories.map((cat) => {
              const pct = moneyToChartPercent(cat.amount, maxCategoryAmount);
              return (
                <div key={`${cat.categoryId}-${cat.bucket}`} className="flex flex-col gap-2">
                  <div className="flex items-center justify-between gap-2 text-sm">
                    <span className="min-w-0 truncate font-medium text-foreground">
                      {cat.name}
                      <span className="ml-2 text-xs font-normal text-muted-foreground">
                        {formatBucketLabel(cat.bucket)} · {cat.count}
                      </span>
                    </span>
                    <span className="shrink-0 font-medium text-foreground tabular-nums">
                      {formatInr(cat.amount)}
                    </span>
                  </div>
                  <svg
                    viewBox="0 0 100 3"
                    preserveAspectRatio="none"
                    className="h-bar-track w-full overflow-hidden rounded-sm bg-surface-raised"
                    aria-hidden="true"
                  >
                    <rect
                      x={0}
                      y={0}
                      width={Math.max(1, pct)}
                      height={3}
                      fill={cat.bucket === "need" ? "var(--chart-need)" : "var(--chart-want)"}
                    />
                  </svg>
                </div>
              );
            })}

            {parsePaise(spending.unlabelled.amount) > 0n ? (
              <Link
                to={
                  periodBounds
                    ? `/review?tab=lines&from=${periodBounds.from}&to=${periodBounds.to}`
                    : "/review?tab=lines"
                }
                onClick={onClose}
                className="tt-transition-action flex flex-col gap-2 rounded-md border border-warning bg-warning-soft p-3 hover:bg-card"
              >
                <div className="flex items-center justify-between gap-2 text-sm">
                  <span className="font-medium text-warning">
                    Unclassified ({spending.unlabelled.count} row
                    {spending.unlabelled.count === 1 ? "" : "s"})
                  </span>
                  <span className="font-medium text-warning tabular-nums">
                    {formatInr(spending.unlabelled.amount)} ({formatSharePercent(spending.unlabelled.share)})
                  </span>
                </div>
                <span className="text-xs text-warning">Click to label these rows in Review</span>
              </Link>
            ) : null}

            {expenseCategories.length === 0 && parsePaise(spending.unlabelled.amount) === 0n ? (
              <p className="text-sm text-muted-foreground">No spending posted in {periodLabel}.</p>
            ) : null}
          </div>
        </div>
      ) : null}

      {kind === "savings" && spending ? (
        <div className="flex flex-col gap-4">
          <div className="rounded-lg border border-border bg-surface-raised p-4">
            <p className="text-xs text-muted-foreground">Savings &amp; investments ({periodLabel})</p>
            <p className="mt-1 text-figure font-medium text-foreground tabular-nums">
              {formatInr(spending.byBucket.savings)}
            </p>
          </div>

          <div className="flex flex-col gap-2">
            <h3 className="text-xs font-medium text-muted-foreground">Investment entries</h3>
            {investmentsQuery.isLoading ? (
              <p className="text-sm text-muted-foreground">Loading investment entries...</p>
            ) : (investmentsQuery.data?.items.length ?? 0) === 0 ? (
              <p className="text-sm text-muted-foreground">
                No investment transfer entries posted in {periodLabel}.
              </p>
            ) : (
              <ul className="divide-y divide-border rounded-lg border border-border bg-card">
                {investmentsQuery.data!.items.map((entry) => (
                  <li key={entry.id}>
                    <button
                      type="button"
                      onClick={() => {
                        onClose();
                        onSelectEntry(entry);
                      }}
                      className="tt-transition-action flex w-full items-center justify-between gap-3 px-4 py-3 text-left hover:bg-surface-raised"
                    >
                      <div className="min-w-0">
                        <p className="truncate text-sm font-medium text-foreground">{entry.description}</p>
                        <p className="text-xs text-muted-foreground tabular-nums">
                          {formatDateOnly(entry.entryDate)}
                        </p>
                      </div>
                      <span className="shrink-0 text-sm font-medium text-foreground tabular-nums">
                        {formatInr(computeEntryPositiveTotal(entry))}
                      </span>
                    </button>
                  </li>
                ))}
              </ul>
            )}
          </div>
        </div>
      ) : null}

      {kind === "loans" ? (
        <div className="flex flex-col gap-4">
          <div className="rounded-lg border border-border bg-surface-raised p-4">
            <p className="text-xs text-muted-foreground">Total owed to you</p>
            <p className="mt-1 text-figure font-medium text-foreground tabular-nums">
              {formatInr(totalOpenLoans)}
            </p>
            <p className="mt-1 text-xs text-muted-foreground">
              {openLoanAccounts.length === 0
                ? "No open personal loans"
                : `${openLoanAccounts.length} unsettled ${openLoanAccounts.length === 1 ? "person" : "people"}`}
            </p>
          </div>

          {openLoanAccounts.length === 0 ? (
            <p className="text-sm text-muted-foreground">No unsettled personal loan balances.</p>
          ) : (
            <div className="flex flex-col gap-3">
              {openLoanAccounts.map((acc) => {
                const absVal = acc.balance.startsWith("-") ? acc.balance.slice(1) : acc.balance;
                const pct = moneyToChartPercent(absVal, maxLoanAmount);
                return (
                  <Link
                    key={acc.id}
                    to="/loans"
                    onClick={onClose}
                    className="tt-transition-action flex flex-col gap-2 rounded-lg border border-border bg-card p-3 hover:bg-surface-raised"
                  >
                    <div className="flex items-center justify-between gap-2 text-sm">
                      <div className="min-w-0">
                        <p className="truncate font-medium text-foreground">{acc.name}</p>
                        <p className="text-xs text-muted-foreground">
                          {acc.loanGroup ?? "Ungrouped"} · {acc.institution}
                        </p>
                      </div>
                      <span className="shrink-0 font-medium text-foreground tabular-nums">
                        {formatInr(acc.balance)}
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
                  </Link>
                );
              })}
            </div>
          )}
        </div>
      ) : null}
    </Drawer>
  );
}

interface EntryDetailDrawerProps {
  entry: EntryItem | null;
  onClose: () => void;
  accountsById: Map<number, Account>;
  categoriesById: Map<number, Category>;
  onOpenSourcePreview?: (entry: EntryItem) => void;
  onOpenSourceLine?: (entry: EntryItem) => void;
  onInspectEntryId?: (entryId: number) => void;
  onDuplicate?: (entry: EntryItem) => void;
  onReverse?: (entry: EntryItem) => void;
  hideOpenInLedger?: boolean;
}

export function EntryDetailDrawer({
  entry,
  onClose,
  accountsById,
  categoriesById,
  onOpenSourcePreview,
  onOpenSourceLine,
  onInspectEntryId,
  onDuplicate,
  onReverse,
  hideOpenInLedger = false,
}: EntryDetailDrawerProps) {
  const balanceSum = useMemo(
    () => (entry ? sumMoneyStrings(entry.postings.map((p) => p.amount)) : "0.00"),
    [entry],
  );

  return (
    <Drawer
      open={entry !== null}
      onClose={onClose}
      title={entry ? entry.description : "Entry details"}
      description={
        entry
          ? `${formatDateOnly(entry.entryDate)} · Entry #${entry.id}`
          : undefined
      }
      closeLabel="Close entry details"
      footer={
        entry ? (
          <div className="flex flex-wrap items-center justify-between gap-2">
            <div className="flex flex-wrap items-center gap-2">
              {entry.documentId !== null && onOpenSourcePreview ? (
                <Button
                  type="button"
                  variant="outline"
                  size="sm"
                  onClick={() => onOpenSourcePreview(entry)}
                >
                  <ExternalLink className="size-icon-sm" strokeWidth={1.5} aria-hidden="true" />
                  <span>View statement</span>
                </Button>
              ) : null}
              {entry.source && onOpenSourceLine ? (
                <Button
                  type="button"
                  variant="outline"
                  size="sm"
                  onClick={() => onOpenSourceLine(entry)}
                >
                  <span>Trace line in Review</span>
                </Button>
              ) : null}
              {entry.documentId === null && !entry.source ? (
                <span className="text-xs text-muted-foreground">
                  {entry.origin === "manual" ? "Manual ledger entry" : "Derived entry"}
                </span>
              ) : null}
            </div>

            <div className="flex flex-wrap items-center gap-2">
              {onDuplicate ? (
                <Button
                  type="button"
                  variant="outline"
                  size="sm"
                  onClick={() => {
                    onDuplicate(entry);
                    onClose();
                  }}
                >
                  <Copy className="size-icon-sm" strokeWidth={1.5} aria-hidden="true" />
                  <span>Duplicate</span>
                </Button>
              ) : null}
              {onReverse ? (
                <Button
                  type="button"
                  variant="outline"
                  size="sm"
                  onClick={() => {
                    onReverse(entry);
                    onClose();
                  }}
                >
                  <RotateCcw className="size-icon-sm" strokeWidth={1.5} aria-hidden="true" />
                  <span>Reverse</span>
                </Button>
              ) : null}
              {!hideOpenInLedger ? (
                <Button asChild size="sm">
                  <Link to="/ledger" onClick={onClose}>
                    <span>Open in Ledger</span>
                    <ArrowRight className="size-icon-sm" strokeWidth={1.5} aria-hidden="true" />
                  </Link>
                </Button>
              ) : null}
            </div>
          </div>
        ) : undefined
      }
    >
      {entry ? (
        <div className="flex flex-col gap-5">
          <div className="flex flex-wrap items-center justify-between gap-2">
            <div className="flex flex-wrap items-center gap-2">
              <StatusBadge
                tone={
                  entry.kind === "income" || entry.kind === "refund"
                    ? "ok"
                    : entry.kind === "unclassified"
                      ? "warn"
                      : "neutral"
                }
                label={ENTRY_KIND_LABELS[entry.kind] ?? entry.kind}
              />
              <StatusBadge
                tone="info"
                label={entry.origin === "manual" ? "Manual" : "From statement"}
              />
              {entry.reversesEntryId ? (
                onInspectEntryId ? (
                  <button
                    type="button"
                    onClick={() => onInspectEntryId(entry.reversesEntryId!)}
                    className="tt-transition-action inline-flex items-center rounded-sm border border-warning bg-warning-soft px-2 py-0 text-xs font-medium text-warning hover:bg-card focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-primary/30"
                  >
                    Reverses #{entry.reversesEntryId} →
                  </button>
                ) : (
                  <StatusBadge tone="warn" label={`Reverses #${entry.reversesEntryId}`} />
                )
              ) : null}
            </div>

            <CopyButton
              label="Copy entry"
              ariaLabel={`Copy entry #${entry.id} summary`}
              value={() => {
                const lines = entry.postings.map((p) => {
                  const target =
                    p.accountId !== null
                      ? accountsById.get(p.accountId)?.name ?? `Account #${p.accountId}`
                      : categoriesById.get(p.categoryId!)?.name ?? `Category #${p.categoryId}`;
                  return `  ${target}: ${p.amount}`;
                });
                return [
                  `Entry #${entry.id} (${formatDateOnly(entry.entryDate)}) · ${ENTRY_KIND_LABELS[entry.kind] ?? entry.kind}`,
                  entry.description,
                  ...lines,
                ].join("\n");
              }}
            />
          </div>

          <div className="rounded-lg border border-border bg-surface-raised p-4">
            <p className="text-xs text-muted-foreground">Entry amount</p>
            <p className="mt-1 text-figure font-medium text-foreground tabular-nums">
              {formatInr(computeEntryPositiveTotal(entry))}
            </p>
            <p className="mt-1 text-xs text-muted-foreground tabular-nums">
              {isZeroMoney(balanceSum)
                ? "Balanced double-entry (net ₹0.00)"
                : `Net sum: ${formatInr(balanceSum)}`}
            </p>
          </div>

          <div>
            <h3 className="mb-2 text-xs font-medium text-muted-foreground">Balanced postings</h3>
            <DataTable ariaLabel="Entry postings">
              <DataTableHead>
                <tr>
                  <DataTableHeaderCell>Account or category</DataTableHeaderCell>
                  <DataTableHeaderCell>Bucket</DataTableHeaderCell>
                  <DataTableHeaderCell align="right">Amount</DataTableHeaderCell>
                </tr>
              </DataTableHead>
              <DataTableBody>
                {entry.postings.map((posting, idx) => {
                  const account = posting.accountId !== null ? accountsById.get(posting.accountId) : null;
                  const category = posting.categoryId !== null ? categoriesById.get(posting.categoryId) : null;
                  const targetName = account
                    ? account.name
                    : category
                      ? category.name
                      : posting.accountId !== null
                        ? `Account #${posting.accountId}`
                        : `Category #${posting.categoryId}`;
                  return (
                    <DataTableRow key={posting.id ?? idx} dense>
                      <DataTableCell>
                        <p className="font-medium text-foreground">{targetName}</p>
                        {posting.memo ? (
                          <p className="text-xs text-muted-foreground">{posting.memo}</p>
                        ) : null}
                        {posting.originalAmount && posting.originalCurrency ? (
                          <p className="text-xs text-muted-foreground tabular-nums">
                            {formatMoney(posting.originalAmount, posting.originalCurrency)}
                            {posting.fxRate ? ` @ ${posting.fxRate}` : ""}
                          </p>
                        ) : null}
                      </DataTableCell>
                      <DataTableCell className="text-xs text-secondary-foreground">
                        {posting.bucket !== "none" ? formatBucketLabel(posting.bucket) : "—"}
                      </DataTableCell>
                      <DataTableCell
                        numeric
                        className={cn(
                          "font-medium",
                          isNegativeMoney(posting.amount) ? "text-foreground" : "text-positive",
                        )}
                      >
                        {isNegativeMoney(posting.amount)
                          ? formatInr(posting.amount)
                          : `+${formatInr(posting.amount)}`}
                      </DataTableCell>
                    </DataTableRow>
                  );
                })}
              </DataTableBody>
            </DataTable>
          </div>
        </div>
      ) : null}
    </Drawer>
  );
}
