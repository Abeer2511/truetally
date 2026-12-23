import { useMemo, useState } from "react";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { AlertCircle, CheckCircle2, Plus, RotateCcw, Trash2 } from "lucide-react";
import {
  createManualEntry,
  fetchAccounts,
  fetchCategories,
  fetchEntries,
  type Account,
  type Category,
  type EntryItem,
  type EntriesQuery,
  type ManualEntryInput,
} from "@/api/client";
import { filterAccountOptions } from "@/lib/accountPickers";
import { GroupedAccountOptions } from "@/lib/GroupedAccountOptions";
import { formatDateOnly } from "@/lib/dates";
import { toDisplayErrorMessage } from "@/lib/errors";
import { useLedgerFilters } from "@/app/LedgerFilterContext";
import {
  formatInr,
  formatPaise,
  isValidMoneyString,
  parsePaise,
  sumMoneyStrings,
} from "@/lib/money";
import { Button } from "@/ui/button";
import { StatusBadge } from "@/ui/status-badge";

type ManualKind = ManualEntryInput["kind"];

interface DraftPostingRow {
  key: string;
  targetType: "account" | "category";
  accountId: number | "";
  categoryId: number | "";
  amount: string;
  bucket: "" | "need" | "want" | "none";
  memo: string;
}

const ENTRY_KIND_FILTERS: Array<{ value: "" | EntryItem["kind"]; label: string }> = [
  { value: "", label: "All kinds" },
  { value: "spend", label: "Spend" },
  { value: "income", label: "Income" },
  { value: "transfer", label: "Transfer" },
  { value: "card_payment", label: "Card payment" },
  { value: "investment", label: "Investment" },
  { value: "refund", label: "Refund" },
  { value: "opening_balance", label: "Opening balance" },
  { value: "adjustment", label: "Adjustment" },
  { value: "unclassified", label: "Unclassified" },
];

const MANUAL_KIND_OPTIONS: Array<{ value: ManualKind; label: string }> = [
  { value: "adjustment", label: "Adjustment" },
  { value: "spend", label: "Spend" },
  { value: "income", label: "Income" },
  { value: "transfer", label: "Transfer" },
  { value: "opening_balance", label: "Opening balance" },
];

function normalizeSignedMoney(raw: string): string | null {
  const trimmed = raw.trim();
  if (!trimmed) {
    return null;
  }
  if (/^-?\d{1,16}$/.test(trimmed)) {
    return `${trimmed}.00`;
  }
  if (/^-?\d{1,16}\.\d$/.test(trimmed)) {
    return `${trimmed}0`;
  }
  return isValidMoneyString(trimmed) ? trimmed : null;
}

