import { useEffect, useMemo, useState } from "react";
import { useMutation, useQueryClient } from "@tanstack/react-query";
import { Link2, X } from "lucide-react";
import { AnimatePresence, motion, useReducedMotion } from "motion/react";
import {
  createTransferLink,
  type Account,
  type LineItem,
  type TransferKind,
} from "@/api/client";
import { normalizeQueryMoney } from "@/app/LedgerFilterContext";
import { formatDateOnly } from "@/lib/dates";
import { toDisplayErrorMessage } from "@/lib/errors";
import { formatInr, formatPaise, parsePaise, sumMoneyStrings } from "@/lib/money";
import { Button } from "@/ui/button";
import { InrMoneyInput } from "@/ui/inr-money-input";
import { TT_DURATION_DISCLOSURE_S, TT_EASE } from "@/ui/motion-tokens";

const LINK_KIND_OPTIONS: Array<{ value: TransferKind; label: string }> = [
  { value: "own_account", label: "Own account" },
  { value: "card_payment", label: "Card payment" },
  { value: "investment", label: "Investment" },
  { value: "lrs", label: "LRS" },
  { value: "loan_given", label: "Loan given" },
  { value: "loan_repaid", label: "Loan repaid" },
];

function lineKeyId(line: LineItem): string {
  return `${line.accountId}:${line.lineKey}`;
}

