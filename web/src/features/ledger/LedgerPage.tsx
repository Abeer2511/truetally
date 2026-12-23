import { useEffect, useMemo, useState } from "react";
import { useNavigate } from "react-router";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import {
  AlertCircle,
  ArrowLeftRight,
  CheckCircle2,
  Copy,
  Download,
  Eye,
  Plus,
  RotateCcw,
  Scale,
  ShieldCheck,
  Trash2,
} from "lucide-react";
import {
  createManualEntry,
  fetchAccounts,
  fetchCategories,
  fetchEntries,
  fetchEntry,
  type Account,
  type Category,
  type EntriesQuery,
  type EntryItem,
  type ManualEntryInput,
} from "@/api/client";
import { useLedgerFilters } from "@/app/LedgerFilterContext";
import {
  EntryDetailDrawer,
  computeEntryPositiveTotal,
} from "@/features/dashboard/DashboardDrawers";
import {
  ImportPreviewDialog,
  type ImportPreviewSource,
} from "@/features/import/ImportPreviewDialog";
import { filterAccountOptions } from "@/lib/accountPickers";
import { GroupedAccountOptions } from "@/lib/GroupedAccountOptions";
import { formatDateOnly } from "@/lib/dates";
import { toDisplayErrorMessage } from "@/lib/errors";
import {
  formatInr,
  formatMoney,
  formatPaise,
  isNegativeMoney,
  isValidMoneyString,
  parsePaise,
  sumMoneyStrings,
} from "@/lib/money";
import { cn } from "@/lib/utils";
import { Button } from "@/ui/button";
import { InrMoneyInput } from "@/ui/inr-money-input";
import { SortableHeader, type SortDirection } from "@/ui/sortable-header";
import { StatusBadge } from "@/ui/status-badge";
import { TablePagination } from "@/ui/table-pagination";

type ManualKind = ManualEntryInput["kind"];
type EntryOriginFilter = "" | "derived" | "manual";
type EntrySortField = NonNullable<EntriesQuery["sortBy"]>;
type PresetId = "cash_spend" | "cash_income" | "account_transfer" | "adjustment";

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

const PRESET_TEMPLATES: ReadonlyArray<{
  id: PresetId;
  label: string;
  hint: string;
  kind: ManualKind;
}> = [
  {
    id: "cash_spend",
    label: "Cash spend",
    hint: "Account outflow (-₹) offset to Expense category (+₹).",
    kind: "spend",
  },
  {
    id: "cash_income",
    label: "Cash received",
    hint: "Account inflow (+₹) offset to Income category (-₹).",
    kind: "income",
  },
  {
    id: "account_transfer",
    label: "Account transfer",
    hint: "Source account (-₹) moved to destination account (+₹).",
    kind: "transfer",
  },
  {
    id: "adjustment",
    label: "Balance adjustment",
    hint: "Balanced account/category correction summing to ₹0.00.",
    kind: "adjustment",
  },
];

