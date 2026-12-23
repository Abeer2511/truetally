import { useMemo, useState } from "react";
import { Link } from "react-router";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { AlertCircle, CheckCircle2, ChevronDown, ChevronRight, Link2, X } from "lucide-react";
import {
  confirmTransfer,
  createTransferLink,
  fetchAccounts,
  fetchEntries,
  fetchLines,
  fetchTransfers,
  rejectTransfer,
  type Account,
  type LineItem,
  type TransferKind,
  type TransferLink,
  type TransferState,
} from "@/api/client";
import { formatDateOnly } from "@/lib/dates";
import { toDisplayErrorMessage } from "@/lib/errors";
import {
  formatInr,
  formatPaise,
  isValidMoneyString,
  parsePaise,
  sumMoneyStrings,
} from "@/lib/money";
import { Button } from "@/ui/button";
import { DisclosurePanel } from "@/ui/disclosure-panel";
import { InrMoneyInput } from "@/ui/inr-money-input";
import { StatusBadge, type StatusTone } from "@/ui/status-badge";

const TRANSFER_STATE_FILTERS: Array<{ value: "" | TransferState; label: string }> = [
  { value: "", label: "All" },
  { value: "suggested", label: "Suggested" },
  { value: "unmatched", label: "Unmatched" },
  { value: "confirmed", label: "Confirmed" },
  { value: "rejected", label: "Rejected" },
];

const TRANSFER_KIND_OPTIONS: Array<{ value: TransferKind; label: string }> = [
  { value: "own_account", label: "Own account" },
  { value: "card_payment", label: "Card payment" },
  { value: "investment", label: "Investment" },
  { value: "lrs", label: "LRS" },
  { value: "loan_given", label: "Loan given" },
  { value: "loan_repaid", label: "Loan repaid" },
];

function stateTone(state: TransferState): StatusTone {
  switch (state) {
    case "confirmed":
      return "ok";
    case "suggested":
      return "info";
    case "unmatched":
      return "warn";
    case "rejected":
      return "neutral";
  }
}

function normalizeMoney(raw: string): string | null {
  const trimmed = raw.trim();
  if (!trimmed) {
    return null;
  }
  if (/^\d{1,16}$/.test(trimmed)) {
    return `${trimmed}.00`;
  }
  if (/^\d{1,16}\.\d$/.test(trimmed)) {
    return `${trimmed}0`;
  }
  return isValidMoneyString(trimmed) && parsePaise(trimmed) > 0n ? trimmed : null;
}

function lineKeyId(accountId: number, lineKey: string): string {
  return `${accountId}:${lineKey}`;
}

