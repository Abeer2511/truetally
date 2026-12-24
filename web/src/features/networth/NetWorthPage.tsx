import { useMemo, useState } from "react";
import { useQuery } from "@tanstack/react-query";
import { Link } from "react-router";
import {
  fetchNetWorth,
  type NetWorthAccountRow,
  type ValuationSnapshot,
} from "@/api/client";
import { formatDateOnly } from "@/lib/dates";
import { toDisplayErrorMessage } from "@/lib/errors";
import {
  absMoneyString,
  formatInr,
  formatMoney,
  isNegativeMoney,
  isZeroMoney,
} from "@/lib/money";
import { cn } from "@/lib/utils";
import { Button } from "@/ui/button";
import { MoneyFigure } from "@/ui/money-figure";
import { StatusBadge, type StatusTone } from "@/ui/status-badge";
import { VaultCard } from "@/ui/vault-card";

const STALE_THRESHOLD_DAYS = 45;

const ACCOUNT_KIND_LABELS: Record<string, string> = {
  savings: "Savings",
  credit_card: "Credit card",
  cash: "Cash",
  epf: "EPF",
  ppf: "PPF",
  fd: "Fixed deposit",
  rd: "Recurring deposit",
  investment: "Investment",
  us_broker: "US broker",
  loan: "Loan",
  money_lent: "Money lent",
  clearing: "Clearing",
};

const INSTRUMENT_KIND_LABELS: Record<string, string> = {
  mf: "Mutual fund",
  stock_in: "Indian stock",
  etf: "ETF",
  stock_us: "US stock",
  bond: "Bond",
  other: "Other",
};

function formatAccountKind(kind: string): string {
  return ACCOUNT_KIND_LABELS[kind] ?? kind;
}

function formatInstrumentKind(kind: string | null): string {
  if (!kind) {
    return "Account total";
  }
  return INSTRUMENT_KIND_LABELS[kind] ?? kind;
}

function formatSourceLabel(source: string): string {
  switch (source) {
    case "statement":
      return "Statement";
    case "manual":
      return "Manual";
    case "estimate":
      return "Estimate";
    case "ledger":
      return "Ledger";
    default:
      return source;
  }
}

function sourceTone(source: string): StatusTone {
  switch (source) {
    case "statement":
      return "ok";
    case "ledger":
      return "info";
    case "manual":
    case "estimate":
      return "warn";
    default:
      return "neutral";
  }
}

function formatAge(ageDays: number | null): string {
  if (ageDays === null) {
    return "—";
  }
  if (ageDays === 0) {
    return "Today";
  }
  if (ageDays === 1) {
    return "1d ago";
  }
  return `${ageDays}d ago`;
}

function formatNativeSnapshotValue(value: string, currency: string): string {
  const negative = value.startsWith("-");
  const unsigned = negative ? value.slice(1) : value;
  const [intPart, fracRaw = ""] = unsigned.split(".");
  const fracPart = fracRaw.slice(0, 2).padEnd(2, "0");
  return formatMoney(`${negative ? "-" : ""}${intPart}.${fracPart}`, currency);
}

function formatUnitValue(raw: string | null): string {
  if (!raw) {
    return "—";
  }
  return raw.replace(/(\.\d*?[1-9])0+$/, "$1").replace(/\.0+$/, "");
}

function formatGain(amount: string | null): string {
  if (amount === null) {
    return "—";
  }
  if (isZeroMoney(amount)) {
    return formatInr("0.00");
  }
  return isNegativeMoney(amount) ? formatInr(amount) : `+${formatInr(amount)}`;
}

function gainClass(amount: string | null): string {
  if (amount === null || isZeroMoney(amount)) {
    return "text-secondary-foreground";
  }
  return isNegativeMoney(amount) ? "text-destructive" : "text-positive";
}

function isLiabilityRow(row: NetWorthAccountRow): boolean {
  return isNegativeMoney(row.valueInr);
}