export function LedgerPage() {
  const queryClient = useQueryClient();
  const {
    ledgerFilters,
    setLedgerAccountId,
    setLedgerCategoryId,
    setLedgerKind,
    setLedgerFrom,
    setLedgerTo,
    resetLedgerFilters,
  } = useLedgerFilters();

  const accountIdFilter = ledgerFilters.accountId;
  const categoryIdFilter = ledgerFilters.categoryId;
  const kindFilter = ledgerFilters.kind;
  const fromFilter = ledgerFilters.from;
  const toFilter = ledgerFilters.to;

  const [cursor, setCursor] = useState<string | undefined>(undefined);
  const [loadedExtraPages, setLoadedExtraPages] = useState<EntryItem[]>([]);

  const [showCreateForm, setShowCreateForm] = useState(false);
  const [showAllManualAccounts, setShowAllManualAccounts] = useState(false);
  const [showAllFilterAccounts, setShowAllFilterAccounts] = useState(false);
  const [entryDate, setEntryDate] = useState("2026-12-10");
  const [manualKind, setManualKind] = useState<ManualKind>("adjustment");
  const [description, setDescription] = useState("");
  const [reversesEntryId, setReversesEntryId] = useState<string>("");
  const [postingRows, setPostingRows] = useState<DraftPostingRow[]>([
    { key: "p-0", targetType: "account", accountId: "", categoryId: "", amount: "", bucket: "", memo: "" },
    { key: "p-1", targetType: "category", accountId: "", categoryId: "", amount: "", bucket: "", memo: "" },
  ]);

  const [feedback, setFeedback] = useState<string | null>(null);
  const [actionError, setActionError] = useState<string | null>(null);

  const accountsQuery = useQuery({
    queryKey: ["accounts"],
    queryFn: () => fetchAccounts(false),
    retry: false,
  });

  const categoriesQuery = useQuery({
    queryKey: ["categories"],
    queryFn: fetchCategories,
    retry: false,
  });

  const baseParams: EntriesQuery = useMemo(
    () => ({
      accountId: accountIdFilter === "" ? undefined : accountIdFilter,
      categoryId: categoryIdFilter === "" ? undefined : categoryIdFilter,
      kind: kindFilter || undefined,
      from: fromFilter || undefined,
      to: toFilter || undefined,
      cursor,
      limit: 50,
    }),
    [accountIdFilter, categoryIdFilter, kindFilter, fromFilter, toFilter, cursor],
  );

  const entriesQuery = useQuery({
    queryKey: ["entries", baseParams],
    queryFn: () => fetchEntries(baseParams),
    retry: false,
  });

  const accounts = accountsQuery.data ?? [];
  const categories = categoriesQuery.data ?? [];

  const accountById = useMemo(() => {
    const map = new Map<number, Account>();
    for (const acc of accounts) {
      map.set(acc.id, acc);
    }
    return map;
  }, [accounts]);

  const categoryById = useMemo(() => {
    const map = new Map<number, Category>();
    for (const cat of categories) {
      map.set(cat.id, cat);
    }
    return map;
  }, [categories]);

  const entries = useMemo(() => {
    const pageItems = entriesQuery.data?.items ?? [];
    if (cursor === undefined) {
      return pageItems;
    }
    const merged = new Map<number, EntryItem>();
    for (const item of loadedExtraPages) {
      merged.set(item.id, item);
    }
    for (const item of pageItems) {
      merged.set(item.id, item);
    }
    return Array.from(merged.values());
  }, [entriesQuery.data?.items, loadedExtraPages, cursor]);

  const filteredFilterAccounts = useMemo(
    () =>
      filterAccountOptions(accounts, {
        mode: "everyday",
        showAll: showAllFilterAccounts,
        selectedAccountIds: [accountIdFilter === "" ? null : accountIdFilter],
      }),
    [accounts, showAllFilterAccounts, accountIdFilter],
  );
  const filterAccountOptionsList = filteredFilterAccounts.visible;
  const hiddenFilterAccountCount = filteredFilterAccounts.hiddenTotalCount;

  const activeAccounts = useMemo(
    () => accounts.filter((a) => !a.archived),
    [accounts],
  );
  const filteredManualAccounts = useMemo(
    () =>
      filterAccountOptions(activeAccounts, {
        mode: manualKind === "transfer" ? "transfer" : "everyday",
        showAll: showAllManualAccounts,
        transactionDate: entryDate,
        selectedAccountIds: postingRows.map((row) =>
          row.targetType === "account" && typeof row.accountId === "number" ? row.accountId : null,
        ),
      }),
    [activeAccounts, manualKind, showAllManualAccounts, entryDate, postingRows],
  );
  const manualAccountOptions = filteredManualAccounts.visible;
  const hiddenManualDepositCount = filteredManualAccounts.hiddenDepositCount;
  const activeCategories = useMemo(
    () => categories.filter((c) => !c.archived),
    [categories],
  );

  const draftSumSummary = useMemo(() => {
    const normalized: string[] = [];
    for (const row of postingRows) {
      const n = normalizeSignedMoney(row.amount);
      if (!n || parsePaise(n) === 0n) {
        return { valid: false, sumText: "—" };
      }
      normalized.push(n);
    }
    const sum = sumMoneyStrings(normalized);
    return { valid: parsePaise(sum) === 0n, sumText: sum };
  }, [postingRows]);

  const createMutation = useMutation({
    mutationFn: createManualEntry,
    onMutate: () => {
      setActionError(null);
      setFeedback(null);
    },
    onSuccess: (created) => {
      setShowCreateForm(false);
      setDescription("");
      setReversesEntryId("");
      setCursor(undefined);
      setLoadedExtraPages([]);
      setFeedback(`Posted manual entry #${created.id}.`);
      void queryClient.invalidateQueries({ queryKey: ["entries"] });
      void queryClient.invalidateQueries({ queryKey: ["accounts"] });
      void queryClient.invalidateQueries({ queryKey: ["spending"] });
      void queryClient.invalidateQueries({ queryKey: ["months"] });
    },
    onError: (err) => {
      setActionError(toDisplayErrorMessage(err, "Could not create manual entry."));
    },
  });

  function startReversal(entry: EntryItem) {
    setShowCreateForm(true);
    setActionError(null);
    setEntryDate(entry.entryDate);
    setManualKind("adjustment");
    setDescription(`Reversal of #${entry.id}: ${entry.description}`.slice(0, 200));
    setReversesEntryId(String(entry.id));
    setPostingRows(
      entry.postings.map((p, idx) => ({
        key: `rev-${entry.id}-${idx}`,
        targetType: p.accountId !== null ? "account" : "category",
        accountId: p.accountId ?? "",
        categoryId: p.categoryId ?? "",
        amount: formatPaise(-parsePaise(p.amount)),
        bucket: p.bucket === "need" || p.bucket === "want" ? p.bucket : "",
        memo: p.memo ?? "",
      })),
    );
  }

  function handleSubmit(event: React.FormEvent) {
    event.preventDefault();
    setActionError(null);

    if (!description.trim()) {
      setActionError("Description is required.");
      return;
    }

    if (postingRows.length < 2) {
      setActionError("At least 2 postings are required.");
      return;
    }

    const postings: ManualEntryInput["postings"] = [];
    for (const row of postingRows) {
      const normalized = normalizeSignedMoney(row.amount);
      if (!normalized || parsePaise(normalized) === 0n) {
        setActionError("Every posting requires a non-zero decimal amount.");
        return;
      }

      if (row.targetType === "account") {
        if (row.accountId === "") {
          setActionError("Select an account for every account posting.");
          return;
        }
        postings.push({
          accountId: row.accountId,
          amount: normalized,
          ...(row.memo.trim() ? { memo: row.memo.trim() } : {}),
        });
      } else {
        if (row.categoryId === "") {
          setActionError("Select a category for every category posting.");
          return;
        }
        postings.push({
          categoryId: row.categoryId,
          amount: normalized,
          ...(row.bucket ? { bucket: row.bucket } : {}),
          ...(row.memo.trim() ? { memo: row.memo.trim() } : {}),
        });
      }
    }

    const totalSum = sumMoneyStrings(postings.map((p) => p.amount));
    if (parsePaise(totalSum) !== 0n) {
      setActionError(`Postings must sum to 0.00 (currently ${formatInr(totalSum)}).`);
      return;
    }

    const revNum = reversesEntryId.trim() ? Number(reversesEntryId.trim()) : undefined;
    if (revNum !== undefined && (!Number.isInteger(revNum) || revNum <= 0)) {
      setActionError("Reverses entry ID must be a positive integer.");
      return;
    }

    createMutation.mutate({
      entryDate,
      kind: manualKind,
      description: description.trim(),
      ...(revNum !== undefined ? { reversesEntryId: revNum } : {}),
      postings,
    });
  }

  return (
    <div className="tt-reveal flex flex-col gap-6">
      <header className="flex flex-wrap items-start justify-between gap-4">
        <div>
          <h1 className="text-title font-medium text-foreground">Ledger</h1>
          <p className="mt-1 text-sm text-secondary-foreground">
            Inspect balanced double-entry postings, trace entries back to source statement lines, and record manual adjustments.
          </p>
        </div>

        <Button
          type="button"
          onClick={() => {
            setShowCreateForm((prev) => !prev);
            setActionError(null);
          }}
        >
          <Plus className="size-icon-sm" aria-hidden="true" />
          {showCreateForm ? "Close manual entry" : "New manual entry"}
        </Button>
      </header>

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

      {showCreateForm ? (
        <form
          onSubmit={handleSubmit}
          className="tt-glass-card flex flex-col gap-4 rounded-xl border border-border p-5"
        >
          <div className="flex flex-wrap items-center justify-between gap-2">
            <h2 className="text-base font-medium text-foreground">Manual entry</h2>
            <span
              className={
                draftSumSummary.valid
                  ? "text-xs font-medium text-positive tabular-nums"
                  : "text-xs font-medium text-warning tabular-nums"
              }
            >
              Posting sum: {draftSumSummary.sumText === "—" ? "incomplete" : formatInr(draftSumSummary.sumText)}
            </span>
          </div>

          <div className="grid gap-3 md:grid-cols-4">
            <div>
              <label htmlFor="manual-date" className="block text-xs font-medium text-secondary-foreground">
                Entry date
              </label>
              <input
                id="manual-date"
                type="date"
                value={entryDate}
                onChange={(e) => setEntryDate(e.target.value)}
                className="mt-1 h-nav-row w-full rounded-md border border-input bg-input-bg px-3 text-sm text-foreground"
              />
            </div>

            <div>
              <label htmlFor="manual-kind" className="block text-xs font-medium text-secondary-foreground">
                Kind
              </label>
              <select
                id="manual-kind"
                value={manualKind}
                onChange={(e) => setManualKind(e.target.value as ManualKind)}
                className="mt-1 h-nav-row w-full rounded-md border border-input bg-input-bg px-3 text-sm text-foreground"
              >
                {MANUAL_KIND_OPTIONS.map((k) => (
                  <option key={k.value} value={k.value}>
                    {k.label}
                  </option>
                ))}
              </select>
            </div>

            <div>
              <label htmlFor="manual-description" className="block text-xs font-medium text-secondary-foreground">
                Description
              </label>
              <input
                id="manual-description"
                type="text"
                value={description}
                onChange={(e) => setDescription(e.target.value)}
                placeholder="Reason for adjustment"
                className="mt-1 h-nav-row w-full rounded-md border border-input bg-input-bg px-3 text-sm text-foreground"
              />
            </div>

            <div>
              <label htmlFor="manual-reverses" className="block text-xs font-medium text-secondary-foreground">
                Reverses entry ID (optional)
              </label>
              <input
                id="manual-reverses"
                type="text"
                value={reversesEntryId}
                onChange={(e) => setReversesEntryId(e.target.value)}
                placeholder="Entry #"
                className="mt-1 h-nav-row w-full rounded-md border border-input bg-input-bg px-3 text-sm text-foreground tabular-nums"
              />
            </div>
          </div>

          <div className="flex flex-col gap-2">
            {postingRows.map((row, idx) => (
              <div
                key={row.key}
                className="grid items-end gap-2 rounded-lg border border-border bg-surface-raised p-3 md:grid-cols-6"
              >
                <div>
                  <label className="block text-xs font-medium text-secondary-foreground">
                    Target type
                  </label>
                  <select
                    aria-label={`Posting ${idx + 1} target type`}
                    value={row.targetType}
                    onChange={(e) => {
                      const next = e.target.value as "account" | "category";
                      setPostingRows((prev) =>
                        prev.map((r) => (r.key === row.key ? { ...r, targetType: next } : r)),
                      );
                    }}
                    className="mt-1 w-full rounded-md border border-border bg-card px-2 py-1.5 text-sm text-foreground"
                  >
                    <option value="account">Account</option>
                    <option value="category">Category</option>
                  </select>
                </div>

                <div className="md:col-span-2">
                  <div className="flex items-center justify-between gap-2">
                    <label className="block text-xs font-medium text-secondary-foreground">
                      {row.targetType === "account" ? "Account" : "Category"}
                    </label>
                    {row.targetType === "account" && hiddenManualDepositCount > 0 ? (
                      <button
                        type="button"
                        onClick={() => setShowAllManualAccounts((prev) => !prev)}
                        className="text-xs font-medium text-primary underline"
                      >
                        {showAllManualAccounts ? "Hide deposits" : "Show all accounts"}
                      </button>
                    ) : null}
                  </div>
                  {row.targetType === "account" ? (
                    <select
                      aria-label={`Posting ${idx + 1} account`}
                      value={row.accountId}
                      onChange={(e) =>
                        setPostingRows((prev) =>
                          prev.map((r) =>
                            r.key === row.key
                              ? { ...r, accountId: e.target.value ? Number(e.target.value) : "" }
                              : r,
                          ),
                        )
                      }
                      className="mt-1 w-full rounded-md border border-border bg-card px-2 py-1.5 text-sm text-foreground"
                    >
                      <option value="">Select account...</option>
                      <GroupedAccountOptions
                        accounts={manualAccountOptions}
                        formatRegularLabel={(a) => `${a.name} (${a.kind})`}
                      />
                    </select>
                  ) : (
                    <select
                      aria-label={`Posting ${idx + 1} category`}
                      value={row.categoryId}
                      onChange={(e) =>
                        setPostingRows((prev) =>
                          prev.map((r) =>
                            r.key === row.key
                              ? { ...r, categoryId: e.target.value ? Number(e.target.value) : "" }
                              : r,
                          ),
                        )
                      }
                      className="mt-1 w-full rounded-md border border-border bg-card px-2 py-1.5 text-sm text-foreground"
                    >
                      <option value="">Select category...</option>
                      {activeCategories.map((c) => (
                        <option key={c.id} value={c.id}>
                          {c.name} ({c.kind})
                        </option>
                      ))}
                    </select>
                  )}
                </div>

                <div>
                  <label className="block text-xs font-medium text-secondary-foreground">
                    Signed amount
                  </label>
                  <input
                    type="text"
                    aria-label={`Posting ${idx + 1} amount`}
                    value={row.amount}
                    onChange={(e) =>
                      setPostingRows((prev) =>
                        prev.map((r) => (r.key === row.key ? { ...r, amount: e.target.value } : r)),
                      )
                    }
                    placeholder="-100.00 or 100.00"
                    className="mt-1 w-full rounded-md border border-border bg-card px-2 py-1.5 text-sm text-foreground tabular-nums"
                  />
                </div>

                <div>
                  <label className="block text-xs font-medium text-secondary-foreground">
                    Memo
                  </label>
                  <input
                    type="text"
                    aria-label={`Posting ${idx + 1} memo`}
                    value={row.memo}
                    onChange={(e) =>
                      setPostingRows((prev) =>
                        prev.map((r) => (r.key === row.key ? { ...r, memo: e.target.value } : r)),
                      )
                    }
                    className="mt-1 w-full rounded-md border border-border bg-card px-2 py-1.5 text-sm text-foreground"
                  />
                </div>

                <div className="flex justify-end">
                  {postingRows.length > 2 ? (
                    <Button
                      type="button"
                      size="sm"
                      variant="ghost"
                      aria-label={`Remove posting ${idx + 1}`}
                      onClick={() =>
                        setPostingRows((prev) => prev.filter((r) => r.key !== row.key))
                      }
                    >
                      <Trash2 className="size-icon-sm" aria-hidden="true" />
                    </Button>
                  ) : null}
                </div>
              </div>
            ))}
          </div>

          <div className="flex flex-wrap items-center justify-between gap-3">
            <Button
              type="button"
              size="sm"
              variant="outline"
              onClick={() =>
                setPostingRows((prev) => [
                  ...prev,
                  {
                    key: `p-${Date.now()}-${prev.length}`,
                    targetType: "category",
                    accountId: "",
                    categoryId: "",
                    amount: "",
                    bucket: "",
                    memo: "",
                  },
                ])
              }
            >
              <Plus className="size-icon-sm" aria-hidden="true" />
              Add posting
            </Button>

            <Button type="submit" disabled={!draftSumSummary.valid || createMutation.isPending}>
              {createMutation.isPending ? "Posting..." : "Post entry"}
            </Button>
          </div>
        </form>
      ) : null}

      {/* Filters */}
      <section className="tt-glass-card flex flex-col gap-3 rounded-xl border border-border p-4">
        <div className="grid gap-3 sm:grid-cols-2 lg:grid-cols-5">
          <div>
            <div className="flex items-center justify-between gap-2">
              <label htmlFor="ledger-acc" className="block text-xs font-medium text-secondary-foreground">
                Account
              </label>
              {hiddenFilterAccountCount > 0 ? (
                <button
                  type="button"
                  onClick={() => setShowAllFilterAccounts((prev) => !prev)}
                  className="text-xs font-medium text-primary underline"
                >
                  {showAllFilterAccounts ? "Hide deposits & loans" : "Show all accounts"}
                </button>
              ) : null}
            </div>
            <select
              id="ledger-acc"
              value={accountIdFilter}
              onChange={(e) => {
                setLedgerAccountId(e.target.value ? Number(e.target.value) : "");
                setCursor(undefined);
                setLoadedExtraPages([]);
              }}
              className="mt-1 h-nav-row w-full rounded-md border border-input bg-input-bg px-3 text-sm text-foreground"
            >
              <option value="">All accounts</option>
              <GroupedAccountOptions accounts={filterAccountOptionsList} />
            </select>
          </div>

          <div>
            <label htmlFor="ledger-cat" className="block text-xs font-medium text-secondary-foreground">
              Category
            </label>
            <select
              id="ledger-cat"
              value={categoryIdFilter}
              onChange={(e) => {
                setLedgerCategoryId(e.target.value ? Number(e.target.value) : "");
                setCursor(undefined);
                setLoadedExtraPages([]);
              }}
              className="mt-1 h-nav-row w-full rounded-md border border-input bg-input-bg px-3 text-sm text-foreground"
            >
              <option value="">All categories</option>
              {categories.map((c) => (
                <option key={c.id} value={c.id}>
                  {c.name}
                </option>
              ))}
            </select>
          </div>

          <div>
            <label htmlFor="ledger-kind" className="block text-xs font-medium text-secondary-foreground">
              Kind
            </label>
            <select
              id="ledger-kind"
              value={kindFilter}
              onChange={(e) => {
                setLedgerKind(e.target.value as "" | EntryItem["kind"]);
                setCursor(undefined);
                setLoadedExtraPages([]);
              }}
              className="mt-1 h-nav-row w-full rounded-md border border-input bg-input-bg px-3 text-sm text-foreground"
            >
              {ENTRY_KIND_FILTERS.map((k) => (
                <option key={k.value || "all"} value={k.value}>
                  {k.label}
                </option>
              ))}
            </select>
          </div>

          <div>
            <label htmlFor="ledger-from" className="block text-xs font-medium text-secondary-foreground">
              From
            </label>
            <input
              id="ledger-from"
              type="date"
              value={fromFilter}
              onChange={(e) => {
                setLedgerFrom(e.target.value);
                setCursor(undefined);
                setLoadedExtraPages([]);
              }}
              className="mt-1 h-nav-row w-full rounded-md border border-input bg-input-bg px-3 text-sm text-foreground"
            />
          </div>

          <div>
            <label htmlFor="ledger-to" className="block text-xs font-medium text-secondary-foreground">
              To
            </label>
            <input
              id="ledger-to"
              type="date"
              value={toFilter}
              onChange={(e) => {
                setLedgerTo(e.target.value);
                setCursor(undefined);
                setLoadedExtraPages([]);
              }}
              className="mt-1 h-nav-row w-full rounded-md border border-input bg-input-bg px-3 text-sm text-foreground"
            />
          </div>
        </div>

        {(accountIdFilter !== "" ||
          categoryIdFilter !== "" ||
          kindFilter !== "" ||
          fromFilter !== "" ||
          toFilter !== "") ? (
          <div className="flex justify-end">
            <Button
              type="button"
              variant="ghost"
              size="sm"
              onClick={() => {
                resetLedgerFilters();
                setCursor(undefined);
                setLoadedExtraPages([]);
              }}
            >
              Reset filters
            </Button>
          </div>
        ) : null}
      </section>

      {/* Compact high-contrast Ledger table (replaces bloated stacked cards) */}
      <section className="tt-glass-card overflow-hidden rounded-xl border border-border">
        {entriesQuery.isLoading ? (
          <p className="p-5 text-sm text-muted-foreground">Loading ledger entries...</p>
        ) : entries.length === 0 ? (
          <p className="p-5 text-sm text-secondary-foreground">No entries match the current filters.</p>
        ) : (
          <div className="flex flex-col">
            <div className="tt-rubberband-scroll overflow-x-auto">
              <table className="w-full border-collapse text-left text-sm">
                <thead>
                  <tr className="h-table-row-dense border-b border-border bg-surface-raised text-xs text-muted-foreground">
                    <th className="pl-5 pr-4 font-medium">Date</th>
                    <th className="pr-4 font-medium">Description &amp; postings</th>
                    <th className="pr-4 font-medium">Kind</th>
                    <th className="pr-5 text-right font-medium">Action</th>
                  </tr>
                </thead>
                <tbody className="divide-y divide-border">
                  {entries.map((entry) => {
                    const kindLabel =
                      ENTRY_KIND_FILTERS.find((k) => k.value === entry.kind)?.label ?? entry.kind;
                    return (
                      <tr key={entry.id} className="tt-transition-action hover:bg-surface-raised">
                        <td className="py-3 pl-5 pr-4 align-top whitespace-nowrap text-xs text-muted-foreground tabular-nums">
                          <div>{formatDateOnly(entry.entryDate)}</div>
                          <div className="mt-1 text-secondary-foreground">
                            {entry.origin === "manual" ? "Manual" : "Statement"}
                          </div>
                        </td>
                        <td className="py-3 pr-4 align-top">
                          <div className="font-medium text-foreground">{entry.description}</div>
                          {entry.reversesEntryId ? (
                            <div className="mt-1 text-xs text-warning">
                              Reverses entry #{entry.reversesEntryId}
                            </div>
                          ) : null}
                          <ul className="mt-2 flex flex-wrap gap-2 text-xs">
                            {entry.postings.map((p) => {
                              const label =
                                p.accountId !== null
                                  ? (accountById.get(p.accountId)?.name ?? `Account #${p.accountId}`)
                                  : p.categoryId !== null
                                    ? (categoryById.get(p.categoryId)?.name ?? `Category #${p.categoryId}`)
                                    : "Unknown";
                              return (
                                <li
                                  key={p.id}
                                  className="inline-flex items-center gap-2 rounded-sm border border-border bg-card px-2 py-1 text-secondary-foreground"
                                >
                                  <span>{label}</span>
                                  <span className="font-medium text-foreground tabular-nums">
                                    {formatInr(p.amount)}
                                  </span>
                                </li>
                              );
                            })}
                          </ul>
                        </td>
                        <td className="py-3 pr-4 align-top">
                          <StatusBadge
                            tone={entry.origin === "manual" ? "info" : "neutral"}
                            label={kindLabel}
                          />
                        </td>
                        <td className="py-3 pr-5 align-top text-right whitespace-nowrap">
                          <Button
                            type="button"
                            size="sm"
                            variant="outline"
                            onClick={() => startReversal(entry)}
                          >
                            <RotateCcw className="size-icon-sm" aria-hidden="true" />
                            Reverse
                          </Button>
                        </td>
                      </tr>
                    );
                  })}
                </tbody>
              </table>
            </div>

            {entriesQuery.data?.nextCursor ? (
              <div className="flex justify-center border-t border-border p-4">
                <Button
                  type="button"
                  variant="outline"
                  onClick={() => {
                    setLoadedExtraPages(entries);
                    setCursor(entriesQuery.data?.nextCursor ?? undefined);
                  }}
                >
                  Load more entries
                </Button>
              </div>
            ) : null}
          </div>
        )}
      </section>
    </div>
  );
}