export function TransfersPanel({ embedded = false }: { embedded?: boolean }) {
  const queryClient = useQueryClient();

  const [stateFilter, setStateFilter] = useState<"" | TransferState>("");
  const [showOpenAdvances, setShowOpenAdvances] = useState(true);
  const [showManualPair, setShowManualPair] = useState(false);
  const [pairKind, setPairKind] = useState<TransferKind>("own_account");
  const [fromRef, setFromRef] = useState("");
  const [toRef, setToRef] = useState("");
  const [outflowSearch, setOutflowSearch] = useState("");
  const [inflowSearch, setInflowSearch] = useState("");
  const [pinnedFromLine, setPinnedFromLine] = useState<LineItem | null>(null);
  const [matchedAmountInput, setMatchedAmountInput] = useState("");

  const [feedback, setFeedback] = useState<string | null>(null);
  const [actionError, setActionError] = useState<string | null>(null);

  const transfersQuery = useQuery({
    queryKey: ["transfers", stateFilter],
    queryFn: () => fetchTransfers(stateFilter || undefined),
    retry: false,
  });

  const allTransfersQuery = useQuery({
    queryKey: ["transfers", "all"],
    queryFn: () => fetchTransfers(undefined),
    retry: false,
  });

  const accountsQuery = useQuery({
    queryKey: ["accounts"],
    queryFn: () => fetchAccounts(false),
    retry: false,
  });

  const linesQuery = useQuery({
    queryKey: ["lines", "for-pairing"],
    queryFn: () => fetchLines({ limit: 200 }),
    retry: false,
  });

  const outflowSearchQuery = useQuery({
    queryKey: ["lines", "pair-outflow-search", outflowSearch.trim()],
    queryFn: () =>
      fetchLines({
        direction: "D",
        search: outflowSearch.trim() || undefined,
        limit: 100,
      }),
    enabled: showManualPair && outflowSearch.trim().length > 0,
    placeholderData: (prev) => prev,
    retry: false,
  });

  const inflowSearchQuery = useQuery({
    queryKey: ["lines", "pair-inflow-search", inflowSearch.trim()],
    queryFn: () =>
      fetchLines({
        direction: "C",
        search: inflowSearch.trim() || undefined,
        limit: 100,
      }),
    enabled: showManualPair && inflowSearch.trim().length > 0,
    placeholderData: (prev) => prev,
    retry: false,
  });

  const entriesQuery = useQuery({
    queryKey: ["entries", "for-loans"],
    queryFn: () => fetchEntries({ limit: 200 }),
    retry: false,
  });

  const accounts = accountsQuery.data ?? [];
  const accountMap = useMemo(() => {
    const map = new Map<number, Account>();
    for (const acc of accounts) {
      map.set(acc.id, acc);
    }
    return map;
  }, [accounts]);

  const moneyLentAccounts = useMemo(
    () => accounts.filter((a) => a.kind === "money_lent" && !a.archived),
    [accounts],
  );

  const totalLoansOwed = useMemo(
    () => sumMoneyStrings(moneyLentAccounts.map((a) => a.balance)),
    [moneyLentAccounts],
  );

  const moneyLentIds = useMemo(
    () => new Set(moneyLentAccounts.map((a) => a.id)),
    [moneyLentAccounts],
  );

  const allLines = linesQuery.data?.items ?? [];
  const debitLines = useMemo(() => {
    const base = (
      outflowSearch.trim() && outflowSearchQuery.data
        ? outflowSearchQuery.data.items
        : allLines
    ).filter((l) => {
      if (l.direction !== "D" || l.entryKind === "unclassified") {
        return false;
      }
      if (l.transferState === "confirmed") {
        return l.splits.some(
          (s) => s.accountId !== null && s.accountId !== undefined && moneyLentIds.has(s.accountId),
        );
      }
      return true;
    });

    if (
      pinnedFromLine &&
      !base.some(
        (l) => l.accountId === pinnedFromLine.accountId && l.lineKey === pinnedFromLine.lineKey,
      )
    ) {
      return [pinnedFromLine, ...base];
    }
    return base;
  }, [allLines, outflowSearch, outflowSearchQuery.data, pinnedFromLine, moneyLentIds]);

  const creditLines = useMemo(
    () =>
      (inflowSearch.trim() && inflowSearchQuery.data
        ? inflowSearchQuery.data.items
        : allLines
      ).filter(
        (l) =>
          l.direction === "C" &&
          l.entryKind !== "unclassified" &&
          l.transferState !== "confirmed",
      ),
    [allLines, inflowSearch, inflowSearchQuery.data],
  );

  const allTransfers = allTransfersQuery.data ?? [];
  const loanLinks = useMemo(
    () =>
      allTransfers.filter(
        (t) =>
          t.state === "confirmed" &&
          (t.kind === "loan_given" || t.kind === "loan_repaid"),
      ),
    [allTransfers],
  );

  // Compute remaining unsettled amount on loan split lines & inflows in BigInt paise.
  const openLoanAdvances = useMemo(() => {
    const settledByLine = new Map<string, bigint>();
    for (const link of loanLinks) {
      if (link.matchedAmount) {
        const key = lineKeyId(link.from.accountId, link.from.lineKey);
        settledByLine.set(key, (settledByLine.get(key) ?? 0n) + parsePaise(link.matchedAmount));
      }
    }

    const lentAccountIds = new Set(moneyLentAccounts.map((a) => a.id));
    const items: Array<{ line: LineItem; lentAmount: string; remaining: string }> = [];
    for (const line of debitLines) {
      let lentPaise = 0n;
      for (const s of line.splits) {
        if (s.accountId !== null && s.accountId !== undefined && lentAccountIds.has(s.accountId)) {
          lentPaise += parsePaise(s.amount);
        }
      }
      if (lentPaise <= 0n) {
        continue;
      }
      const settled = settledByLine.get(lineKeyId(line.accountId, line.lineKey)) ?? 0n;
      const remaining = lentPaise > settled ? lentPaise - settled : 0n;
      if (remaining > 0n) {
        items.push({
          line,
          lentAmount: formatPaise(lentPaise),
          remaining: formatPaise(remaining),
        });
      }
    }
    return items;
  }, [debitLines, loanLinks, moneyLentAccounts]);

  const loanRepaymentCredits = useMemo(() => {
    const usedByLine = new Map<string, bigint>();
    for (const link of loanLinks) {
      if (link.to && link.matchedAmount) {
        const key = lineKeyId(link.to.accountId, link.to.lineKey);
        usedByLine.set(key, (usedByLine.get(key) ?? 0n) + parsePaise(link.matchedAmount));
      }
    }

    return creditLines
      .map((line) => {
        const total = parsePaise(line.amount);
        const used = usedByLine.get(lineKeyId(line.accountId, line.lineKey)) ?? 0n;
        const available = total > used ? total - used : 0n;
        return { line, available: formatPaise(available), availablePaise: available };
      })
      .filter((x) => x.availablePaise > 0n);
  }, [creditLines, loanLinks]);

  function invalidateAll() {
    void queryClient.invalidateQueries({ queryKey: ["transfers"] });
    void queryClient.invalidateQueries({ queryKey: ["lines"] });
    void queryClient.invalidateQueries({ queryKey: ["entries"] });
    void queryClient.invalidateQueries({ queryKey: ["accounts"] });
    void queryClient.invalidateQueries({ queryKey: ["months"] });
    void queryClient.invalidateQueries({ queryKey: ["unknown-payees"] });
  }

  const confirmMutation = useMutation({
    mutationFn: confirmTransfer,
    onMutate: () => {
      setActionError(null);
      setFeedback(null);
    },
    onSuccess: () => {
      setFeedback("Transfer confirmed and clearing balances updated.");
      invalidateAll();
    },
    onError: (err) => {
      setActionError(toDisplayErrorMessage(err, "Could not confirm transfer."));
    },
  });

  const rejectMutation = useMutation({
    mutationFn: rejectTransfer,
    onMutate: () => {
      setActionError(null);
      setFeedback(null);
    },
    onSuccess: () => {
      setFeedback("Transfer pair rejected; it will not be suggested again.");
      invalidateAll();
    },
    onError: (err) => {
      setActionError(toDisplayErrorMessage(err, "Could not reject transfer."));
    },
  });

  const createMutation = useMutation({
    mutationFn: createTransferLink,
    onMutate: () => {
      setActionError(null);
      setFeedback(null);
    },
    onSuccess: () => {
      setShowManualPair(false);
      setFromRef("");
      setToRef("");
      setOutflowSearch("");
      setInflowSearch("");
      setPinnedFromLine(null);
      setMatchedAmountInput("");
      setFeedback("Transfer link created and confirmed.");
      invalidateAll();
    },
    onError: (err) => {
      setActionError(toDisplayErrorMessage(err, "Could not create transfer link."));
    },
  });

  function parseRefString(value: string): { accountId: number; lineKey: string } | null {
    const idx = value.indexOf(":");
    if (idx <= 0) {
      return null;
    }
    const accountId = Number(value.slice(0, idx));
    const lineKey = value.slice(idx + 1);
    if (!Number.isInteger(accountId) || accountId <= 0 || lineKey.length !== 64) {
      return null;
    }
    return { accountId, lineKey };
  }

  function handlePairSubmit(event: React.FormEvent) {
    event.preventDefault();
    setActionError(null);

    const from = parseRefString(fromRef);
    const to = parseRefString(toRef);
    if (!from || !to) {
      setActionError("Select both an outflow line and an inflow line.");
      return;
    }

    let matchedAmount: string | undefined;
    if (matchedAmountInput.trim()) {
      const normalized = normalizeMoney(matchedAmountInput);
      if (!normalized) {
        setActionError("Matched amount must be a positive decimal amount.");
        return;
      }
      matchedAmount = normalized;
    }

    createMutation.mutate({
      kind: pairKind,
      from,
      to,
      ...(matchedAmount ? { matchedAmount } : {}),
    });
  }

  function openLoanSettlement(fromLine: LineItem, remaining: string) {
    setPairKind("loan_given");
    setPinnedFromLine(fromLine);
    setFromRef(lineKeyId(fromLine.accountId, fromLine.lineKey));
    setMatchedAmountInput(remaining);
    setShowManualPair(true);
    setActionError(null);
  }

  const transfers = transfersQuery.data ?? [];
  const entriesCount = entriesQuery.data?.items.length ?? 0;

  return (
    <div className="flex flex-col gap-6">
      {!embedded ? (
        <header>
          <h1 className="text-title font-medium text-foreground">Transfers &amp; loans</h1>
          <p className="mt-1 text-sm text-secondary-foreground">
            Confirm suggested self-transfers, track card payments in transit, and settle interpersonal loans.
          </p>
        </header>
      ) : null}

      {actionError ? (
        <div
          role="alert"
          className="flex items-start gap-2 rounded-lg border border-destructive/30 bg-destructive-soft px-4 py-3 text-sm text-destructive"
        >
          <AlertCircle className="mt-0.5 size-icon-sm shrink-0" aria-hidden="true" />
          <span>{actionError}</span>
        </div>
      ) : null}

      {feedback ? (
        <div
          role="status"
          className="flex items-start gap-2 rounded-lg border border-positive/30 bg-positive-soft px-4 py-3 text-sm text-positive"
        >
          <CheckCircle2 className="mt-0.5 size-icon-sm shrink-0" aria-hidden="true" />
          <span>{feedback}</span>
        </div>
      ) : null}

      {/* Open Loans / Counterparty Balances (dev-branch carry-over) */}
      <section className="tt-glass-card rounded-xl border border-border p-5">
        <div className="flex flex-wrap items-start justify-between gap-4">
          <div>
            <h2 className="text-base font-medium text-foreground">
              Open loans &amp; counterparty balances
            </h2>
            <p className="mt-1 text-xs text-muted-foreground">
              Tracked on dedicated friend-loan accounts so shared expenses and repayments never distort personal income or spending.
            </p>
          </div>
          <div className="text-right">
            <span className="text-xs text-muted-foreground">Total owed to you</span>
            <p className="text-figure font-medium text-foreground tabular-nums">
              {formatInr(totalLoansOwed)}
            </p>
            <Link
              to="/loans"
              className="mt-1 inline-block text-xs font-medium text-primary underline-offset-4 hover:underline"
            >
              Manage loan parties →
            </Link>
          </div>
        </div>

        {moneyLentAccounts.length === 0 ? (
          <p className="mt-4 text-sm text-secondary-foreground">
            No loan parties yet. Add one in{" "}
            <Link to="/loans" className="font-medium text-primary underline">
              Loan parties
            </Link>{" "}
            to track who owes what.
          </p>
        ) : (
          <div className="mt-4 grid gap-3 sm:grid-cols-2 lg:grid-cols-3">
            {moneyLentAccounts.map((acc) => (
              <div
                key={acc.id}
                className="flex items-center justify-between rounded-lg border border-border bg-background px-4 py-3"
              >
                <div>
                  <div className="flex flex-wrap items-center gap-2">
                    <span className="text-sm font-medium text-foreground">{acc.name}</span>
                    {acc.loanGroup ? (
                      <span className="rounded-sm bg-surface-raised px-1.5 py-0.5 text-xs text-secondary-foreground">
                        {acc.loanGroup}
                      </span>
                    ) : null}
                  </div>
                  <div className="text-xs text-muted-foreground">
                    As of {formatDateOnly(acc.balanceAsOf, "Opening")}
                  </div>
                </div>
                <div className="text-sm font-medium text-foreground tabular-nums">
                  {formatInr(acc.balance)}
                </div>
              </div>
            ))}
          </div>
        )}

        {openLoanAdvances.length > 0 ? (
          <div className="mt-4 border-t border-border pt-4">
            <button
              type="button"
              aria-expanded={showOpenAdvances}
              onClick={() => setShowOpenAdvances((prev) => !prev)}
              className="flex w-full items-center justify-between gap-2 rounded-sm text-left text-xs font-medium text-secondary-foreground hover:text-foreground focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-primary/30"
            >
              <span className="inline-flex items-center gap-2">
                {showOpenAdvances ? (
                  <ChevronDown className="size-icon-sm text-muted-foreground" aria-hidden="true" />
                ) : (
                  <ChevronRight className="size-icon-sm text-muted-foreground" aria-hidden="true" />
                )}
                <span>Unsettled loan advances ({openLoanAdvances.length})</span>
              </span>
              <span className="text-muted-foreground">
                {showOpenAdvances ? "Collapse" : "Expand"}
              </span>
            </button>

            <DisclosurePanel open={showOpenAdvances}>
              <div className="mt-2 flex flex-col gap-2">
                {openLoanAdvances.map(({ line, lentAmount, remaining }) => (
                  <div
                    key={lineKeyId(line.accountId, line.lineKey)}
                    className="flex flex-wrap items-center justify-between gap-2 rounded-lg border border-border px-3 py-2 text-xs"
                  >
                    <div>
                      <span className="font-medium text-foreground">
                        {accountMap.get(line.accountId)?.name ?? `Account #${line.accountId}`}
                      </span>
                      {" · "}
                      <span className="text-muted-foreground">{formatDateOnly(line.postingDate)}</span>
                      {" · "}
                      <span className="text-secondary-foreground">{line.description}</span>
                    </div>
                    <div className="flex items-center gap-3">
                      <span className="tabular-nums text-foreground">
                        Remaining {formatInr(remaining)} of {formatInr(lentAmount)}
                      </span>
                      <Button
                        type="button"
                        size="sm"
                        variant="outline"
                        onClick={() => openLoanSettlement(line, remaining)}
                      >
                        <Link2 className="size-icon-sm" aria-hidden="true" />
                        Settle
                      </Button>
                    </div>
                  </div>
                ))}
              </div>
            </DisclosurePanel>
          </div>
        ) : null}
      </section>

      {/* Transfer queue controls + Pair by hand */}
      <section className="tt-glass-card rounded-xl border border-border p-5">
        <div className="flex flex-wrap items-center justify-between gap-3">
          <div
            role="tablist"
            aria-label="Filter transfers"
            className="inline-flex flex-wrap gap-1 rounded-md border border-border bg-surface-raised p-1"
          >
            {TRANSFER_STATE_FILTERS.map((opt) => (
              <button
                key={opt.value || "all"}
                type="button"
                role="tab"
                aria-selected={stateFilter === opt.value}
                onClick={() => setStateFilter(opt.value)}
                className={
                  stateFilter === opt.value
                    ? "tt-transition-action rounded-sm bg-card px-3 py-1 text-xs font-medium text-foreground outline-none focus-visible:ring-2 focus-visible:ring-primary/30"
                    : "tt-transition-action rounded-sm px-3 py-1 text-xs font-medium text-secondary-foreground outline-none hover:text-foreground focus-visible:ring-2 focus-visible:ring-primary/30"
                }
              >
                {opt.label}
              </button>
            ))}
          </div>

          <Button
            type="button"
            size="sm"
            variant={showManualPair ? "outline" : "default"}
            onClick={() => setShowManualPair((prev) => !prev)}
          >
            <Link2 className="size-icon-sm" aria-hidden="true" />
            {showManualPair ? "Close manual pair" : "Pair by hand"}
          </Button>
        </div>

        {showManualPair ? (
          <form
            onSubmit={handlePairSubmit}
            className="mt-4 grid gap-3 rounded-lg border border-border bg-surface-raised p-4 md:grid-cols-2"
          >
            <div>
              <label htmlFor="pair-kind" className="block text-xs font-medium text-secondary-foreground">
                Link kind
              </label>
              <select
                id="pair-kind"
                value={pairKind}
                onChange={(e) => setPairKind(e.target.value as TransferKind)}
                className="mt-1 w-full rounded-md border border-border bg-input-bg px-3 py-2 text-sm text-foreground"
              >
                {TRANSFER_KIND_OPTIONS.map((k) => (
                  <option key={k.value} value={k.value}>
                    {k.label}
                  </option>
                ))}
              </select>
            </div>

            <div>
              <label htmlFor="pair-matched-amount" className="block text-xs font-medium text-secondary-foreground">
                Matched amount (optional partial settlement)
              </label>
              <InrMoneyInput
                id="pair-matched-amount"
                placeholder="Full match"
                value={matchedAmountInput}
                onChange={setMatchedAmountInput}
                className="mt-1"
              />
            </div>

            <div>
              <label htmlFor="pair-from" className="block text-xs font-medium text-secondary-foreground">
                Outflow line (Debit)
              </label>
              <input
                type="search"
                aria-label="Search outflow lines"
                placeholder="Search debit narration or VPA..."
                value={outflowSearch}
                onChange={(e) => setOutflowSearch(e.target.value)}
                className="mt-1 w-full rounded-md border border-border bg-input-bg px-3 py-1 text-xs text-foreground"
              />
              <select
                id="pair-from"
                value={fromRef}
                onChange={(e) => setFromRef(e.target.value)}
                className="mt-2 h-nav-row w-full rounded-md border border-border bg-input-bg px-3 text-sm text-foreground"
              >
                <option value="">Select outflow...</option>
                {debitLines.map((line) => {
                  const val = lineKeyId(line.accountId, line.lineKey);
                  const accName = accountMap.get(line.accountId)?.name ?? `#${line.accountId}`;
                  return (
                    <option key={val} value={val}>
                      {line.postingDate} · {accName} · {formatInr(line.amount)} · {line.description.slice(0, 48)}
                    </option>
                  );
                })}
              </select>
            </div>

            <div>
              <label htmlFor="pair-to" className="block text-xs font-medium text-secondary-foreground">
                Inflow line (Credit)
              </label>
              <input
                type="search"
                aria-label="Search inflow lines"
                placeholder="Search credit narration or VPA..."
                value={inflowSearch}
                onChange={(e) => setInflowSearch(e.target.value)}
                className="mt-1 w-full rounded-md border border-border bg-input-bg px-3 py-1 text-xs text-foreground"
              />
              <select
                id="pair-to"
                value={toRef}
                onChange={(e) => setToRef(e.target.value)}
                className="mt-2 h-nav-row w-full rounded-md border border-border bg-input-bg px-3 text-sm text-foreground"
              >
                <option value="">Select inflow...</option>
                {(pairKind === "loan_given" || pairKind === "loan_repaid"
                  ? loanRepaymentCredits.map((x) => x.line)
                  : creditLines
                ).map((line) => {
                  const val = lineKeyId(line.accountId, line.lineKey);
                  const accName = accountMap.get(line.accountId)?.name ?? `#${line.accountId}`;
                  return (
                    <option key={val} value={val}>
                      {line.postingDate} · {accName} · {formatInr(line.amount)} · {line.description.slice(0, 48)}
                    </option>
                  );
                })}
              </select>
            </div>

            <p className="text-xs text-muted-foreground md:col-span-2">
              Only classified, unpaired lines (or partial loan splits) can be selected. Label unclassified rows in Review → All lines first.
            </p>
            <div className="flex items-center justify-end gap-2 md:col-span-2">
              <Button
                type="button"
                variant="outline"
                size="sm"
                onClick={() => setShowManualPair(false)}
              >
                <X className="size-icon-sm" aria-hidden="true" />
                Cancel
              </Button>
              <Button type="submit" size="sm" disabled={createMutation.isPending}>
                {createMutation.isPending ? "Linking..." : "Confirm link"}
              </Button>
            </div>
          </form>
        ) : null}

        {transfersQuery.isLoading ? (
          <p className="mt-4 text-sm text-muted-foreground">Loading transfers...</p>
        ) : transfers.length === 0 ? (
          <p className="mt-4 text-sm text-secondary-foreground">
            No transfer links match this filter{entriesCount === 0 ? " yet." : "."}
          </p>
        ) : (
          <div className="mt-4 overflow-x-auto">
            <table className="w-full border-collapse text-left text-sm">
              <thead>
                <tr className="border-b border-border text-xs text-muted-foreground">
                  <th className="py-2 pr-3 font-medium">State</th>
                  <th className="py-2 pr-3 font-medium">Kind</th>
                  <th className="py-2 pr-3 font-medium">From</th>
                  <th className="py-2 pr-3 font-medium">To</th>
                  <th className="py-2 pr-3 text-right font-medium">Amount</th>
                  <th className="py-2 text-right font-medium">Actions</th>
                </tr>
              </thead>
              <tbody>
                {transfers.map((item: TransferLink) => {
                  const fromAcc = accountMap.get(item.from.accountId)?.name ?? `Account #${item.from.accountId}`;
                  const toAcc = item.to
                    ? (accountMap.get(item.to.accountId)?.name ?? `Account #${item.to.accountId}`)
                    : null;

                  return (
                    <tr key={item.id} className="border-b border-border last:border-b-0">
                      <td className="py-3 pr-3 align-top">
                        <div className="flex flex-col gap-1">
                          <StatusBadge tone={stateTone(item.state)} label={item.state} />
                          {item.matchedOn ? (
                            <span className="text-xs text-muted-foreground">via {item.matchedOn}</span>
                          ) : item.waitingDays !== null ? (
                            <span className="text-xs text-warning tabular-nums">
                              Waiting {item.waitingDays}d
                            </span>
                          ) : null}
                        </div>
                      </td>
                      <td className="py-3 pr-3 align-top text-xs text-secondary-foreground">
                        {item.kind}
                      </td>
                      <td className="py-3 pr-3 align-top">
                        <div className="font-medium text-foreground">{fromAcc}</div>
                        <div className="text-xs text-muted-foreground">
                          {formatDateOnly(item.from.postingDate)} · {item.from.description}
                        </div>
                      </td>
                      <td className="py-3 pr-3 align-top">
                        {item.to ? (
                          <>
                            <div className="font-medium text-foreground">{toAcc}</div>
                            <div className="text-xs text-muted-foreground">
                              {formatDateOnly(item.to.postingDate)} · {item.to.description}
                            </div>
                          </>
                        ) : (
                          <span className="text-xs text-muted-foreground">Waiting for other side</span>
                        )}
                      </td>
                      <td className="py-3 pr-3 text-right align-top tabular-nums">
                        <div className="font-medium text-foreground">
                          {formatInr(item.matchedAmount ?? item.from.amount)}
                        </div>
                        {item.matchedAmount && item.matchedAmount !== item.from.amount ? (
                          <div className="text-xs text-muted-foreground">
                            of {formatInr(item.from.amount)}
                          </div>
                        ) : null}
                      </td>
                      <td className="py-3 text-right align-top">
                        <div className="flex justify-end gap-2">
                          {item.state === "suggested" ? (
                            <>
                              <Button
                                type="button"
                                size="sm"
                                disabled={confirmMutation.isPending}
                                onClick={() => confirmMutation.mutate(item.id)}
                              >
                                Confirm
                              </Button>
                              <Button
                                type="button"
                                size="sm"
                                variant="outline"
                                disabled={rejectMutation.isPending}
                                onClick={() => rejectMutation.mutate(item.id)}
                              >
                                Reject
                              </Button>
                            </>
                          ) : item.state === "confirmed" ? (
                            <Button
                              type="button"
                              size="sm"
                              variant="outline"
                              disabled={rejectMutation.isPending}
                              onClick={() => rejectMutation.mutate(item.id)}
                            >
                              Unlink
                            </Button>
                          ) : null}
                        </div>
                      </td>
                    </tr>
                  );
                })}
              </tbody>
            </table>
          </div>
        )}
      </section>
    </div>
  );
}