export function NetWorthPage() {
  const [asOfInput, setAsOfInput] = useState("");
  const [appliedAsOf, setAppliedAsOf] = useState<string | undefined>(undefined);

  const netWorthQuery = useQuery({
    queryKey: ["net-worth", appliedAsOf ?? "today"],
    queryFn: () => fetchNetWorth(appliedAsOf),
  });

  const summary = netWorthQuery.data;

  const accountNameById = useMemo(() => {
    const map = new Map<number, string>();
    for (const row of summary?.accounts ?? []) {
      map.set(row.accountId, row.accountName);
    }
    return map;
  }, [summary]);

  const { assetRows, liabilityRows } = useMemo(() => {
    const assets: NetWorthAccountRow[] = [];
    const liabilities: NetWorthAccountRow[] = [];
    for (const row of summary?.accounts ?? []) {
      if (isLiabilityRow(row)) {
        liabilities.push(row);
      } else {
        assets.push(row);
      }
    }
    return { assetRows: assets, liabilityRows: liabilities };
  }, [summary]);

  const staleCount = useMemo(() => {
    if (!summary) {
      return 0;
    }
    return summary.accounts.filter(
      (row) => row.ageDays !== null && row.ageDays > STALE_THRESHOLD_DAYS,
    ).length;
  }, [summary]);

  function applyAsOf() {
    const trimmed = asOfInput.trim();
    setAppliedAsOf(trimmed || undefined);
  }

  function resetAsOf() {
    setAsOfInput("");
    setAppliedAsOf(undefined);
  }

  function renderAccountTable(title: string, rows: NetWorthAccountRow[], isLiabilitySection: boolean) {
    return (
      <section className="rounded-xl border border-border bg-card">
        <div className="flex flex-wrap items-center justify-between gap-2 border-b border-border px-4 py-3">
          <h2 className="text-sm font-medium text-foreground">{title}</h2>
          <span className="text-xs text-muted-foreground">
            {rows.length} {rows.length === 1 ? "account" : "accounts"}
          </span>
        </div>

        {rows.length === 0 ? (
          <p className="px-4 py-6 text-sm text-muted-foreground">
            {isLiabilitySection ? "No liabilities recorded as of this date." : "No assets recorded as of this date."}
          </p>
        ) : (
          <div className="overflow-x-auto">
            <table className="w-full border-collapse text-left text-sm">
              <thead>
                <tr className="border-b border-border text-xs font-medium text-muted-foreground">
                  <th className="px-4 py-2">Account</th>
                  <th className="px-4 py-2">Type</th>
                  <th className="px-4 py-2">Source</th>
                  <th className="px-4 py-2">As of</th>
                  <th className="px-4 py-2 text-right">Age</th>
                  <th className="px-4 py-2 text-right">Cost basis</th>
                  <th className="px-4 py-2 text-right">Unrealised gain</th>
                  <th className="px-4 py-2 text-right">{isLiabilitySection ? "Owed" : "Value"}</th>
                </tr>
              </thead>
              <tbody>
                {rows.map((row) => {
                  const isStale = row.ageDays !== null && row.ageDays > STALE_THRESHOLD_DAYS;
                  const displayValue = isLiabilitySection
                    ? formatInr(absMoneyString(row.valueInr))
                    : formatInr(row.valueInr);

                  return (
                    <tr
                      key={row.accountId}
                      className="h-table-row border-b border-border last:border-b-0"
                    >
                      <td className="px-4 py-2 font-medium text-foreground">{row.accountName}</td>
                      <td className="px-4 py-2 text-secondary-foreground">{formatAccountKind(row.accountKind)}</td>
                      <td className="px-4 py-2">
                        <StatusBadge
                          tone={sourceTone(row.source)}
                          label={formatSourceLabel(row.source)}
                        />
                      </td>
                      <td className="px-4 py-2 tabular-nums text-secondary-foreground">
                        {row.asOf ? formatDateOnly(row.asOf) : "—"}
                      </td>
                      <td className="px-4 py-2 text-right tabular-nums">
                        {isStale ? (
                          <StatusBadge tone="warn" label={formatAge(row.ageDays)} />
                        ) : (
                          <span className="text-secondary-foreground">{formatAge(row.ageDays)}</span>
                        )}
                      </td>
                      <td className="px-4 py-2 text-right tabular-nums text-secondary-foreground">
                        {row.costInr ? formatInr(row.costInr) : "—"}
                      </td>
                      <td className={`px-4 py-2 text-right tabular-nums ${gainClass(row.unrealisedGainInr)}`}>
                        {formatGain(row.unrealisedGainInr)}
                      </td>
                      <td className="px-4 py-2 text-right font-medium tabular-nums text-foreground">
                        {displayValue}
                      </td>
                    </tr>
                  );
                })}
              </tbody>
            </table>
          </div>
        )}
      </section>
    );
  }

  function renderSnapshotsTable(snapshots: ValuationSnapshot[]) {
    return (
      <section className="rounded-xl border border-border bg-card">
        <div className="flex flex-wrap items-center justify-between gap-2 border-b border-border px-4 py-3">
          <div>
            <h2 className="text-sm font-medium text-foreground">Latest valuation snapshots</h2>
            <p className="text-xs text-muted-foreground">
              Statements override manual entries and estimates on the same date.
            </p>
          </div>
          <Link
            to="/investments"
            className="text-xs font-medium text-primary hover:underline"
          >
            Manage SIPs &amp; mutual funds
          </Link>
        </div>

        {snapshots.length === 0 ? (
          <p className="px-4 py-6 text-sm text-muted-foreground">
            No valuation snapshots recorded yet. Import a CDSL CAS or INDmoney holdings file, or add a manual valuation on the Accounts page.
          </p>
        ) : (
          <div className="overflow-x-auto">
            <table className="w-full border-collapse text-left text-sm">
              <thead>
                <tr className="border-b border-border text-xs font-medium text-muted-foreground">
                  <th className="px-4 py-2">Holding</th>
                  <th className="px-4 py-2">Account</th>
                  <th className="px-4 py-2">Source</th>
                  <th className="px-4 py-2">As of</th>
                  <th className="px-4 py-2 text-right">Units</th>
                  <th className="px-4 py-2 text-right">Native value</th>
                  <th className="px-4 py-2 text-right">Cost (INR)</th>
                  <th className="px-4 py-2 text-right">Unrealised gain</th>
                  <th className="px-4 py-2 text-right">Value (INR)</th>
                </tr>
              </thead>
              <tbody>
                {snapshots.map((snapshot) => {
                  const accountName = accountNameById.get(snapshot.accountId) ?? `Account #${snapshot.accountId}`;
                  const title = snapshot.instrumentName ?? accountName;
                  const metaParts: string[] = [formatInstrumentKind(snapshot.instrumentKind)];
                  if (snapshot.symbol) {
                    metaParts.push(snapshot.symbol);
                  }
                  if (snapshot.isin) {
                    metaParts.push(snapshot.isin);
                  }
                  const isStale = snapshot.ageDays > STALE_THRESHOLD_DAYS;

                  return (
                    <tr
                      key={snapshot.id}
                      className="h-table-row border-b border-border last:border-b-0"
                    >
                      <td className="px-4 py-2">
                        <div className="font-medium text-foreground">{title}</div>
                        <div className="text-xs text-muted-foreground">{metaParts.join(" · ")}</div>
                      </td>
                      <td className="px-4 py-2 text-secondary-foreground">{accountName}</td>
                      <td className="px-4 py-2">
                        <StatusBadge
                          tone={sourceTone(snapshot.origin)}
                          label={formatSourceLabel(snapshot.origin)}
                        />
                      </td>
                      <td className="px-4 py-2 tabular-nums">
                        <div className="text-secondary-foreground">{formatDateOnly(snapshot.asOf)}</div>
                        <div className={`text-xs ${isStale ? "text-warning" : "text-muted-foreground"}`}>
                          {formatAge(snapshot.ageDays)}
                        </div>
                      </td>
                      <td className="px-4 py-2 text-right tabular-nums text-secondary-foreground">
                        {formatUnitValue(snapshot.units)}
                      </td>
                      <td className="px-4 py-2 text-right tabular-nums text-secondary-foreground">
                        {snapshot.currency === "INR"
                          ? "—"
                          : formatNativeSnapshotValue(snapshot.value, snapshot.currency)}
                      </td>
                      <td className="px-4 py-2 text-right tabular-nums text-secondary-foreground">
                        {snapshot.costInr ? formatInr(snapshot.costInr) : "—"}
                      </td>
                      <td className={`px-4 py-2 text-right tabular-nums ${gainClass(snapshot.unrealisedGainInr)}`}>
                        {formatGain(snapshot.unrealisedGainInr)}
                      </td>
                      <td className="px-4 py-2 text-right font-medium tabular-nums text-foreground">
                        {formatInr(snapshot.valueInr)}
                      </td>
                    </tr>
                  );
                })}
              </tbody>
            </table>
          </div>
        )}
      </section>
    );
  }

  return (
    <div className="tt-reveal flex flex-col gap-6">
      <div className="flex flex-wrap items-end justify-between gap-4">
        <div>
          <h1 className="text-title font-medium text-foreground">Net worth</h1>
          <p className="mt-1 text-sm text-secondary-foreground">
            Consolidated assets and liabilities from ledger balances and latest dated valuation snapshots.
          </p>
        </div>

        <form
          className="flex flex-wrap items-end gap-2"
          onSubmit={(event) => {
            event.preventDefault();
            applyAsOf();
          }}
        >
          <label className="flex flex-col gap-1 text-xs font-medium text-secondary-foreground">
            <span>As of date</span>
            <input
              type="date"
              value={asOfInput}
              onChange={(event) => setAsOfInput(event.target.value)}
              className="h-nav-row rounded-md border border-border bg-input-bg px-3 text-sm text-foreground"
            />
          </label>
          <Button type="submit" variant="outline" size="sm">
            Apply
          </Button>
          {appliedAsOf ? (
            <Button type="button" variant="ghost" size="sm" onClick={resetAsOf}>
              Today
            </Button>
          ) : null}
        </form>
      </div>

      {netWorthQuery.isLoading ? (
        <section className="rounded-xl border border-border bg-card p-6 text-sm text-muted-foreground">
          Loading net worth...
        </section>
      ) : netWorthQuery.isError ? (
        <section className="rounded-xl border border-destructive bg-destructive-soft p-4 text-sm text-destructive" role="alert">
          {toDisplayErrorMessage(netWorthQuery.error, "Could not load net worth.")}
        </section>
      ) : summary ? (
        <>
          <div className="grid grid-cols-1 gap-4 lg:grid-cols-12">
            <VaultCard
              ariaLabel="Net worth summary"
              serial={`TT · NW · ${summary.asOf.split("-").join(" · ")}`}
              className="min-w-0 lg:col-span-7"
            >
              <p className="text-sm font-medium text-vault-muted">Net worth</p>
              <MoneyFigure
                size="vault"
                value={formatInr(summary.netWorthInr)}
                className={cn(
                  "mt-3",
                  isNegativeMoney(summary.netWorthInr) ? "text-vault-deficit" : "text-vault-foreground",
                )}
              />
              <p className="mt-3 text-xs text-vault-muted tabular-nums">
                As of {formatDateOnly(summary.asOf)}
              </p>
            </VaultCard>

            <div className="tt-paper flex min-w-0 flex-col divide-y divide-rule rounded-xl border border-border lg:col-span-5">
              <div className="flex flex-1 items-center justify-between gap-4 p-5">
                <div className="min-w-0">
                  <p className="flex items-center gap-2 text-xs font-medium text-secondary-foreground">
                    <span aria-hidden="true" className="size-2 shrink-0 rounded-full bg-positive" />
                    Total assets
                  </p>
                  <p className="mt-1 text-xs text-muted-foreground">
                    {assetRows.length} {assetRows.length === 1 ? "account" : "accounts"}
                  </p>
                </div>
                <MoneyFigure
                  size="figure"
                  value={formatInr(summary.totalAssetsInr)}
                  className="shrink-0 text-right text-foreground"
                />
              </div>

              <div className="flex flex-1 items-center justify-between gap-4 p-5">
                <div className="min-w-0">
                  <p className="flex items-center gap-2 text-xs font-medium text-secondary-foreground">
                    <span aria-hidden="true" className="size-2 shrink-0 rounded-full bg-destructive" />
                    Total liabilities
                  </p>
                  <p className="mt-1 text-xs text-muted-foreground">
                    {liabilityRows.length} {liabilityRows.length === 1 ? "account" : "accounts"}
                  </p>
                </div>
                <MoneyFigure
                  size="figure"
                  value={formatInr(summary.totalLiabilitiesInr)}
                  className="shrink-0 text-right text-foreground"
                />
              </div>

              <div className="flex flex-1 items-center justify-between gap-4 p-5">
                <div className="min-w-0">
                  <p className="flex items-center gap-2 text-xs font-medium text-secondary-foreground">
                    <span aria-hidden="true" className="size-2 shrink-0 rounded-full bg-chart-savings" />
                    Unrealised gain
                  </p>
                  <p className="mt-1 text-xs text-muted-foreground">
                    Cost basis {formatInr(summary.totalCostInr)} · Not counted as income
                  </p>
                </div>
                <MoneyFigure
                  size="figure"
                  value={formatGain(summary.unrealisedGainInr)}
                  className={cn("shrink-0 text-right", gainClass(summary.unrealisedGainInr))}
                />
              </div>
            </div>
          </div>

          <div className="tt-paper flex flex-wrap items-center justify-between gap-3 rounded-xl border border-border px-4 py-3 text-sm">
            <div className="flex flex-wrap items-center gap-4 text-secondary-foreground">
              <span>
                Deposits: <strong className="font-medium text-foreground">{summary.fixedDepositsCount}</strong>
              </span>
              <span>
                Insurance policies: <strong className="font-medium text-foreground">{summary.insurancePoliciesCount}</strong>
              </span>
              <span>
                Loan records: <strong className="font-medium text-foreground">{summary.loansCount}</strong>
              </span>
              {staleCount > 0 ? (
                <StatusBadge
                  tone="warn"
                  label={`${staleCount} older than ${STALE_THRESHOLD_DAYS}d`}
                />
              ) : null}
            </div>
            <div className="flex items-center gap-3 text-xs font-medium">
              <Link to="/accounts" className="text-primary hover:underline">
                Accounts &amp; manual valuations
              </Link>
              <Link to="/import" className="text-primary hover:underline">
                Import statements
              </Link>
            </div>
          </div>

          {summary.accounts.length === 0 ? (
            <section className="rounded-xl border border-border bg-card p-6 text-sm text-secondary-foreground">
              No active accounts yet. Create your bank, card, deposit, or investment accounts on the{" "}
              <Link to="/accounts" className="font-medium text-primary hover:underline">
                Accounts
              </Link>{" "}
              page to start tracking net worth.
            </section>
          ) : (
            <>
              {renderAccountTable("Assets", assetRows, false)}
              {renderAccountTable("Liabilities", liabilityRows, true)}
              {renderSnapshotsTable(summary.snapshots)}
            </>
          )}
        </>
      ) : null}
    </div>
  );
}
