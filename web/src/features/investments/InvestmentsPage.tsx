import { useMemo, useState, type FormEvent } from "react";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { Link } from "react-router";
import { Plus, Trash2 } from "lucide-react";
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
import { formatInr, isNegativeMoney, isValidMoneyString, sumMoneyStrings } from "@/lib/money";
import { cn } from "@/lib/utils";
import { Button } from "@/ui/button";
import { InrMoneyInput } from "@/ui/inr-money-input";
import { StatusBadge } from "@/ui/status-badge";

type HoldingTab = "mf" | "stock_in" | "bond" | "stock_us" | "other";

const TABS: Array<{ id: HoldingTab; label: string }> = [
  { id: "mf", label: "Mutual funds" },
  { id: "stock_in", label: "Stocks & ETFs" },
  { id: "bond", label: "Bonds" },
  { id: "stock_us", label: "US stocks" },
  { id: "other", label: "NPS / Other" },
];

const HOLDING_KIND_LABELS: Record<string, string> = {
  mf: "Mutual fund",
  stock_in: "Indian stock",
  etf: "ETF",
  stock_us: "US stock",
  bond: "Bond",
  other: "Other",
};

function formatHoldingKind(kind: string): string {
  return HOLDING_KIND_LABELS[kind] ?? kind;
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

function formatUnitValue(raw: string | null): string {
  if (!raw) {
    return "—";
  }
  return raw.replace(/(\.\d*?[1-9])0+$/, "$1").replace(/\.0+$/, "");
}

function formatPercent(value: number | null): string {
  if (value === null) {
    return "—";
  }
  const sign = value > 0 ? "+" : "";
  return `${sign}${value.toFixed(2)}%`;
}

export function InvestmentsPage() {
  const queryClient = useQueryClient();
  const [activeTab, setActiveTab] = useState<HoldingTab>("mf");
  const [selectedInstrumentId, setSelectedInstrumentId] = useState<number | null>(null);
  const [showAddSip, setShowAddSip] = useState(false);
  const [previewSource, setPreviewSource] = useState<ImportPreviewSource | null>(null);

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
  const tabHoldings = useMemo(
    () => holdings.filter((h) => matchesTab(h, activeTab)),
    [holdings, activeTab],
  );

  const effectiveSelectedId = useMemo(() => {
    if (selectedInstrumentId !== null && tabHoldings.some((h) => h.instrumentId === selectedInstrumentId)) {
      return selectedInstrumentId;
    }
    return tabHoldings[0]?.instrumentId ?? null;
  }, [selectedInstrumentId, tabHoldings]);

  const detailQuery = useQuery({
    queryKey: ["investments", "detail", effectiveSelectedId],
    queryFn: () => fetchInvestmentDetail(effectiveSelectedId!),
    enabled: effectiveSelectedId !== null,
  });

  const bankAccounts = useMemo(
    () => (accountsQuery.data ?? []).filter((a) => !a.archived && a.kind === "savings"),
    [accountsQuery.data],
  );

  const summary = useMemo(() => {
    const total = sumMoneyStrings(holdings.map((h) => h.valueInr));
    const mfRows = holdings.filter((h) => h.kind === "mf");
    const mfTotal = sumMoneyStrings(mfRows.map((h) => h.valueInr));
    const mfGainValues = mfRows
      .map((h) => h.unrealisedGainInr)
      .filter((v): v is string => v !== null);
    const mfGain = mfGainValues.length > 0 ? sumMoneyStrings(mfGainValues) : null;
    const stockTotal = sumMoneyStrings(
      holdings.filter((h) => h.kind === "stock_in" || h.kind === "etf").map((h) => h.valueInr),
    );
    const monthlySip = sumMoneyStrings(holdings.map((h) => h.monthlySipTotal));
    return { total, mfTotal, mfGain, stockTotal, monthlySip };
  }, [holdings]);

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
    onSuccess: () => {
      resetSipForm();
      setShowAddSip(false);
      invalidateInvestments();
    },
    onError: (err) => {
      setSipError(toDisplayErrorMessage(err, "Could not add SIP."));
    },
  });

  const toggleSipMutation = useMutation({
    mutationFn: ({ sipId, active }: { sipId: number; active: boolean }) => updateSip(sipId, { active }),
    onSuccess: () => invalidateInvestments(),
    onError: (err) => setSipError(toDisplayErrorMessage(err, "Could not update SIP.")),
  });

  const deleteSipMutation = useMutation({
    mutationFn: (sipId: number) => deleteSip(sipId),
    onSuccess: () => invalidateInvestments(),
    onError: (err) => setSipError(toDisplayErrorMessage(err, "Could not delete SIP.")),
  });

  function handleAddSip(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    setSipError(null);

    if (effectiveSelectedId === null) {
      return;
    }

    const pattern = sipPattern.trim();
    if (!pattern) {
      setSipError("Enter text from your bank statement to match (for example ICCL or fund name).");
      return;
    }

    const normalizedAmount = normalizeAmount(sipAmount);
    if (!normalizedAmount || normalizedAmount === "0.00") {
      setSipError("Enter a valid positive SIP amount (for example 5000.00).");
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

  return (
    <div className="tt-reveal flex flex-col gap-6">
      <header className="flex flex-col gap-4 sm:flex-row sm:items-start sm:justify-between">
        <div className="min-w-0 flex-1">
          <h1 className="text-title font-medium text-foreground">Investments</h1>
          <p className="mt-1 text-sm text-secondary-foreground">
            Track mutual fund, stock, bond, and NPS holdings from your imported statements. Open a mutual fund to link
            SIPs and view matching bank statement debits inside.
          </p>
        </div>
        <Button asChild variant="outline" size="sm" className="shrink-0 self-start">
          <Link to="/import">Import CAS / Holdings</Link>
        </Button>
      </header>

      <section className="grid grid-cols-1 gap-4 sm:grid-cols-2 lg:grid-cols-4" aria-label="Portfolio summary">
        <div className="tt-glass-card rounded-xl border border-border p-5">
          <p className="text-xs text-muted-foreground">Total holdings</p>
          <p className="mt-1 text-figure font-medium tabular-nums text-foreground">{formatInr(summary.total)}</p>
        </div>
        <div className="tt-glass-card rounded-xl border border-border p-5">
          <p className="text-xs text-muted-foreground">Mutual funds</p>
          <p className="mt-1 text-figure font-medium tabular-nums text-foreground">{formatInr(summary.mfTotal)}</p>
          {summary.mfGain !== null ? (
            <p
              className={cn(
                "mt-1 text-xs tabular-nums",
                isNegativeMoney(summary.mfGain) ? "text-destructive" : "text-positive",
              )}
            >
              Gain {formatInr(summary.mfGain)}
            </p>
          ) : null}
        </div>
        <div className="tt-glass-card rounded-xl border border-border p-5">
          <p className="text-xs text-muted-foreground">Stocks &amp; ETFs</p>
          <p className="mt-1 text-figure font-medium tabular-nums text-foreground">{formatInr(summary.stockTotal)}</p>
        </div>
        <div className="tt-glass-card rounded-xl border border-border p-5">
          <p className="text-xs text-muted-foreground">Active SIPs</p>
          <p className="mt-1 text-figure font-medium tabular-nums text-foreground">{formatInr(summary.monthlySip)}/mo</p>
        </div>
      </section>

      <div
        className="inline-flex w-fit flex-wrap gap-1 rounded-lg border border-border bg-surface-raised p-1"
        role="tablist"
        aria-label="Investment categories"
      >
        {TABS.map((tab) => {
          const count = holdings.filter((h) => matchesTab(h, tab.id)).length;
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
                "tt-transition-action rounded-md px-3 py-1 text-xs font-medium outline-none focus-visible:ring-2 focus-visible:ring-primary/30",
                isSelected
                  ? "bg-card text-foreground"
                  : "text-secondary-foreground hover:text-foreground",
              )}
            >
              {tab.label} ({count})
            </button>
          );
        })}
      </div>

      {investmentsQuery.isLoading ? (
        <p className="text-sm text-muted-foreground">Loading holdings...</p>
      ) : tabHoldings.length === 0 ? (
        <section className="tt-glass-card rounded-xl border border-border p-6 text-sm text-secondary-foreground">
          No holdings in this category yet. Import a CDSL CAS PDF (or INDmoney holdings file for US stocks) on{" "}
          <Link to="/import" className="font-medium text-primary underline">
            Import
          </Link>
          .
        </section>
      ) : (
        <div className="grid grid-cols-1 gap-6 lg:grid-cols-3">
          {/* Holdings list */}
          <aside className="flex flex-col gap-2" aria-label="Holdings list">
            {tabHoldings.map((item) => {
              const isSelected = item.instrumentId === effectiveSelectedId;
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
                    "flex flex-col gap-1 rounded-lg border p-3.5 text-left transition-colors",
                    isSelected
                      ? "border-primary bg-primary-soft"
                      : "border-border bg-card hover:bg-surface-raised",
                  )}
                >
                  <div className="flex items-start justify-between gap-2">
                    <span className="text-sm font-medium text-foreground">{item.name}</span>
                    <span className="shrink-0 text-sm font-medium tabular-nums text-foreground">
                      {formatInr(item.valueInr)}
                    </span>
                  </div>
                  <div className="flex flex-wrap items-center justify-between gap-2 text-xs text-muted-foreground">
                    <span>
                      {formatUnitValue(item.units)} units @ {item.price ? `₹${formatUnitValue(item.price)}` : "—"}
                    </span>
                    {item.unrealisedGainInr !== null ? (
                      <span
                        className={cn(
                          "tabular-nums",
                          isNegativeMoney(item.unrealisedGainInr) ? "text-destructive" : "text-positive",
                        )}
                      >
                        {formatInr(item.unrealisedGainInr)} ({formatPercent(item.unrealisedGainPercent)})
                      </span>
                    ) : item.valueChangeInr !== null ? (
                      <span
                        className={cn(
                          "tabular-nums",
                          isNegativeMoney(item.valueChangeInr) ? "text-destructive" : "text-positive",
                        )}
                      >
                        {formatInr(item.valueChangeInr)} vs prev
                      </span>
                    ) : null}
                  </div>
                  {item.activeSipCount > 0 ? (
                    <div className="pt-0.5">
                      <StatusBadge
                        tone="info"
                        label={`${item.activeSipCount} SIP · ${formatInr(item.monthlySipTotal)}/mo`}
                      />
                    </div>
                  ) : null}
                </button>
              );
            })}
          </aside>

          {/* Holding detail */}
          <section className="flex flex-col gap-5 rounded-lg border border-border bg-card p-5 lg:col-span-2">
            {detailQuery.isLoading || !detailQuery.data ? (
              <p className="text-sm text-muted-foreground">Loading holding details...</p>
            ) : (
              <>
                <div className="flex flex-wrap items-start justify-between gap-3 border-b border-border pb-4">
                  <div>
                    <div className="flex flex-wrap items-center gap-2">
                      <StatusBadge tone="neutral" label={formatHoldingKind(detailQuery.data.holding.kind)} />
                      {detailQuery.data.holding.isin ? (
                        <span className="font-mono text-xs text-muted-foreground">
                          {detailQuery.data.holding.isin}
                        </span>
                      ) : null}
                    </div>
                    <h2 className="mt-2 text-base font-medium text-foreground">{detailQuery.data.holding.name}</h2>
                    <p className="mt-0.5 text-xs text-muted-foreground">
                      {detailQuery.data.holding.accountName} · As of {formatDateOnly(detailQuery.data.holding.asOf)}
                    </p>
                  </div>
                  <div className="text-right">
                    <p className="text-xs text-muted-foreground">Current value</p>
                    <p className="text-figure font-medium tabular-nums text-foreground">
                      {formatInr(detailQuery.data.holding.valueInr)}
                    </p>
                    {detailQuery.data.holding.unrealisedGainInr !== null ? (
                      <p
                        className={cn(
                          "text-xs tabular-nums",
                          isNegativeMoney(detailQuery.data.holding.unrealisedGainInr)
                            ? "text-destructive"
                            : "text-positive",
                        )}
                      >
                        {formatInr(detailQuery.data.holding.unrealisedGainInr)} (
                        {formatPercent(detailQuery.data.holding.unrealisedGainPercent)})
                      </p>
                    ) : null}
                  </div>
                </div>

                {/* Key metrics */}
                <div className="grid grid-cols-2 gap-3 sm:grid-cols-4">
                  <div className="rounded-md border border-border bg-background p-3">
                    <p className="text-xs text-muted-foreground">Units</p>
                    <p className="mt-0.5 text-sm font-medium tabular-nums text-foreground">
                      {formatUnitValue(detailQuery.data.holding.units)}
                    </p>
                  </div>
                  <div className="rounded-md border border-border bg-background p-3">
                    <p className="text-xs text-muted-foreground">
                      {detailQuery.data.holding.kind === "mf" ? "NAV" : "Price"}
                    </p>
                    <p className="mt-0.5 text-sm font-medium tabular-nums text-foreground">
                      {detailQuery.data.holding.price ? `₹${formatUnitValue(detailQuery.data.holding.price)}` : "—"}
                    </p>
                  </div>
                  <div className="rounded-md border border-border bg-background p-3">
                    <p className="text-xs text-muted-foreground">Invested cost</p>
                    <p className="mt-0.5 text-sm font-medium tabular-nums text-foreground">
                      {detailQuery.data.holding.costInr ? formatInr(detailQuery.data.holding.costInr) : "Not in CAS"}
                    </p>
                  </div>
                  <div className="rounded-md border border-border bg-background p-3">
                    <p className="text-xs text-muted-foreground">Change vs prev</p>
                    <p
                      className={cn(
                        "mt-0.5 text-sm font-medium tabular-nums",
                        detailQuery.data.holding.valueChangeInr === null
                          ? "text-muted-foreground"
                          : isNegativeMoney(detailQuery.data.holding.valueChangeInr)
                            ? "text-destructive"
                            : "text-positive",
                      )}
                    >
                      {detailQuery.data.holding.valueChangeInr !== null
                        ? formatInr(detailQuery.data.holding.valueChangeInr)
                        : "—"}
                    </p>
                  </div>
                </div>

                {/* SIPs & matched bank lines (only for Mutual Funds & ETFs) */}
                {isSipEligible(detailQuery.data.holding) ? (
                  <div className="flex flex-col gap-4 border-t border-border pt-4">
                    <div className="flex flex-wrap items-center justify-between gap-2">
                      <div>
                        <h3 className="text-sm font-medium text-foreground">SIPs &amp; linked statement lines</h3>
                        <p className="text-xs text-muted-foreground">
                          Connect your recurring bank debits to this mutual fund using a text match and amount.
                        </p>
                      </div>
                      <Button
                        type="button"
                        size="sm"
                        variant={showAddSip ? "outline" : "default"}
                        onClick={() => {
                          setShowAddSip((prev) => !prev);
                          setSipError(null);
                        }}
                      >
                        <Plus className="size-icon-sm" aria-hidden="true" />
                        {showAddSip ? "Close form" : "Add SIP"}
                      </Button>
                    </div>

                    {showAddSip ? (
                      <form
                        onSubmit={handleAddSip}
                        className="flex flex-col gap-3 rounded-md border border-border bg-surface-raised p-4"
                      >
                        <div className="grid grid-cols-1 gap-3 sm:grid-cols-2">
                          <label className="flex flex-col gap-1 text-xs font-medium text-foreground">
                            Statement text to match
                            <input
                              type="text"
                              value={sipPattern}
                              onChange={(e) => setSipPattern(e.target.value)}
                              placeholder="e.g. ICCL, BSE StAR, or fund name"
                              className="h-nav-row rounded-md border border-input bg-background px-3 text-xs font-normal text-foreground"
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
                              className="h-nav-row rounded-md border border-input bg-background px-2 text-xs font-normal text-foreground"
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
                              placeholder="e.g. 5"
                              className="h-nav-row rounded-md border border-input bg-background px-3 text-xs font-normal text-foreground"
                            />
                          </label>
                          <label className="flex flex-col gap-1 text-xs font-medium text-foreground">
                            Bank account (optional)
                            <select
                              value={sipSourceAccountId}
                              onChange={(e) => setSipSourceAccountId(e.target.value)}
                              className="h-nav-row rounded-md border border-input bg-background px-2 text-xs font-normal text-foreground"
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
                              className="h-nav-row rounded-md border border-input bg-background px-3 text-xs font-normal text-foreground"
                            />
                          </label>
                        </div>

                        <label className="flex items-center gap-2 text-xs text-foreground">
                          <input
                            type="checkbox"
                            checked={sipMatchExact}
                            onChange={(e) => setSipMatchExact(e.target.checked)}
                          />
                          Match exact amount (recommended when multiple SIPs share the same ICCL/BSE text)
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
                    ) : null}

                    {detailQuery.data.sips.length === 0 ? (
                      <p className="text-xs text-muted-foreground">No SIPs added for this mutual fund yet.</p>
                    ) : (
                      <div className="flex flex-col gap-2">
                        {detailQuery.data.sips.map((sip: Sip) => (
                          <div
                            key={sip.id}
                            className="flex flex-wrap items-center justify-between gap-2 rounded-md border border-border bg-background px-3 py-2 text-xs"
                          >
                            <div className="flex flex-wrap items-center gap-2">
                              <StatusBadge
                                tone={sip.active ? "ok" : "neutral"}
                                label={sip.active ? "Active" : "Paused"}
                              />
                              <span className="font-medium tabular-nums text-foreground">
                                {formatInr(sip.amount)} · {sip.frequency}
                              </span>
                              {sip.debitDay ? (
                                <span className="text-muted-foreground">Day {sip.debitDay}</span>
                              ) : null}
                              <span className="text-muted-foreground">
                                Match: <code className="font-mono text-foreground">{sip.labelPattern}</code>
                                {sip.matchExactAmount ? " (exact amount)" : ""}
                              </span>
                              {sip.sourceAccountName ? (
                                <span className="text-muted-foreground">from {sip.sourceAccountName}</span>
                              ) : null}
                              <span className="text-muted-foreground">
                                ({sip.matchedLinesCount} line{sip.matchedLinesCount === 1 ? "" : "s"})
                              </span>
                            </div>
                            <div className="flex items-center gap-2">
                              <Button
                                type="button"
                                size="sm"
                                variant="outline"
                                onClick={() => toggleSipMutation.mutate({ sipId: sip.id, active: !sip.active })}
                              >
                                {sip.active ? "Pause" : "Resume"}
                              </Button>
                              <Button
                                type="button"
                                size="sm"
                                variant="outline"
                                aria-label={`Delete SIP ${sip.labelPattern}`}
                                onClick={() => deleteSipMutation.mutate(sip.id)}
                              >
                                <Trash2 className="size-icon-sm text-destructive" aria-hidden="true" />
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
                          No matching bank debit lines found yet. Check the statement text pattern or import bank
                          statements.
                        </p>
                      ) : (
                        <div className="overflow-x-auto rounded-md border border-border">
                          <table className="w-full border-collapse text-left text-xs">
                            <thead>
                              <tr className="border-b border-border bg-surface-raised text-muted-foreground">
                                <th className="px-3 py-2 font-medium">Date</th>
                                <th className="px-3 py-2 font-medium">Account</th>
                                <th className="px-3 py-2 font-medium">Description</th>
                                <th className="px-3 py-2 font-medium">Label</th>
                                <th className="px-3 py-2 text-right font-medium">Amount</th>
                              </tr>
                            </thead>
                            <tbody>
                              {detailQuery.data.matchedSipLines.map((line) => (
                                <tr
                                  key={`${line.sipId}-${line.statementLineId}`}
                                  className="border-b border-border last:border-b-0"
                                >
                                  <td className="px-3 py-2 tabular-nums text-foreground">
                                    {formatDateOnly(line.postingDate)}
                                  </td>
                                  <td className="px-3 py-2 text-secondary-foreground">{line.accountName}</td>
                                  <td className="px-3 py-2 text-foreground">
                                    <div className="flex items-center gap-1.5">
                                      <span>{line.description}</span>
                                      <LineSourceInfo
                                        sourceDocumentId={line.sourceDocumentId}
                                        sourceFilename={line.sourceFilename}
                                        onOpenPreview={() =>
                                          setPreviewSource({
                                            documentId: line.sourceDocumentId,
                                            filename: line.sourceFilename ?? `Document #${line.sourceDocumentId}`,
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
                                  </td>
                                  <td className="px-3 py-2">
                                    <StatusBadge
                                      tone={line.effectiveEntryKind === "investment" ? "ok" : "warn"}
                                      label={line.effectiveEntryKind}
                                    />
                                  </td>
                                  <td className="px-3 py-2 text-right tabular-nums text-foreground">
                                    {formatInr(line.amount)}
                                  </td>
                                </tr>
                              ))}
                            </tbody>
                          </table>
                        </div>
                      )}
                    </div>
                  </div>
                ) : (
                  <p className="border-t border-border pt-4 text-xs text-muted-foreground">
                    Statement holding snapshot only (units, price, and market value from your imported CAS/holdings).
                  </p>
                )}

                {/* Snapshot history table */}
                <div className="border-t border-border pt-4">
                  <h3 className="mb-2 text-sm font-medium text-foreground">
                    Snapshot history ({detailQuery.data.snapshots.length})
                  </h3>
                  <div className="overflow-x-auto rounded-md border border-border">
                    <table className="w-full border-collapse text-left text-xs">
                      <thead>
                        <tr className="border-b border-border bg-surface-raised text-muted-foreground">
                          <th className="px-3 py-2 font-medium">As of</th>
                          <th className="px-3 py-2 text-right font-medium">Units</th>
                          <th className="px-3 py-2 text-right font-medium">
                            {detailQuery.data.holding.kind === "mf" ? "NAV" : "Price"}
                          </th>
                          <th className="px-3 py-2 text-right font-medium">Cost</th>
                          <th className="px-3 py-2 text-right font-medium">Value</th>
                          <th className="px-3 py-2 font-medium">Source</th>
                        </tr>
                      </thead>
                      <tbody>
                        {detailQuery.data.snapshots.map((snap) => (
                          <tr key={snap.id} className="border-b border-border last:border-b-0">
                            <td className="px-3 py-2 tabular-nums text-foreground">{formatDateOnly(snap.asOf)}</td>
                            <td className="px-3 py-2 text-right tabular-nums text-foreground">
                              {formatUnitValue(snap.units)}
                            </td>
                            <td className="px-3 py-2 text-right tabular-nums text-foreground">
                              {snap.price ? `₹${formatUnitValue(snap.price)}` : "—"}
                            </td>
                            <td className="px-3 py-2 text-right tabular-nums text-muted-foreground">
                              {snap.costInr ? formatInr(snap.costInr) : "—"}
                            </td>
                            <td className="px-3 py-2 text-right font-medium tabular-nums text-foreground">
                              {formatInr(snap.valueInr)}
                            </td>
                            <td className="px-3 py-2">
                              <StatusBadge tone={snap.origin === "statement" ? "ok" : "neutral"} label={snap.origin} />
                            </td>
                          </tr>
                        ))}
                      </tbody>
                    </table>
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