function normalizeSignedMoney(raw: string): string | null {
  const trimmed = raw.trim().replace(/[₹,\s]/g, "");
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

function escapeCsvText(raw: string): string {
  const formulaSafe = /^[=+\-@\t\r]/.test(raw) ? `'${raw}` : raw;
  if (/[",\n\r]/.test(formulaSafe)) {
    return `"${formulaSafe.replace(/"/g, '""')}"`;
  }
  return formulaSafe;
}

function buildLedgerCsv(
  entries: EntryItem[],
  accountById: Map<number, Account>,
  categoryById: Map<number, Category>,
): string {
  const header = [
    "Entry ID",
    "Date",
    "Origin",
    "Kind",
    "Description",
    "Reverses Entry ID",
    "Target Type",
    "Target Name",
    "Bucket",
    "Memo",
    "Amount",
  ].join(",");

  const rows: string[] = [header];
  for (const entry of entries) {
    for (const p of entry.postings) {
      const targetType = p.accountId !== null ? "Account" : "Category";
      const targetName =
        p.accountId !== null
          ? (accountById.get(p.accountId)?.name ?? `Account #${p.accountId}`)
          : p.categoryId !== null
            ? (categoryById.get(p.categoryId)?.name ?? `Category #${p.categoryId}`)
            : "Unknown";
      rows.push(
        [
          String(entry.id),
          entry.entryDate,
          entry.origin,
          entry.kind,
          escapeCsvText(entry.description),
          entry.reversesEntryId !== null ? String(entry.reversesEntryId) : "",
          targetType,
          escapeCsvText(targetName),
          p.bucket,
          p.memo ? escapeCsvText(p.memo) : "",
          p.amount,
        ].join(","),
      );
    }
  }
  return rows.join("\r\n");
}

export function LedgerPage() {
  const queryClient = useQueryClient();
  const navigate = useNavigate();
  const {
    ledgerFilters,
    setLedgerAccountId,
    setLedgerCategoryId,
    setLedgerKind,
    setLedgerOrigin,
    setLedgerSearch,
    setLedgerFrom,
    setLedgerTo,
    openAccountDateInReviewLines,
    resetLedgerFilters,
  } = useLedgerFilters();

  const accountIdFilter = ledgerFilters.accountId;
  const categoryIdFilter = ledgerFilters.categoryId;
  const kindFilter = ledgerFilters.kind;
  const originFilter = ledgerFilters.origin;
  const searchFilter = ledgerFilters.search;
  const fromFilter = ledgerFilters.from;
  const toFilter = ledgerFilters.to;

  const [sortBy, setSortBy] = useState<EntrySortField>("date");
  const [sortDir, setSortDir] = useState<SortDirection>("desc");
  const [page, setPage] = useState<number>(1);
  const [pageSize, setPageSize] = useState<25 | 50 | 100>(25);

  const [inspectedEntry, setInspectedEntry] = useState<EntryItem | null>(null);
  const [previewSource, setPreviewSource] = useState<ImportPreviewSource | null>(null);

  const [showCreateForm, setShowCreateForm] = useState(false);
  const [activePresetHint, setActivePresetHint] = useState<string | null>(null);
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

  const trimmedSearch = searchFilter.trim();

  const baseParams: EntriesQuery = useMemo(
    () => ({
      accountId: accountIdFilter === "" ? undefined : accountIdFilter,
      categoryId: categoryIdFilter === "" ? undefined : categoryIdFilter,
      kind: kindFilter || undefined,
      origin: originFilter || undefined,
      search: trimmedSearch || undefined,
      from: fromFilter || undefined,
      to: toFilter || undefined,
      sortBy: sortBy !== "date" || sortDir !== "desc" ? sortBy : undefined,
      sortDir: sortBy !== "date" || sortDir !== "desc" ? sortDir : undefined,
      page,
      limit: pageSize,
    }),
    [
      accountIdFilter,
      categoryIdFilter,
      kindFilter,
      originFilter,
      trimmedSearch,
      fromFilter,
      toFilter,
      sortBy,
      sortDir,
      page,
      pageSize,
    ],
  );

  const entriesQuery = useQuery({
    queryKey: ["entries", baseParams],
    queryFn: () => fetchEntries(baseParams),
    placeholderData: (prev) => prev,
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

  const entries = entriesQuery.data?.items ?? [];
  const activeDataPage =
    entriesQuery.isPlaceholderData && entriesQuery.data?.page
      ? entriesQuery.data.page
      : page;
  const totalCount =
    entriesQuery.data?.totalCount ??
    (entriesQuery.data?.nextCursor
      ? activeDataPage * pageSize + 1
      : (activeDataPage - 1) * pageSize + entries.length);
  const totalPages = Math.max(1, Math.ceil(totalCount / pageSize));
  const rangeStart = totalCount === 0 ? 0 : (activeDataPage - 1) * pageSize + 1;
  const rangeEnd =
    totalCount === 0 ? 0 : Math.min((activeDataPage - 1) * pageSize + entries.length, totalCount);

  useEffect(() => {
    if (!entriesQuery.isPlaceholderData && page > totalPages) {
      setPage(totalPages);
    }
  }, [entriesQuery.isPlaceholderData, page, totalPages]);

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

  // Summary analytics & exact BigInt zero-sum audit across visible entries.
  const ledgerSummary = useMemo(() => {
    let manualCount = 0;
    let statementCount = 0;
    let volumePaise = 0n;
    let scopedNetPaise = 0n;
    let allBalanced = true;

    for (const entry of entries) {
      if (entry.origin === "manual") {
        manualCount += 1;
      } else {
        statementCount += 1;
      }

      volumePaise += parsePaise(computeEntryPositiveTotal(entry));
      const entrySum = sumMoneyStrings(entry.postings.map((p) => p.amount));
      if (parsePaise(entrySum) !== 0n) {
        allBalanced = false;
      }

      for (const p of entry.postings) {
        if (accountIdFilter !== "" && p.accountId === accountIdFilter) {
          scopedNetPaise += parsePaise(p.amount);
        } else if (
          accountIdFilter === "" &&
          categoryIdFilter !== "" &&
          p.categoryId === categoryIdFilter
        ) {
          scopedNetPaise += parsePaise(p.amount);
        }
      }
    }

    return {
      manualCount,
      statementCount,
      visibleVolume: formatPaise(volumePaise),
      scopedNet: formatPaise(scopedNetPaise),
      allBalanced,
    };
  }, [entries, accountIdFilter, categoryIdFilter]);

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
      setActivePresetHint(null);
      setDescription("");
      setReversesEntryId("");
      setPage(1);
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

  function applyPresetTemplate(presetId: PresetId) {
    const preset = PRESET_TEMPLATES.find((p) => p.id === presetId);
    if (!preset) {
      return;
    }

    const cashAccount = activeAccounts.find((a) => a.kind === "cash") ?? activeAccounts[0];
    const expenseCat = activeCategories.find((c) => c.kind === "expense");
    const incomeCat = activeCategories.find((c) => c.kind === "income");

    setShowCreateForm(true);
    setActionError(null);
    setReversesEntryId("");
    setManualKind(preset.kind);
    setActivePresetHint(preset.hint);

    if (presetId === "cash_spend") {
      setPostingRows([
        {
          key: `tpl-${Date.now()}-0`,
          targetType: "account",
          accountId: cashAccount?.id ?? "",
          categoryId: "",
          amount: "",
          bucket: "",
          memo: "",
        },
        {
          key: `tpl-${Date.now()}-1`,
          targetType: "category",
          accountId: "",
          categoryId: expenseCat?.id ?? "",
          amount: "",
          bucket: "",
          memo: "",
        },
      ]);
      return;
    }

    if (presetId === "cash_income") {
      setPostingRows([
        {
          key: `tpl-${Date.now()}-0`,
          targetType: "account",
          accountId: cashAccount?.id ?? "",
          categoryId: "",
          amount: "",
          bucket: "",
          memo: "",
        },
        {
          key: `tpl-${Date.now()}-1`,
          targetType: "category",
          accountId: "",
          categoryId: incomeCat?.id ?? "",
          amount: "",
          bucket: "",
          memo: "",
        },
      ]);
      return;
    }

    if (presetId === "account_transfer") {
      setPostingRows([
        {
          key: `tpl-${Date.now()}-0`,
          targetType: "account",
          accountId: activeAccounts[0]?.id ?? "",
          categoryId: "",
          amount: "",
          bucket: "",
          memo: "",
        },
        {
          key: `tpl-${Date.now()}-1`,
          targetType: "account",
          accountId: activeAccounts[1]?.id ?? "",
          categoryId: "",
          amount: "",
          bucket: "",
          memo: "",
        },
      ]);
      return;
    }

    setPostingRows([
      {
        key: `tpl-${Date.now()}-0`,
        targetType: "account",
        accountId: cashAccount?.id ?? "",
        categoryId: "",
        amount: "",
        bucket: "",
        memo: "",
      },
      {
        key: `tpl-${Date.now()}-1`,
        targetType: "category",
        accountId: "",
        categoryId: expenseCat?.id ?? "",
        amount: "",
        bucket: "",
        memo: "",
      },
    ]);
  }

  function startReversal(entry: EntryItem) {
    setShowCreateForm(true);
    setInspectedEntry(null);
    setActivePresetHint(`Reversal pre-filled from entry #${entry.id}.`);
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

  function startDuplicate(entry: EntryItem) {
    setShowCreateForm(true);
    setInspectedEntry(null);
    setActivePresetHint(`Copied template from entry #${entry.id}.`);
    setActionError(null);
    setEntryDate(entry.entryDate);
    const allowedKinds: ReadonlySet<string> = new Set(MANUAL_KIND_OPTIONS.map((k) => k.value));
    setManualKind(allowedKinds.has(entry.kind) ? (entry.kind as ManualKind) : "adjustment");
    setDescription(entry.description.slice(0, 200));
    setReversesEntryId("");
    setPostingRows(
      entry.postings.map((p, idx) => ({
        key: `dup-${entry.id}-${idx}`,
        targetType: p.accountId !== null ? "account" : "category",
        accountId: p.accountId ?? "",
        categoryId: p.categoryId ?? "",
        amount: p.amount,
        bucket: p.bucket === "need" || p.bucket === "want" ? p.bucket : "",
        memo: p.memo ?? "",
      })),
    );
  }

  function flipDraftSigns() {
    setPostingRows((prev) =>
      prev.map((row) => {
        const normalized = normalizeSignedMoney(row.amount);
        if (!normalized || parsePaise(normalized) === 0n) {
          return row;
        }
        return { ...row, amount: formatPaise(-parsePaise(normalized)) };
      }),
    );
  }

  function getBalancingAmountForRow(targetIndex: number): string | null {
    if (postingRows.length < 2) {
      return null;
    }
    let otherSumPaise = 0n;
    for (let i = 0; i < postingRows.length; i += 1) {
      if (i === targetIndex) {
        continue;
      }
      const norm = normalizeSignedMoney(postingRows[i].amount);
      if (!norm || parsePaise(norm) === 0n) {
        return null;
      }
      otherSumPaise += parsePaise(norm);
    }
    const needed = -otherSumPaise;
    if (needed === 0n) {
      return null;
    }
    return formatPaise(needed);
  }

  function fillBalancingRow(targetIndex: number) {
    const balanced = getBalancingAmountForRow(targetIndex);
    if (!balanced) {
      return;
    }
    setPostingRows((prev) =>
      prev.map((row, idx) => (idx === targetIndex ? { ...row, amount: balanced } : row)),
    );
  }

  function toggleSort(field: EntrySortField) {
    if (sortBy === field) {
      setSortDir((prev) => (prev === "asc" ? "desc" : "asc"));
    } else {
      setSortBy(field);
      setSortDir(field === "date" || field === "amount" ? "desc" : "asc");
    }
    setPage(1);
  }

  async function handleInspectEntryId(entryId: number) {
    const localMatch = entries.find((e) => e.id === entryId);
    if (localMatch) {
      setInspectedEntry(localMatch);
      return;
    }
    try {
      const fetched = await fetchEntry(entryId);
      setInspectedEntry(fetched);
    } catch (err) {
      setActionError(toDisplayErrorMessage(err, `Could not load entry #${entryId}.`));
    }
  }

  function handleExportCsv() {
    if (entries.length === 0) {
      return;
    }
    const csv = buildLedgerCsv(entries, accountById, categoryById);
    const blob = new Blob([csv], { type: "text/csv;charset=utf-8;" });
    const url = URL.createObjectURL(blob);
    const anchor = document.createElement("a");
    anchor.href = url;
    anchor.download = `truetally-ledger-page-${activeDataPage}.csv`;
    document.body.appendChild(anchor);
    anchor.click();
    document.body.removeChild(anchor);
    URL.revokeObjectURL(url);
    setFeedback(`Exported ${entries.length} ledger ${entries.length === 1 ? "entry" : "entries"} to CSV.`);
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

  const selectedFilterAccount =
    accountIdFilter !== "" ? accountById.get(accountIdFilter) : undefined;
  const selectedFilterCategory =
    categoryIdFilter !== "" ? categoryById.get(categoryIdFilter) : undefined;
  const hasAnyFilter =
    accountIdFilter !== "" ||
    categoryIdFilter !== "" ||
    kindFilter !== "" ||
    originFilter !== "" ||
    trimmedSearch !== "" ||
    fromFilter !== "" ||
    toFilter !== "";

  return (
    <div className="tt-reveal flex flex-col gap-6">
      <header className="flex flex-wrap items-start justify-between gap-4">
        <div>
          <h1 className="text-title font-medium text-foreground">Ledger</h1>
          <p className="mt-1 text-sm text-secondary-foreground">
            Inspect balanced double-entry postings, trace entries back to source statements, and record manual adjustments.
          </p>
        </div>

        <div className="flex flex-wrap items-center gap-2">
          <Button
            type="button"
            variant="outline"
            disabled={entries.length === 0}
            onClick={handleExportCsv}
          >
            <Download className="size-icon-sm" aria-hidden="true" />
            Export CSV
          </Button>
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
        </div>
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
            <div>
              <h2 className="text-base font-medium text-foreground">Manual entry</h2>
              {activePresetHint ? (
                <p className="mt-1 text-xs text-muted-foreground">{activePresetHint}</p>
              ) : null}
            </div>
            <div className="flex flex-wrap items-center gap-2">
              <Button
                type="button"
                size="xs"
                variant="outline"
                onClick={flipDraftSigns}
              >
                <ArrowLeftRight className="size-icon-sm" aria-hidden="true" />
                Flip signs
              </Button>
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
          </div>

          <div className="flex flex-wrap items-center gap-2 border-b border-border pb-3">
            <span className="text-xs font-medium text-secondary-foreground">Quick templates:</span>
            {PRESET_TEMPLATES.map((preset) => (
              <Button
                key={preset.id}
                type="button"
                size="xs"
                variant="outline"
                onClick={() => applyPresetTemplate(preset.id)}
              >
                {preset.label}
              </Button>
            ))}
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
                Entry kind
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
            {postingRows.map((row, idx) => {
              const autoBalance = getBalancingAmountForRow(idx);
              return (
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
                      className="mt-1 h-8 w-full rounded-md border border-border bg-input-bg px-2 text-xs text-foreground"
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
                        className="mt-1 h-8 w-full rounded-md border border-border bg-input-bg px-2 text-xs text-foreground"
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
                        className="mt-1 h-8 w-full rounded-md border border-border bg-input-bg px-2 text-xs text-foreground"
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
                    <div className="flex items-center justify-between gap-1">
                      <label className="block text-xs font-medium text-secondary-foreground">
                        Signed amount
                      </label>
                      {autoBalance ? (
                        <button
                          type="button"
                          onClick={() => fillBalancingRow(idx)}
                          className="inline-flex items-center gap-1 text-xs font-medium text-primary hover:underline"
                          title={`Fill ${formatInr(autoBalance)} to balance entry`}
                        >
                          <Scale className="size-icon-sm" aria-hidden="true" />
                          <span>Balance</span>
                        </button>
                      ) : null}
                    </div>
                    <InrMoneyInput
                      size="sm"
                      allowNegative
                      ariaLabel={`Posting ${idx + 1} amount`}
                      value={row.amount}
                      onChange={(next) =>
                        setPostingRows((prev) =>
                          prev.map((r) => (r.key === row.key ? { ...r, amount: next } : r)),
                        )
                      }
                      className="mt-1"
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
                      className="mt-1 h-8 w-full rounded-md border border-border bg-input-bg px-2 text-xs text-foreground"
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
              );
            })}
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

      {/* Ledger summary audit strip */}
      <section aria-label="Ledger summary" className="grid grid-cols-1 gap-4 sm:grid-cols-3">
        <article className="tt-glass-card rounded-xl border border-border p-4">
          <p className="text-xs text-muted-foreground">Matching entries</p>
          <p className="mt-1 text-figure font-medium text-foreground tabular-nums">{totalCount}</p>
          <p className="mt-1 text-xs text-muted-foreground tabular-nums">
            On page: {ledgerSummary.statementCount} statement · {ledgerSummary.manualCount} manual
          </p>
        </article>

        <article className="tt-glass-card rounded-xl border border-border p-4">
          {selectedFilterAccount ? (
            <>
              <p className="text-xs text-muted-foreground">
                {selectedFilterAccount.name} current balance
              </p>
              <p
                className={cn(
                  "mt-1 text-figure font-medium tabular-nums",
                  isNegativeMoney(selectedFilterAccount.balance)
                    ? "text-destructive"
                    : "text-foreground",
                )}
              >
                {formatMoney(selectedFilterAccount.balance, selectedFilterAccount.currency)}
              </p>
              <p className="mt-1 text-xs text-muted-foreground tabular-nums">
                Page net change:{" "}
                {isNegativeMoney(ledgerSummary.scopedNet)
                  ? formatInr(ledgerSummary.scopedNet)
                  : `+${formatInr(ledgerSummary.scopedNet)}`}
              </p>
            </>
          ) : selectedFilterCategory ? (
            <>
              <p className="text-xs text-muted-foreground">
                {selectedFilterCategory.name} page flow
              </p>
              <p className="mt-1 text-figure font-medium text-foreground tabular-nums">
                {formatInr(ledgerSummary.scopedNet)}
              </p>
              <p className="mt-1 text-xs text-muted-foreground">
                Across {entries.length} visible {entries.length === 1 ? "entry" : "entries"}
              </p>
            </>
          ) : (
            <>
              <p className="text-xs text-muted-foreground">Page entry volume</p>
              <p className="mt-1 text-figure font-medium text-foreground tabular-nums">
                {formatInr(ledgerSummary.visibleVolume)}
              </p>
              <p className="mt-1 text-xs text-muted-foreground">
                Total value across {entries.length} visible {entries.length === 1 ? "entry" : "entries"}
              </p>
            </>
          )}
        </article>

        <article className="tt-glass-card flex items-start justify-between gap-3 rounded-xl border border-border p-4">
          <div>
            <p className="text-xs text-muted-foreground">Double-entry invariant</p>
            <p
              className={cn(
                "mt-1 text-base font-medium",
                ledgerSummary.allBalanced ? "text-positive" : "text-destructive",
              )}
            >
              {ledgerSummary.allBalanced ? "Verified ₹0.00 net" : "Unbalanced row detected"}
            </p>
            <p className="mt-1 text-xs text-muted-foreground">
              Every posted entry&apos;s postings sum strictly to zero.
            </p>
          </div>
          <span className="flex size-icon-box shrink-0 items-center justify-center rounded-md bg-positive-soft text-positive">
            <ShieldCheck className="size-icon-sm" strokeWidth={1.5} aria-hidden="true" />
          </span>
        </article>
      </section>

      {/* Filters */}
      <section className="tt-glass-card flex flex-col gap-3 rounded-xl border border-border p-4">
        <div className="grid gap-3 sm:grid-cols-2 lg:grid-cols-7">
          <div className="lg:col-span-2">
            <label htmlFor="ledger-search" className="block text-xs font-medium text-secondary-foreground">
              Search description or memo
            </label>
            <input
              id="ledger-search"
              type="search"
              value={searchFilter}
              onChange={(e) => {
                setLedgerSearch(e.target.value);
                setPage(1);
              }}
              placeholder="Search merchant, note, or memo..."
              className="mt-1 h-nav-row w-full rounded-md border border-input bg-input-bg px-3 text-sm text-foreground"
            />
          </div>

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
                setPage(1);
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
                setPage(1);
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
                setPage(1);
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
            <label htmlFor="ledger-origin" className="block text-xs font-medium text-secondary-foreground">
              Origin
            </label>
            <select
              id="ledger-origin"
              value={originFilter}
              onChange={(e) => {
                setLedgerOrigin(e.target.value as EntryOriginFilter);
                setPage(1);
              }}
              className="mt-1 h-nav-row w-full rounded-md border border-input bg-input-bg px-3 text-sm text-foreground"
            >
              <option value="">All origins</option>
              <option value="derived">From statements</option>
              <option value="manual">Manual only</option>
            </select>
          </div>

          <div className="grid grid-cols-2 gap-2 sm:col-span-2 lg:col-span-1">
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
                  setPage(1);
                }}
                className="mt-1 h-nav-row w-full rounded-md border border-input bg-input-bg px-2 text-xs text-foreground"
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
                  setPage(1);
                }}
                className="mt-1 h-nav-row w-full rounded-md border border-input bg-input-bg px-2 text-xs text-foreground"
              />
            </div>
          </div>
        </div>

        {hasAnyFilter ? (
          <div className="flex justify-end">
            <Button
              type="button"
              variant="ghost"
              size="sm"
              onClick={() => {
                resetLedgerFilters();
                setPage(1);
              }}
            >
              Reset filters
            </Button>
          </div>
        ) : null}
      </section>

      {/* Fixed-height sortable & paginated Ledger table */}
      <section className="tt-glass-card flex flex-col overflow-hidden rounded-xl border border-border">
        <div className="flex flex-wrap items-center justify-between gap-2 border-b border-border bg-surface-raised px-4 py-2 text-xs">
          <span className="font-medium text-secondary-foreground tabular-nums">
            {entriesQuery.isLoading
              ? "Loading ledger entries..."
              : totalCount === 0
                ? "0 entries matching filters"
                : `Showing ${rangeStart}–${rangeEnd} of ${totalCount} ${totalCount === 1 ? "entry" : "entries"}`}
          </span>
          <div className="flex items-center gap-2">
            <label htmlFor="ledger-page-size" className="text-muted-foreground">
              Rows
            </label>
            <select
              id="ledger-page-size"
              value={pageSize}
              onChange={(event) => {
                setPageSize(Number(event.target.value) as 25 | 50 | 100);
                setPage(1);
              }}
              className="h-6 rounded-sm border border-input bg-input-bg px-2 text-xs text-foreground tabular-nums"
            >
              <option value={25}>25</option>
              <option value={50}>50</option>
              <option value={100}>100</option>
            </select>
          </div>
        </div>

        <div className="h-lines-table min-h-lines-table max-h-lines-table overflow-auto tt-rubberband-scroll">
          {entriesQuery.isLoading ? (
            <div className="flex h-full items-center justify-center p-6 text-sm text-muted-foreground">
              Loading ledger entries...
            </div>
          ) : entries.length === 0 ? (
            <div className="flex h-full items-center justify-center p-6 text-sm text-secondary-foreground">
              No entries match the current filters.
            </div>
          ) : (
            <table className="w-full border-collapse text-left text-sm">
              <thead className="sticky top-0 z-10 bg-surface-raised">
                <tr className="h-table-row-dense border-b border-border text-xs text-muted-foreground">
                  <th className="py-2 pl-5 pr-4">
                    <SortableHeader
                      label="Date"
                      active={sortBy === "date"}
                      direction={sortDir}
                      onToggle={() => toggleSort("date")}
                    />
                  </th>
                  <th className="py-2 pr-4">
                    <SortableHeader
                      label="Description & postings"
                      active={sortBy === "description"}
                      direction={sortDir}
                      onToggle={() => toggleSort("description")}
                    />
                  </th>
                  <th className="py-2 pr-4">
                    <SortableHeader
                      label="Kind"
                      active={sortBy === "kind"}
                      direction={sortDir}
                      onToggle={() => toggleSort("kind")}
                    />
                  </th>
                  <th className="py-2 pr-4 text-right">
                    <SortableHeader
                      label="Amount"
                      align="right"
                      active={sortBy === "amount"}
                      direction={sortDir}
                      onToggle={() => toggleSort("amount")}
                    />
                  </th>
                  <th className="py-2 pr-5 text-right font-medium">Action</th>
                </tr>
              </thead>
              <tbody
                className={cn(
                  "divide-y divide-border transition-opacity",
                  entriesQuery.isPlaceholderData && "opacity-60",
                )}
              >
                {entries.map((entry) => {
                  const kindLabel =
                    ENTRY_KIND_FILTERS.find((k) => k.value === entry.kind)?.label ?? entry.kind;
                  const headlineAmount = computeEntryPositiveTotal(entry);
                  return (
                    <tr
                      key={entry.id}
                      onClick={() => setInspectedEntry(entry)}
                      className="tt-transition-action cursor-pointer hover:bg-surface-raised"
                    >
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
                      <td className="py-3 pr-4 align-top text-right font-medium whitespace-nowrap text-foreground tabular-nums">
                        {formatInr(headlineAmount)}
                      </td>
                      <td
                        className="py-3 pr-5 align-top text-right whitespace-nowrap"
                        onClick={(event) => event.stopPropagation()}
                      >
                        <div className="flex justify-end gap-2">
                          <Button
                            type="button"
                            size="sm"
                            variant="ghost"
                            aria-label={`Inspect entry ${entry.id}`}
                            onClick={() => setInspectedEntry(entry)}
                          >
                            <Eye className="size-icon-sm" aria-hidden="true" />
                          </Button>
                          <Button
                            type="button"
                            size="sm"
                            variant="outline"
                            aria-label={`Duplicate entry ${entry.id}`}
                            onClick={() => startDuplicate(entry)}
                          >
                            <Copy className="size-icon-sm" aria-hidden="true" />
                          </Button>
                          <Button
                            type="button"
                            size="sm"
                            variant="outline"
                            onClick={() => startReversal(entry)}
                          >
                            <RotateCcw className="size-icon-sm" aria-hidden="true" />
                            Reverse
                          </Button>
                        </div>
                      </td>
                    </tr>
                  );
                })}
              </tbody>
            </table>
          )}
        </div>

        <TablePagination
          ariaLabel="Ledger pagination"
          page={page}
          totalPages={totalPages}
          isFetching={entriesQuery.isFetching}
          onPageChange={setPage}
        />
      </section>

      <EntryDetailDrawer
        entry={inspectedEntry}
        onClose={() => setInspectedEntry(null)}
        accountsById={accountById}
        categoriesById={categoryById}
        hideOpenInLedger
        onInspectEntryId={(id) => {
          void handleInspectEntryId(id);
        }}
        onOpenSourcePreview={(entry) => {
          if (entry.documentId !== null) {
            setPreviewSource({
              documentId: entry.documentId,
              filename: `Statement #${entry.documentId}`,
              accountId: entry.source?.accountId ?? null,
            });
          }
        }}
        onOpenSourceLine={(entry) => {
          if (entry.source) {
            openAccountDateInReviewLines(entry.source.accountId, entry.entryDate);
            setInspectedEntry(null);
            navigate("/review?tab=lines");
          }
        }}
        onDuplicate={startDuplicate}
        onReverse={startReversal}
      />

      <ImportPreviewDialog
        source={previewSource}
        accounts={accounts}
        onClose={() => setPreviewSource(null)}
      />
    </div>
  );
}
