import { useMemo, useState, type FormEvent } from "react";
import { useMutation, useQueryClient } from "@tanstack/react-query";
import { ArrowRight, Layers, Wallet } from "lucide-react";
import {
  bulkAllocateStockCost,
  createCostAllocation,
  setStockWalletAccount,
  type Account,
  type BulkCostAllocationItemInput,
  type CostAllocationKind,
  type InvestmentHolding,
  type MarketCapTier,
  type StockWalletSummary,
} from "@/api/client";
import { toDisplayErrorMessage } from "@/lib/errors";
import {
  formatInr,
  isNegativeMoney,
  isValidMoneyString,
  negateMoneyString,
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
import { Dialog } from "@/ui/dialog";
import { InrMoneyInput } from "@/ui/inr-money-input";
import { StatusBadge } from "@/ui/status-badge";

export const SECTOR_SUGGESTIONS = [
  "Financials",
  "IT & Tech",
  "Consumer",
  "Auto & Mobility",
  "Healthcare",
  "Energy & Power",
  "Industrials",
  "Metals & Materials",
  "Telecom",
  "Index / Diversified",
  "Real Estate",
] as const;

export const MARKET_CAP_OPTIONS: Array<{ value: "" | MarketCapTier; label: string }> = [
  { value: "", label: "Untagged" },
  { value: "large_cap", label: "Large cap" },
  { value: "mid_cap", label: "Mid cap" },
  { value: "small_cap", label: "Small cap" },
  { value: "multi_cap", label: "Flexi / Multi-cap" },
  { value: "international", label: "International" },
  { value: "debt", label: "Debt / Bonds" },
  { value: "other", label: "Other" },
];

function todayLocalIsoDate(): string {
  const now = new Date();
  const y = now.getFullYear();
  const m = String(now.getMonth() + 1).padStart(2, "0");
  const d = String(now.getDate()).padStart(2, "0");
  return `${y}-${m}-${d}`;
}

function normalizePositiveOrSignedMoney(raw: string, allowNegative: boolean): string | null {
  const cleaned = raw.trim().replace(/[₹,\s]/g, "");
  if (!cleaned) {
    return null;
  }
  const pattern = allowNegative ? /^-?\d{1,16}$/ : /^\d{1,16}$/;
  const oneDecPattern = allowNegative ? /^-?\d{1,16}\.\d$/ : /^\d{1,16}\.\d$/;
  if (pattern.test(cleaned)) {
    return `${cleaned}.00`;
  }
  if (oneDecPattern.test(cleaned)) {
    return `${cleaned}0`;
  }
  if (!isValidMoneyString(cleaned)) {
    return null;
  }
  if (!allowNegative && cleaned.startsWith("-")) {
    return null;
  }
  return cleaned;
}

interface BulkDraftRow {
  amount: string;
  sector: string;
  marketCap: "" | MarketCapTier;
}

interface StockWalletCardProps {
  holdings: InvestmentHolding[];
  accounts: Account[];
  wallet: StockWalletSummary;
  onSelectInstrument?: (instrumentId: number) => void;
}

export function StockWalletCard({
  holdings,
  accounts,
  wallet,
  onSelectInstrument,
}: StockWalletCardProps) {
  const queryClient = useQueryClient();
  const actionPulse = useConfirmPulse();

  const investmentAccounts = useMemo(
    () => accounts.filter((a) => !a.archived && a.kind === "investment"),
    [accounts],
  );

  // Prioritize Indian stocks & ETFs (where CDSL CAS omits cost basis), then include all holdings.
  const targetHoldings = useMemo(() => {
    const stocks = holdings.filter((h) => h.kind === "stock_in" || h.kind === "etf");
    const rest = holdings.filter((h) => h.kind !== "stock_in" && h.kind !== "etf");
    return [...stocks, ...rest];
  }, [holdings]);

  const stockHoldingsForBulk = useMemo(() => {
    const equities = holdings.filter(
      (h) => h.kind === "stock_in" || h.kind === "etf" || h.kind === "stock_us",
    );
    return equities.length > 0 ? equities : holdings;
  }, [holdings]);

  const [selectedStockId, setSelectedStockId] = useState<string>("");
  const [allocKind, setAllocKind] = useState<CostAllocationKind>("buy");
  const [allocAmount, setAllocAmount] = useState("");
  const [allocDate, setAllocDate] = useState<string>(() => todayLocalIsoDate());
  const [allocNote, setAllocNote] = useState("");
  const [countAgainstWallet, setCountAgainstWallet] = useState(true);
  const [walletError, setWalletError] = useState<string | null>(null);
  const [walletFeedback, setWalletFeedback] = useState<string | null>(null);

  // Bulk distribution modal state
  const [showBulkDialog, setShowBulkDialog] = useState(false);
  const [bulkDate, setBulkDate] = useState<string>(() => todayLocalIsoDate());
  const [bulkUseWallet, setBulkUseWallet] = useState(true);
  const [replaceInitial, setReplaceInitial] = useState(true);
  const [bulkError, setBulkError] = useState<string | null>(null);
  const [drafts, setDrafts] = useState<Record<number, BulkDraftRow>>({});

  const effectiveTargetId =
    selectedStockId && targetHoldings.some((h) => String(h.instrumentId) === selectedStockId)
      ? selectedStockId
      : targetHoldings[0]
        ? String(targetHoldings[0].instrumentId)
        : "";

  const walletMutation = useMutation({
    mutationFn: (accountId: number | null) => setStockWalletAccount(accountId),
    onSuccess: (updated) => {
      setWalletError(null);
      setWalletFeedback(
        updated.walletAccountName
          ? `Linked ${updated.walletAccountName} as broker cash wallet`
          : "Cleared broker cash wallet link",
      );
      actionPulse.trigger();
      void queryClient.invalidateQueries({ queryKey: ["investments"] });
      void queryClient.invalidateQueries({ queryKey: ["net-worth"] });
    },
    onError: (err) => setWalletError(toDisplayErrorMessage(err, "Could not update broker wallet")),
  });

  const allocateMutation = useMutation({
    mutationFn: createCostAllocation,
    onSuccess: (created) => {
      setWalletError(null);
      setAllocAmount("");
      setAllocNote("");
      setWalletFeedback(`Recorded cost allocation on ${created.instrumentName}`);
      actionPulse.trigger();
      onSelectInstrument?.(created.instrumentId);
      void queryClient.invalidateQueries({ queryKey: ["investments"] });
      void queryClient.invalidateQueries({ queryKey: ["investments", "detail", created.instrumentId] });
      void queryClient.invalidateQueries({ queryKey: ["net-worth"] });
    },
    onError: (err) => setWalletError(toDisplayErrorMessage(err, "Could not allocate cost")),
  });

  const bulkMutation = useMutation({
    mutationFn: bulkAllocateStockCost,
    onSuccess: () => {
      setBulkError(null);
      setShowBulkDialog(false);
      setWalletFeedback("Saved stock cost distribution and tags");
      actionPulse.trigger();
      void queryClient.invalidateQueries({ queryKey: ["investments"] });
      void queryClient.invalidateQueries({ queryKey: ["investments", "detail"] });
      void queryClient.invalidateQueries({ queryKey: ["net-worth"] });
    },
    onError: (err) => setBulkError(toDisplayErrorMessage(err, "Could not save stock allocations")),
  });

  function openBulkDistributor() {
    const initialDrafts: Record<number, BulkDraftRow> = {};
    for (const h of stockHoldingsForBulk) {
      initialDrafts[h.instrumentId] = {
        amount: h.allocatedCostInr && !isNegativeMoney(h.allocatedCostInr) ? h.allocatedCostInr : "",
        sector: h.sector ?? "",
        marketCap: (h.marketCap ?? "") as "" | MarketCapTier,
      };
    }
    setDrafts(initialDrafts);
    setBulkDate(todayLocalIsoDate());
    setBulkUseWallet(wallet.walletAccountId !== null);
    setReplaceInitial(true);
    setBulkError(null);
    setShowBulkDialog(true);
  }

  function handleMoveSubmit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    setWalletError(null);
    setWalletFeedback(null);

    if (!effectiveTargetId) {
      setWalletError("Import stock holdings first before allocating cost.");
      return;
    }

    const allowNegInput = allocKind === "adjustment";
    const normalized = normalizePositiveOrSignedMoney(allocAmount, allowNegInput);
    if (!normalized || parsePaise(normalized) === 0n) {
      setWalletError("Enter a non-zero allocation amount.");
      return;
    }

    const signedAmount =
      allocKind === "sell" && !normalized.startsWith("-")
        ? negateMoneyString(normalized)
        : normalized;

    allocateMutation.mutate({
      instrumentId: Number(effectiveTargetId),
      sourceAccountId:
        countAgainstWallet && wallet.walletAccountId !== null ? wallet.walletAccountId : null,
      allocationDate: allocDate,
      amountInr: signedAmount,
      kind: allocKind,
      note: allocNote.trim() || null,
    });
  }

  function handleBulkSubmit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    setBulkError(null);

    const items: BulkCostAllocationItemInput[] = [];
    for (const h of stockHoldingsForBulk) {
      const draft = drafts[h.instrumentId] ?? { amount: "", sector: "", marketCap: "" };
      let amountStr = "0.00";
      if (draft.amount.trim()) {
        const normalized = normalizePositiveOrSignedMoney(draft.amount, false);
        if (!normalized) {
          setBulkError(`Enter a valid non-negative cost amount for ${h.name}.`);
          return;
        }
        amountStr = normalized;
      }

      items.push({
        instrumentId: h.instrumentId,
        amountInr: amountStr,
        kind: "initial",
        sector: draft.sector.trim() || null,
        marketCap: draft.marketCap || null,
      });
    }

    if (items.length === 0) {
      setBulkError("No holdings available to allocate.");
      return;
    }

    bulkMutation.mutate({
      sourceAccountId:
        bulkUseWallet && wallet.walletAccountId !== null ? wallet.walletAccountId : null,
      allocationDate: bulkDate,
      replaceInitialAllocations: replaceInitial,
      items,
    });
  }

  const bulkSummary = useMemo(() => {
    const validAmounts: string[] = [];
    for (const h of stockHoldingsForBulk) {
      const raw = drafts[h.instrumentId]?.amount ?? "";
      const norm = normalizePositiveOrSignedMoney(raw, false);
      if (norm) {
        validAmounts.push(norm);
      }
    }
    const assigned = sumMoneyStrings(validAmounts);
    const remaining =
      wallet.walletAccountId !== null
        ? subtractMoneyStrings(wallet.fundedInr, assigned)
        : "0.00";
    return { assigned, remaining };
  }, [stockHoldingsForBulk, drafts, wallet.walletAccountId, wallet.fundedInr]);

  const idlePositive =
    wallet.walletAccountId !== null && parsePaise(wallet.unallocatedCashInr) > 0n;

  return (
    <section
      aria-label="Broker wallet and stock cost allocation"
      className="tt-glass-card flex flex-col justify-between gap-4 rounded-xl border border-border p-5 lg:col-span-8"
    >
      <div className="flex flex-wrap items-start justify-between gap-3">
        <div className="min-w-0">
          <div className="flex flex-wrap items-center gap-2">
            <Wallet className="size-icon-sm text-secondary-foreground" strokeWidth={1.5} aria-hidden="true" />
            <h2 className="text-base font-medium text-foreground">Deploy broker cash &amp; cost basis</h2>
            {idlePositive ? (
              <StatusBadge
                tone="ok"
                label={`${formatInr(wallet.unallocatedCashInr)} idle`}
              />
            ) : null}
          </div>
          <p className="mt-1 text-xs text-muted-foreground">
            Link your broker wallet account to distribute opening lump sums or new wallet transfers across stocks.
          </p>
        </div>

        <div className="flex flex-wrap items-center gap-2">
          <ConfirmPulse active={actionPulse.active} pulseKey={actionPulse.pulseKey}>
            <Button
              type="button"
              size="sm"
              variant="outline"
              disabled={stockHoldingsForBulk.length === 0}
              onClick={openBulkDistributor}
            >
              <Layers className="size-icon-sm" strokeWidth={1.5} aria-hidden="true" />
              Distribute bulk cost &amp; sectors
            </Button>
          </ConfirmPulse>
        </div>
      </div>

      {/* Wallet Link + Balance Strip */}
      <div className="grid grid-cols-1 gap-3 rounded-lg border border-border bg-surface-raised p-4 sm:grid-cols-12">
        <div className="sm:col-span-5">
          <label
            htmlFor="stock-wallet-select"
            className="block text-xs font-medium text-secondary-foreground"
          >
            Broker cash wallet
          </label>
          <select
            id="stock-wallet-select"
            aria-label="Broker cash wallet"
            value={wallet.walletAccountId ?? ""}
            disabled={walletMutation.isPending}
            onChange={(e) => {
              const next = e.target.value ? Number(e.target.value) : null;
              walletMutation.mutate(next);
            }}
            className="mt-1 h-nav-row w-full rounded-md border border-input bg-input-bg px-3 text-xs text-foreground outline-none focus:border-primary focus:ring-2 focus:ring-primary/30"
          >
            <option value="">Not linked (track costs standalone)</option>
            {investmentAccounts.map((acc) => (
              <option key={acc.id} value={acc.id}>
                {acc.name}
              </option>
            ))}
          </select>
        </div>

        <div className="grid grid-cols-3 gap-3 sm:col-span-7">
          <div className="rounded-md border border-border bg-card px-3 py-2">
            <p className="text-xs text-muted-foreground">Funded cash</p>
            <p className="mt-1 text-sm font-medium tabular-nums text-foreground whitespace-nowrap">
              {formatInr(wallet.fundedInr)}
            </p>
          </div>
          <div className="rounded-md border border-border bg-card px-3 py-2">
            <p className="text-xs text-muted-foreground">Distributed</p>
            <p className="mt-1 text-sm font-medium tabular-nums text-foreground whitespace-nowrap">
              {formatInr(wallet.allocatedToStocksInr)}
            </p>
          </div>
          <div className="rounded-md border border-border bg-card px-3 py-2">
            <p className="text-xs text-muted-foreground">Idle wallet</p>
            <p
              className={cn(
                "mt-1 text-sm font-medium tabular-nums whitespace-nowrap",
                isNegativeMoney(wallet.unallocatedCashInr)
                  ? "text-warning"
                  : parsePaise(wallet.unallocatedCashInr) > 0n
                    ? "text-positive"
                    : "text-foreground",
              )}
            >
              {formatInr(wallet.unallocatedCashInr)}
            </p>
          </div>
        </div>
      </div>

      {/* Inline Move Money Form */}
      <form onSubmit={handleMoveSubmit} className="flex flex-col gap-3">
        <div className="grid grid-cols-1 gap-3 sm:grid-cols-12">
          <div className="sm:col-span-4">
            <label
              htmlFor="move-stock-select"
              className="block text-xs font-medium text-secondary-foreground"
            >
              Stock or holding
            </label>
            <select
              id="move-stock-select"
              value={effectiveTargetId}
              onChange={(e) => setSelectedStockId(e.target.value)}
              className="mt-1 h-nav-row w-full rounded-md border border-input bg-input-bg px-3 text-xs text-foreground outline-none focus:border-primary focus:ring-2 focus:ring-primary/30"
            >
              {targetHoldings.length === 0 ? (
                <option value="">No holdings imported</option>
              ) : (
                targetHoldings.map((h) => (
                  <option key={h.instrumentId} value={h.instrumentId}>
                    {h.name}
                  </option>
                ))
              )}
            </select>
          </div>

          <div className="sm:col-span-2">
            <label
              htmlFor="move-stock-kind"
              className="block text-xs font-medium text-secondary-foreground"
            >
              Action
            </label>
            <select
              id="move-stock-kind"
              value={allocKind}
              onChange={(e) => setAllocKind(e.target.value as CostAllocationKind)}
              className="mt-1 h-nav-row w-full rounded-md border border-input bg-input-bg px-2 text-xs text-foreground outline-none focus:border-primary focus:ring-2 focus:ring-primary/30"
            >
              <option value="buy">Buy (+)</option>
              <option value="initial">Initial (+)</option>
              <option value="sell">Sell (−)</option>
              <option value="adjustment">Adjust (±)</option>
            </select>
          </div>

          <div className="sm:col-span-3">
            <label
              htmlFor="move-stock-amount"
              className="block text-xs font-medium text-secondary-foreground"
            >
              Amount (₹)
            </label>
            <InrMoneyInput
              id="move-stock-amount"
              size="md"
              allowNegative={allocKind === "adjustment"}
              ariaLabel="Stock allocation amount"
              placeholder="15,000"
              value={allocAmount}
              onChange={setAllocAmount}
              className="mt-1"
            />
          </div>

          <div className="sm:col-span-3">
            <label
              htmlFor="move-stock-date"
              className="block text-xs font-medium text-secondary-foreground"
            >
              Date
            </label>
            <input
              id="move-stock-date"
              type="date"
              value={allocDate}
              onChange={(e) => setAllocDate(e.target.value)}
              className="mt-1 h-nav-row w-full rounded-md border border-input bg-input-bg px-3 text-xs text-foreground outline-none focus:border-primary focus:ring-2 focus:ring-primary/30"
            />
          </div>
        </div>

        <div className="flex flex-wrap items-center justify-between gap-3">
          <div className="flex min-w-0 flex-1 flex-wrap items-center gap-4">
            <input
              type="text"
              value={allocNote}
              onChange={(e) => setAllocNote(e.target.value)}
              aria-label="Allocation note"
              placeholder="Optional note (broker trade or batch ref)"
              className="h-8 min-w-48 flex-1 rounded-md border border-input bg-input-bg px-3 text-xs text-foreground placeholder:text-muted-foreground outline-none focus:border-primary focus:ring-2 focus:ring-primary/30"
            />
            {wallet.walletAccountId !== null ? (
              <label className="inline-flex items-center gap-2 text-xs text-secondary-foreground">
                <input
                  type="checkbox"
                  checked={countAgainstWallet}
                  onChange={(e) => setCountAgainstWallet(e.target.checked)}
                />
                Use {wallet.walletAccountName} balance
              </label>
            ) : null}
          </div>

          <Button
            type="submit"
            size="sm"
            disabled={allocateMutation.isPending || targetHoldings.length === 0}
          >
            <span>{allocateMutation.isPending ? "Saving..." : "Allocate cost"}</span>
            <ArrowRight className="size-icon-sm" strokeWidth={1.5} aria-hidden="true" />
          </Button>
        </div>

        {walletError ? (
          <p role="alert" className="text-xs font-medium text-destructive">
            {walletError}
          </p>
        ) : null}
        {walletFeedback ? (
          <p role="status" className="text-xs font-medium text-positive">
            {walletFeedback}
          </p>
        ) : null}
      </form>

      {/* Bulk Initial Distribution & Sector Tagging Modal */}
      <Dialog
        open={showBulkDialog}
        size="wide"
        onClose={() => setShowBulkDialog(false)}
        title="Distribute stock cost & tags"
        description="Assign initial invested amounts and sectors across your stocks. Future CAS imports keep these cost bases automatically."
      >
        <form onSubmit={handleBulkSubmit} className="flex flex-col gap-4">
          <div className="grid grid-cols-1 gap-3 rounded-lg border border-border bg-surface-raised p-4 sm:grid-cols-3">
            <div>
              <p className="text-xs text-muted-foreground">Wallet funded total</p>
              <p className="mt-1 text-base font-medium tabular-nums text-foreground">
                {wallet.walletAccountId !== null ? formatInr(wallet.fundedInr) : "Not linked"}
              </p>
            </div>
            <div>
              <p className="text-xs text-muted-foreground">Distributed across stocks</p>
              <p className="mt-1 text-base font-medium tabular-nums text-foreground">
                {formatInr(bulkSummary.assigned)}
              </p>
            </div>
            <div>
              <p className="text-xs text-muted-foreground">Remaining idle in wallet</p>
              <p
                className={cn(
                  "mt-1 text-base font-medium tabular-nums",
                  isNegativeMoney(bulkSummary.remaining) ? "text-warning" : "text-positive",
                )}
              >
                {wallet.walletAccountId !== null ? formatInr(bulkSummary.remaining) : "—"}
              </p>
            </div>
          </div>

          <div className="flex flex-wrap items-end gap-4">
            <label className="flex flex-col gap-1 text-xs font-medium text-secondary-foreground">
              Effective allocation date
              <input
                type="date"
                value={bulkDate}
                onChange={(e) => setBulkDate(e.target.value)}
                className="h-nav-row rounded-md border border-input bg-input-bg px-3 text-xs font-normal text-foreground"
              />
            </label>

            {wallet.walletAccountId !== null ? (
              <label className="inline-flex h-nav-row items-center gap-2 text-xs text-foreground">
                <input
                  type="checkbox"
                  checked={bulkUseWallet}
                  onChange={(e) => setBulkUseWallet(e.target.checked)}
                />
                Link to {wallet.walletAccountName}
              </label>
            ) : null}

            <label className="inline-flex h-nav-row items-center gap-2 text-xs text-foreground">
              <input
                type="checkbox"
                checked={replaceInitial}
                onChange={(e) => setReplaceInitial(e.target.checked)}
              />
              Replace previous initial allocations
            </label>
          </div>

          <datalist id="tt-sector-presets">
            {SECTOR_SUGGESTIONS.map((s) => (
              <option key={s} value={s} />
            ))}
          </datalist>

          <div className="max-h-scroll-md overflow-auto rounded-lg border border-border bg-card px-3 py-1 tt-rubberband-scroll">
            <DataTable ariaLabel="Bulk stock cost distribution table" tableClassName="text-xs">
              <DataTableHead>
                <tr>
                  <DataTableHeaderCell>Holding</DataTableHeaderCell>
                  <DataTableHeaderCell align="right">Market value</DataTableHeaderCell>
                  <DataTableHeaderCell>Invested cost (₹)</DataTableHeaderCell>
                  <DataTableHeaderCell>Sector</DataTableHeaderCell>
                  <DataTableHeaderCell>Cap tier</DataTableHeaderCell>
                </tr>
              </DataTableHead>
              <DataTableBody>
                {stockHoldingsForBulk.map((h) => {
                  const row = drafts[h.instrumentId] ?? {
                    amount: "",
                    sector: "",
                    marketCap: "",
                  };
                  return (
                    <DataTableRow key={h.instrumentId}>
                      <DataTableCell className="min-w-44 font-medium text-foreground">
                        {h.name}
                      </DataTableCell>
                      <DataTableCell align="right" numeric className="whitespace-nowrap text-muted-foreground">
                        {formatInr(h.valueInr)}
                      </DataTableCell>
                      <DataTableCell className="min-w-44">
                        <InrMoneyInput
                          size="sm"
                          ariaLabel={`Cost for ${h.name}`}
                          placeholder="0"
                          value={row.amount}
                          onChange={(next) =>
                            setDrafts((prev) => ({
                              ...prev,
                              [h.instrumentId]: { ...row, amount: next },
                            }))
                          }
                        />
                      </DataTableCell>
                      <DataTableCell className="min-w-36">
                        <input
                          type="text"
                          list="tt-sector-presets"
                          aria-label={`Sector for ${h.name}`}
                          value={row.sector}
                          placeholder="Select or type"
                          onChange={(e) =>
                            setDrafts((prev) => ({
                              ...prev,
                              [h.instrumentId]: { ...row, sector: e.target.value },
                            }))
                          }
                          className="h-8 w-full rounded-md border border-input bg-input-bg px-2 text-xs text-foreground"
                        />
                      </DataTableCell>
                      <DataTableCell className="min-w-32">
                        <select
                          aria-label={`Market cap for ${h.name}`}
                          value={row.marketCap}
                          onChange={(e) =>
                            setDrafts((prev) => ({
                              ...prev,
                              [h.instrumentId]: {
                                ...row,
                                marketCap: e.target.value as "" | MarketCapTier,
                              },
                            }))
                          }
                          className="h-8 w-full rounded-md border border-input bg-input-bg px-2 text-xs text-foreground"
                        >
                          {MARKET_CAP_OPTIONS.map((opt) => (
                            <option key={opt.value || "untagged"} value={opt.value}>
                              {opt.label}
                            </option>
                          ))}
                        </select>
                      </DataTableCell>
                    </DataTableRow>
                  );
                })}
              </DataTableBody>
            </DataTable>
          </div>

          {bulkError ? (
            <p role="alert" className="text-xs font-medium text-destructive">
              {bulkError}
            </p>
          ) : null}

          <div className="flex justify-end gap-2">
            <Button
              type="button"
              size="sm"
              variant="outline"
              onClick={() => setShowBulkDialog(false)}
            >
              Cancel
            </Button>
            <Button type="submit" size="sm" disabled={bulkMutation.isPending}>
              {bulkMutation.isPending ? "Saving..." : "Save allocations & tags"}
            </Button>
          </div>
        </form>
      </Dialog>
    </section>
  );
}