export function TransferPairingTray({
  stagedLines,
  accounts,
  onRemoveLine,
  onClear,
  onSuccess,
  onError,
}: {
  stagedLines: LineItem[];
  accounts: Account[];
  onRemoveLine: (accountId: number, lineKey: string) => void;
  onClear: () => void;
  onSuccess: (message: string) => void;
  onError: (message: string) => void;
}) {
  const reducedMotion = useReducedMotion();
  const queryClient = useQueryClient();

  const accountById = useMemo(() => {
    const map = new Map<number, Account>();
    for (const acc of accounts) {
      map.set(acc.id, acc);
    }
    return map;
  }, [accounts]);

  const moneyLentIds = useMemo(
    () => new Set(accounts.filter((a) => a.kind === "money_lent").map((a) => a.id)),
    [accounts],
  );

  const debits = useMemo(() => stagedLines.filter((l) => l.direction === "D"), [stagedLines]);
  const credits = useMemo(() => stagedLines.filter((l) => l.direction === "C"), [stagedLines]);

  const suggestedKind = useMemo<TransferKind>(() => {
    const hasLentSplit = debits.some((d) =>
      d.splits.some(
        (s) => s.accountId !== null && s.accountId !== undefined && moneyLentIds.has(s.accountId),
      ),
    );
    if (hasLentSplit || debits.length > 1 || credits.length > 1) {
      return "loan_given";
    }
    const involvesCard = stagedLines.some(
      (l) => accountById.get(l.accountId)?.kind === "credit_card",
    );
    if (involvesCard) {
      return "card_payment";
    }
    return "own_account";
  }, [debits, credits.length, moneyLentIds, stagedLines, accountById]);

  const [kind, setKind] = useState<TransferKind>(suggestedKind);
  const [kindTouched, setKindTouched] = useState(false);
  const [matchedOverrides, setMatchedOverrides] = useState<Record<string, string>>({});

  useEffect(() => {
    if (!kindTouched) {
      setKind(suggestedKind);
    }
  }, [suggestedKind, kindTouched]);

  useEffect(() => {
    if (stagedLines.length === 0) {
      setKindTouched(false);
      setMatchedOverrides({});
    }
  }, [stagedLines.length]);

  const isOneToManyCredits = debits.length === 1 && credits.length >= 1;
  const isManyDebitsToOne = debits.length > 1 && credits.length === 1;
  const canFormPairs =
    debits.length >= 1 && credits.length >= 1 && (debits.length === 1 || credits.length === 1);

  const pairDrafts = useMemo(() => {
    if (!canFormPairs) {
      return [];
    }

    const isLoan = kind === "loan_given" || kind === "loan_repaid";
    if (isOneToManyCredits) {
      const from = debits[0];
      return credits.map((to) => {
        const pairKey = `${lineKeyId(from)}->${lineKeyId(to)}`;
        const needsAmount = isLoan || credits.length > 1 || from.amount !== to.amount;
        const defaultAmount = needsAmount
          ? parsePaise(to.amount) <= parsePaise(from.amount)
            ? to.amount
            : from.amount
          : "";
        return {
          pairKey,
          from,
          to,
          defaultAmount,
          value: matchedOverrides[pairKey] ?? defaultAmount,
        };
      });
    }

    const to = credits[0];
    return debits.map((from) => {
      const pairKey = `${lineKeyId(from)}->${lineKeyId(to)}`;
      const lentPaise = from.splits.reduce(
        (sum, s) =>
          s.accountId !== null && s.accountId !== undefined && moneyLentIds.has(s.accountId)
            ? sum + parsePaise(s.amount)
            : sum,
        0n,
      );
      const defaultAmount =
        lentPaise > 0n
          ? formatPaise(lentPaise)
          : parsePaise(from.amount) <= parsePaise(to.amount)
            ? from.amount
            : to.amount;
      return {
        pairKey,
        from,
        to,
        defaultAmount,
        value: matchedOverrides[pairKey] ?? defaultAmount,
      };
    });
  }, [canFormPairs, isOneToManyCredits, debits, credits, kind, matchedOverrides, moneyLentIds]);

  const totalMatched = useMemo(() => {
    const valid = pairDrafts
      .map((p) => normalizeQueryMoney(p.value) ?? (p.value.trim() === "" ? p.to.amount : undefined))
      .filter((v): v is string => v !== undefined);
    return valid.length > 0 ? sumMoneyStrings(valid) : "0.00";
  }, [pairDrafts]);

  const confirmMutation = useMutation({
    mutationFn: async () => {
      if (stagedLines.some((l) => l.entryKind === "unclassified")) {
        throw new Error("Classify all staged lines before pairing them.");
      }

      for (const pair of pairDrafts) {
        const trimmed = pair.value.trim();
        let matchedAmount: string | undefined;
        if (trimmed) {
          const normalized = normalizeQueryMoney(trimmed);
          if (!normalized || parsePaise(normalized) <= 0n) {
            throw new Error("Each matched amount must be a positive decimal amount.");
          }
          matchedAmount = normalized;
        }

        await createTransferLink({
          kind,
          from: { accountId: pair.from.accountId, lineKey: pair.from.lineKey },
          to: { accountId: pair.to.accountId, lineKey: pair.to.lineKey },
          ...(matchedAmount ? { matchedAmount } : {}),
        });
      }
      return pairDrafts.length;
    },
    onSuccess: (count) => {
      void queryClient.invalidateQueries({ queryKey: ["transfers"] });
      void queryClient.invalidateQueries({ queryKey: ["lines"] });
      void queryClient.invalidateQueries({ queryKey: ["entries"] });
      void queryClient.invalidateQueries({ queryKey: ["accounts"] });
      void queryClient.invalidateQueries({ queryKey: ["months"] });
      void queryClient.invalidateQueries({ queryKey: ["unknown-payees"] });
      onClear();
      onSuccess(`Confirmed ${count} transfer/loan link${count === 1 ? "" : "s"}.`);
    },
    onError: (err) => {
      onError(toDisplayErrorMessage(err, "Could not pair lines."));
    },
  });

  return (
    <AnimatePresence initial={false}>
      {stagedLines.length > 0 ? (
        <motion.section
          key="transfer-pairing-tray"
          aria-label="Pair or settle staged lines"
          initial={reducedMotion ? false : { opacity: 0, y: 8 }}
          animate={{ opacity: 1, y: 0 }}
          exit={reducedMotion ? { opacity: 0, transition: { duration: 0 } } : { opacity: 0, y: 6 }}
          transition={{ duration: reducedMotion ? 0 : TT_DURATION_DISCLOSURE_S, ease: TT_EASE }}
          className="flex flex-col gap-4 rounded-xl border border-primary bg-card p-4"
        >
      <div className="flex flex-wrap items-start justify-between gap-3">
        <div>
          <h2 className="flex items-center gap-2 text-sm font-medium text-foreground">
            <Link2 className="size-icon-sm text-primary" aria-hidden="true" />
            Pair / settle staged lines ({stagedLines.length})
          </h2>
          <p className="mt-0.5 text-xs text-muted-foreground">
            Filter across any month or account and click Pair on matching Debit and Credit rows, then confirm below.
          </p>
        </div>

        <div className="flex flex-wrap items-center gap-2">
          <div className="flex items-center gap-2">
            <label htmlFor="tray-pair-kind" className="text-xs font-medium text-secondary-foreground">
              Link kind
            </label>
            <select
              id="tray-pair-kind"
              value={kind}
              onChange={(e) => {
                setKind(e.target.value as TransferKind);
                setKindTouched(true);
              }}
              className="h-8 rounded-md border border-input bg-card px-2 text-xs text-foreground"
            >
              {LINK_KIND_OPTIONS.map((opt) => (
                <option key={opt.value} value={opt.value}>
                  {opt.label}
                </option>
              ))}
            </select>
          </div>
          <Button type="button" size="sm" variant="ghost" onClick={onClear}>
            Clear tray
          </Button>
        </div>
      </div>

      <div className="grid gap-3 md:grid-cols-2">
        <div className="rounded-lg border border-border bg-background p-3">
          <h3 className="text-xs font-medium text-secondary-foreground">
            Outflows — Debit ({debits.length})
          </h3>
          {debits.length === 0 ? (
            <p className="mt-2 text-xs text-muted-foreground">
              Stage at least 1 debit line (for example your trip or transfer outflow).
            </p>
          ) : (
            <ul className="mt-2 flex flex-col gap-1.5">
              {debits.map((line) => (
                <li
                  key={lineKeyId(line)}
                  className="flex items-center justify-between gap-2 rounded-md border border-border bg-card px-2.5 py-1.5 text-xs"
                >
                  <div className="min-w-0">
                    <div className="truncate font-medium text-foreground">{line.description}</div>
                    <div className="text-muted-foreground tabular-nums">
                      {formatDateOnly(line.postingDate)} ·{" "}
                      {accountById.get(line.accountId)?.name ?? `#${line.accountId}`} · -
                      {formatInr(line.amount)}
                    </div>
                  </div>
                  <Button
                    type="button"
                    size="icon-sm"
                    variant="ghost"
                    aria-label={`Unstage ${line.description}`}
                    onClick={() => onRemoveLine(line.accountId, line.lineKey)}
                  >
                    <X className="size-icon-sm" aria-hidden="true" />
                  </Button>
                </li>
              ))}
            </ul>
          )}
        </div>

        <div className="rounded-lg border border-border bg-background p-3">
          <h3 className="text-xs font-medium text-secondary-foreground">
            Inflows — Credit ({credits.length})
          </h3>
          {credits.length === 0 ? (
            <p className="mt-2 text-xs text-muted-foreground">
              Stage 1 or more credit lines (for example repayments or incoming transfers).
            </p>
          ) : (
            <ul className="mt-2 flex flex-col gap-1.5">
              {credits.map((line) => (
                <li
                  key={lineKeyId(line)}
                  className="flex items-center justify-between gap-2 rounded-md border border-border bg-card px-2.5 py-1.5 text-xs"
                >
                  <div className="min-w-0">
                    <div className="truncate font-medium text-foreground">{line.description}</div>
                    <div className="text-muted-foreground tabular-nums">
                      {formatDateOnly(line.postingDate)} ·{" "}
                      {accountById.get(line.accountId)?.name ?? `#${line.accountId}`} · +
                      {formatInr(line.amount)}
                    </div>
                  </div>
                  <Button
                    type="button"
                    size="icon-sm"
                    variant="ghost"
                    aria-label={`Unstage ${line.description}`}
                    onClick={() => onRemoveLine(line.accountId, line.lineKey)}
                  >
                    <X className="size-icon-sm" aria-hidden="true" />
                  </Button>
                </li>
              ))}
            </ul>
          )}
        </div>
      </div>

      {debits.length > 1 && credits.length > 1 ? (
        <p className="text-xs text-warning">
          Stage either 1 outflow with 1 or more inflows, or multiple outflows with 1 inflow.
        </p>
      ) : null}

      {canFormPairs ? (
        <div className="flex flex-col gap-2 rounded-lg border border-border bg-surface-raised p-3">
          <div className="flex flex-wrap items-center justify-between gap-2 text-xs">
            <span className="font-medium text-foreground">
              Links to create ({pairDrafts.length})
            </span>
            <span className="font-medium text-foreground tabular-nums">
              Total matched: {formatInr(totalMatched)}
            </span>
          </div>
          <div className="flex flex-col gap-2">
            {pairDrafts.map((pair, idx) => (
              <div
                key={pair.pairKey}
                className="flex flex-wrap items-center justify-between gap-2 rounded-md border border-border bg-card px-3 py-2 text-xs"
              >
                <span className="min-w-0 truncate text-secondary-foreground">
                  {isManyDebitsToOne
                    ? `${formatDateOnly(pair.from.postingDate)} · ${pair.from.description} (-${formatInr(pair.from.amount)}) → ${pair.to.description}`
                    : `${pair.from.description} → ${formatDateOnly(pair.to.postingDate)} · ${pair.to.description} (+${formatInr(pair.to.amount)})`}
                </span>
                <div className="flex items-center gap-2">
                  <label
                    htmlFor={`tray-matched-${idx}`}
                    className="text-muted-foreground"
                  >
                    Matched amount
                  </label>
                  <InrMoneyInput
                    id={`tray-matched-${idx}`}
                    size="sm"
                    placeholder="Full"
                    value={pair.value}
                    onChange={(next) =>
                      setMatchedOverrides((prev) => ({
                        ...prev,
                        [pair.pairKey]: next,
                      }))
                    }
                    className="w-44"
                  />
                </div>
              </div>
            ))}
          </div>

          <div className="flex justify-end pt-1">
            <Button
              type="button"
              size="sm"
              disabled={confirmMutation.isPending}
              onClick={() => confirmMutation.mutate()}
            >
              {confirmMutation.isPending
                ? "Linking..."
                : `Confirm pairing (${pairDrafts.length})`}
            </Button>
          </div>
        </div>
      ) : null}
        </motion.section>
      ) : null}
    </AnimatePresence>
  );
}
