import { Fragment, useEffect, useMemo, useState } from "react";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import {
  AlertCircle,
  CheckCircle2,
  ChevronLeft,
  ChevronRight,
  ChevronsLeft,
  ChevronsRight,
  Link2,
  Plus,
  Scissors,
  Trash2,
} from "lucide-react";
import {
  bulkLabelLines,
  clearLineLabel,
  fetchAccounts,
  fetchCategories,
  fetchLines,
  setLineLabel,
  type Account,
  type Category,
  type LabelInput,
  type LineItem,
  type LinesPage as LinesPageData,
  type LinesQuery,
  type SplitItem,
} from "@/api/client";
import {
  normalizeQueryMoney,
  serializeSearchClauses,
  useLedgerFilters,
} from "@/app/LedgerFilterContext";
import { LineFilterBar } from "./LineFilterBar";
import { LineSourceInfo } from "./LineSourceInfo";
import { SplitCalculatorBar } from "./SplitCalculatorBar";
import { ImportPreviewDialog, type ImportPreviewSource } from "@/features/import/ImportPreviewDialog";
import { TransferPairingTray } from "@/features/transfers/TransferPairingTray";
import { filterAccountOptions } from "@/lib/accountPickers";
import { GroupedAccountOptions } from "@/lib/GroupedAccountOptions";
import { formatDateOnly } from "@/lib/dates";
import { toDisplayErrorMessage } from "@/lib/errors";
import {
  formatInr,
  formatPaise,
  isValidMoneyString,
  parsePaise,
  subtractMoneyStrings,
  sumMoneyStrings,
} from "@/lib/money";
import { cn } from "@/lib/utils";
import { Button } from "@/ui/button";
import { SortableHeader, type SortDirection } from "@/ui/sortable-header";
import { StatusBadge } from "@/ui/status-badge";

type LabelStateFilter = NonNullable<LinesQuery["labelState"]>;
type LineSortField = NonNullable<LinesQuery["sortBy"]>;
type EditorEntryKind = NonNullable<LabelInput["entryKind"]>;

interface DraftSplitRow {
  key: string;
  targetType: "category" | "account";
  categoryId: number | "";
  accountId: number | "";
  amount: string;
  bucket: "" | "need" | "want";
}

function lineRefId(line: Pick<LineItem, "accountId" | "lineKey">): string {
  return `${line.accountId}:${line.lineKey}`;
}

function buildVisiblePages(currentPage: number, totalPages: number): Array<number | "ellipsis-left" | "ellipsis-right"> {
  if (totalPages <= 7) {
    return Array.from({ length: totalPages }, (_, idx) => idx + 1);
  }
  const pages: Array<number | "ellipsis-left" | "ellipsis-right"> = [1];
  const windowStart = Math.max(2, currentPage - 1);
  const windowEnd = Math.min(totalPages - 1, currentPage + 1);
  if (windowStart > 2) {
    pages.push("ellipsis-left");
  }
  for (let p = windowStart; p <= windowEnd; p += 1) {
    pages.push(p);
  }
  if (windowEnd < totalPages - 1) {
    pages.push("ellipsis-right");
  }
  pages.push(totalPages);
  return pages;
}

function compatibleCategories(
  categories: Category[],
  entryKind: EditorEntryKind,
  direction?: LineItem["direction"],
): Category[] {
  const active = categories.filter((c) => !c.archived);
  switch (entryKind) {
    case "spend":
      return active.filter((c) => c.kind === "expense" || c.kind === "tax");
    case "income":
      return active.filter((c) => c.kind === "income");
    case "refund":
      return active.filter((c) => c.kind === "expense");
    case "transfer":
      return direction === "C" ? active.filter((c) => c.kind === "income") : [];
    default:
      return [];
  }
}

function defaultEntryKindForLine(line: LineItem): EditorEntryKind {
  if (line.entryKind !== "unclassified") {
    return line.entryKind;
  }
  return line.direction === "D" ? "spend" : "income";
}

function defaultCategoryIdForKind(
  categories: Category[],
  kind: EditorEntryKind,
  direction?: LineItem["direction"],
): number | "" {
  const options = compatibleCategories(categories, kind, direction);
  return options[0]?.id ?? "";
}

const ALL_ENTRY_KIND_OPTIONS: Array<{ value: EditorEntryKind; label: string }> = [
  { value: "spend", label: "Spend" },
  { value: "income", label: "Income" },
  { value: "refund", label: "Refund" },
  { value: "transfer", label: "Transfer" },
  { value: "card_payment", label: "Card payment" },
  { value: "investment", label: "Investment" },
  { value: "unclassified", label: "Unclassified" },
];

function entryKindOptionsForLine(line: LineItem): Array<{ value: EditorEntryKind; label: string }> {
  const allowed =
    line.direction === "C"
      ? ALL_ENTRY_KIND_OPTIONS.filter((opt) => opt.value !== "spend")
      : ALL_ENTRY_KIND_OPTIONS.filter((opt) => opt.value !== "income" && opt.value !== "refund");

  if (allowed.some((opt) => opt.value === line.entryKind)) {
    return allowed;
  }

  return ALL_ENTRY_KIND_OPTIONS;
}

function validateKindForDirections(
  entryKind: EditorEntryKind,
  directions: ReadonlyArray<"D" | "C">,
  isBulk: boolean,
): string | null {
  if (entryKind === "spend" && directions.includes("C")) {
    return isBulk
      ? "Money coming in (+) cannot be labelled as Spend. Unselect credit rows, or choose Income, Refund, or Transfer."
      : "Money coming in (+) cannot be labelled as Spend. Choose Income, Refund, Transfer, or Investment instead.";
  }

  if ((entryKind === "income" || entryKind === "refund") && directions.includes("D")) {
    return isBulk
      ? "Money going out (-) cannot be labelled as Income or Refund. Unselect debit rows, or choose Spend or Transfer."
      : "Money going out (-) cannot be labelled as Income or Refund. Choose Spend, Transfer, Card payment, or Investment instead.";
  }

  return null;
}

function getPairingEligibilityError(
  pickedLines: ReadonlyArray<LineItem>,
  moneyLentAccountIds: ReadonlySet<number>,
): string | null {
  if (pickedLines.some((l) => l.entryKind === "unclassified")) {
    return "Classify all selected lines before pairing them.";
  }
  const hasNonLoanPaired = pickedLines.some((l) => {
    const hasLentSplit = l.splits.some(
      (s) => s.accountId !== null && s.accountId !== undefined && moneyLentAccountIds.has(s.accountId),
    );
    return l.transferState === "confirmed" && !hasLentSplit;
  });
  if (hasNonLoanPaired) {
    return "Already-paired lines cannot be paired again (except partial loan splits).";
  }
  return null;
}

function buildFallbackBulkUpdatedLines(
  pickedLines: ReadonlyArray<LineItem>,
  input: LabelInput,
): LineItem[] {
  const kind = input.entryKind ?? "unclassified";
  const isAccountTarget =
    (kind === "transfer" || kind === "investment") && typeof input.targetAccountId === "number";
  return pickedLines.map((line) => ({
    ...line,
    labelSource: "manual",
    ruleId: null,
    entryKind: kind,
    categoryId: input.categoryId ?? null,
    bucket: input.bucket ?? null,
    decideLater: input.decideLater ?? false,
    splits: isAccountTarget
      ? [{ categoryId: null, accountId: input.targetAccountId!, amount: line.amount, bucket: null }]
      : [],
  }));
}

const CHANNEL_LABELS: Record<string, string> = {
  upi: "UPI",
  neft: "NEFT",
  imps: "IMPS",
  rtgs: "RTGS",
  nach: "NACH",
  ach: "ACH",
  atm: "ATM",
  ecs: "ECS",
  rd: "RD",
  card: "Card",
  interest: "Interest",
  charges: "Charges",
  fee: "Fee",
  other: "Other",
};

function formatChannelLabel(channel: string): string {
  return CHANNEL_LABELS[channel.toLowerCase()] ?? channel.replace(/_/g, " ");
}

export function LinesPage({
  initialLabelState = "any",
  embedded = false,
  externalLines,
  emptyMessage,
  onExternalLinesUpdated,
  defaultBulkEntryKind,
  defaultBulkCategoryId,
  defaultBulkBucket,
}: {
  initialLabelState?: LabelStateFilter;
  embedded?: boolean;
  externalLines?: LineItem[];
  emptyMessage?: string;
  onExternalLinesUpdated?: () => void;
  defaultBulkEntryKind?: EditorEntryKind;
  defaultBulkCategoryId?: number | "";
  defaultBulkBucket?: "" | "need" | "want";
} = {}) {
  const isExternal = externalLines !== undefined;
  const queryClient = useQueryClient();
  const {
    filters,
    setAccountIds,
    setFrom,
    setTo,
    setMinAmount,
    setMaxAmount,
    setDirection,
    setSearchClauses,
    resetSharedFilters,
    stagedPairLines,
    toggleStagedPairLine,
    stagePairLines,
    unstagePairLine,
    clearStagedPairLines,
  } = useLedgerFilters();

  const [labelStateFilter, setLabelStateFilter] = useState<LabelStateFilter>(initialLabelState);
  const [filterEntryKind, setFilterEntryKind] = useState<string>("");
  const [filterCategoryId, setFilterCategoryId] = useState<number | "">("");
  const [filterBucket, setFilterBucket] = useState<string>("");
  const [sortBy, setSortBy] = useState<LineSortField>("date");
  const [sortDir, setSortDir] = useState<SortDirection>("desc");
  const [page, setPage] = useState<number>(1);
  const [pageSize, setPageSize] = useState<25 | 50 | 100>(25);
  const [previewSource, setPreviewSource] = useState<ImportPreviewSource | null>(null);

  const [selectedRefs, setSelectedRefs] = useState<Set<string>>(new Set());
  const [bulkEntryKind, setBulkEntryKind] = useState<EditorEntryKind>(
    defaultBulkEntryKind ?? "spend",
  );
  const [bulkCategoryId, setBulkCategoryId] = useState<number | "">(
    defaultBulkCategoryId ?? "",
  );
  const [bulkTargetAccountId, setBulkTargetAccountId] = useState<number | "">("");
  const [bulkBucket, setBulkBucket] = useState<"" | "need" | "want">(
    defaultBulkBucket ?? "",
  );
  const [bulkDecideLater, setBulkDecideLater] = useState(false);
  const [showAllBulkTransferTargets, setShowAllBulkTransferTargets] = useState(false);
  const [lastBulkUpdatedLines, setLastBulkUpdatedLines] = useState<LineItem[]>([]);

  const [editingLine, setEditingLine] = useState<LineItem | null>(null);
  const [editorMode, setEditorMode] = useState<"single" | "split">("single");
  const [editEntryKind, setEditEntryKind] = useState<EditorEntryKind>("spend");
  const [editCategoryId, setEditCategoryId] = useState<number | "">("");
  const [editTargetAccountId, setEditTargetAccountId] = useState<number | "">("");
  const [editBucket, setEditBucket] = useState<"" | "need" | "want">("");
  const [editNote, setEditNote] = useState("");
  const [editDecideLater, setEditDecideLater] = useState(false);
  const [splitRows, setSplitRows] = useState<DraftSplitRow[]>([]);
  const [showAllTransferTargets, setShowAllTransferTargets] = useState(false);

  const [feedback, setFeedback] = useState<string | null>(null);
  const [actionError, setActionError] = useState<string | null>(null);

  const accountsQuery = useQuery({
    queryKey: ["accounts", { includeArchived: true }],
    queryFn: () => fetchAccounts(true),
    retry: false,
  });

  const categoriesQuery = useQuery({
    queryKey: ["categories"],
    queryFn: fetchCategories,
    retry: false,
  });

  const serializedSearchClauses = useMemo(
    () => serializeSearchClauses(filters.searchClauses),
    [filters.searchClauses],
  );

  const normalizedMinAmount = useMemo(
    () => normalizeQueryMoney(filters.minAmount),
    [filters.minAmount],
  );
  const normalizedMaxAmount = useMemo(
    () => normalizeQueryMoney(filters.maxAmount),
    [filters.maxAmount],
  );

  const baseQueryParams: LinesQuery = useMemo(
    () => ({
      accountIds: filters.accountIds.length > 0 ? filters.accountIds.join(",") : undefined,
      from: filters.from || undefined,
      to: filters.to || undefined,
      minAmount: normalizedMinAmount,
      maxAmount: normalizedMaxAmount,
      direction: filters.direction !== "any" ? filters.direction : undefined,
      labelState: labelStateFilter,
      entryKind: (filterEntryKind || undefined) as LinesQuery["entryKind"],
      categoryId: typeof filterCategoryId === "number" ? filterCategoryId : undefined,
      bucket: (filterBucket || undefined) as LinesQuery["bucket"],
      searchClauses: serializedSearchClauses,
      sortBy: sortBy !== "date" || sortDir !== "desc" ? sortBy : undefined,
      sortDir: sortBy !== "date" || sortDir !== "desc" ? sortDir : undefined,
      page,
      limit: pageSize,
    }),
    [
      filters.accountIds,
      filters.from,
      filters.to,
      normalizedMinAmount,
      normalizedMaxAmount,
      filters.direction,
      labelStateFilter,
      filterEntryKind,
      filterCategoryId,
      filterBucket,
      serializedSearchClauses,
      sortBy,
      sortDir,
      page,
      pageSize,
    ],
  );

  const linesQuery = useQuery({
    queryKey: ["lines", baseQueryParams],
    queryFn: () => fetchLines(baseQueryParams),
    enabled: !isExternal,
    placeholderData: (previousData) => previousData,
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

  const visibleAccounts = useMemo(
    () => accounts.filter((a) => a.kind !== "clearing" && !a.archived),
    [accounts],
  );

  const selectedLineAccountIds = useMemo(() => {
    const ids = new Set<number>();
    if (editingLine) {
      for (const split of editingLine.splits) {
        if (typeof split.accountId === "number") {
          ids.add(split.accountId);
        }
      }
    }
    if (typeof editTargetAccountId === "number") {
      ids.add(editTargetAccountId);
    }
    for (const row of splitRows) {
      if (typeof row.accountId === "number") {
        ids.add(row.accountId);
      }
    }
    return ids;
  }, [editingLine, editTargetAccountId, splitRows]);

  const moneyLentAccounts = useMemo(
    () =>
      accounts.filter(
        (a) => a.kind === "money_lent" && (!a.archived || selectedLineAccountIds.has(a.id)),
      ),
    [accounts, selectedLineAccountIds],
  );

  const moneyLentAccountIds = useMemo(
    () => new Set(moneyLentAccounts.map((a) => a.id)),
    [moneyLentAccounts],
  );

  const eligibleTransferTargets = useMemo(
    () =>
      accounts.filter(
        (a) => a.kind !== "clearing" && (!a.archived || selectedLineAccountIds.has(a.id)),
      ),
    [accounts, selectedLineAccountIds],
  );

  const filteredTransferTargets = useMemo(
    () =>
      filterAccountOptions(eligibleTransferTargets, {
        mode: "transfer",
        showAll: showAllTransferTargets,
        transactionDate: editingLine?.postingDate,
        selectedAccountIds: selectedLineAccountIds,
      }),
    [
      eligibleTransferTargets,
      showAllTransferTargets,
      editingLine?.postingDate,
      selectedLineAccountIds,
    ],
  );

  const transferTargetAccounts = filteredTransferTargets.visible;
  const hiddenDepositTransferCount = filteredTransferTargets.hiddenDepositCount;

  useEffect(() => {
    setShowAllTransferTargets(false);
  }, [editingLine?.accountId, editingLine?.lineKey]);

  // Merge first page and any cursor-loaded pages without duplicating by ref key.
  const lines = useMemo(() => {
    if (externalLines !== undefined) {
      if (sortBy === "date" && sortDir === "desc") {
        return externalLines;
      }

      const factor = sortDir === "asc" ? 1 : -1;
      return [...externalLines].sort((a, b) => {
        let cmp = 0;
        switch (sortBy) {
          case "date":
            cmp = a.postingDate.localeCompare(b.postingDate);
            break;
          case "account": {
            const nameA = accountById.get(a.accountId)?.name ?? `#${a.accountId}`;
            const nameB = accountById.get(b.accountId)?.name ?? `#${b.accountId}`;
            cmp = nameA.localeCompare(nameB, undefined, { sensitivity: "base" });
            break;
          }
          case "description":
            cmp = a.description.localeCompare(b.description, undefined, { sensitivity: "base" });
            break;
          case "amount": {
            const valA = a.direction === "D" ? -parsePaise(a.amount) : parsePaise(a.amount);
            const valB = b.direction === "D" ? -parsePaise(b.amount) : parsePaise(b.amount);
            cmp = valA < valB ? -1 : valA > valB ? 1 : 0;
            break;
          }
          case "classification": {
            const catA = a.categoryId !== null ? (categoryById.get(a.categoryId)?.name ?? "") : "";
            const catB = b.categoryId !== null ? (categoryById.get(b.categoryId)?.name ?? "") : "";
            cmp = `${a.entryKind} ${catA}`.localeCompare(`${b.entryKind} ${catB}`, undefined, {
              sensitivity: "base",
            });
            break;
          }
        }
        return cmp !== 0 ? cmp * factor : b.postingDate.localeCompare(a.postingDate);
      });
    }

    return linesQuery.data?.items ?? [];
  }, [
    externalLines,
    sortBy,
    sortDir,
    accountById,
    categoryById,
    linesQuery.data?.items,
  ]);

  const activeDataPage =
    !isExternal && linesQuery.isPlaceholderData && linesQuery.data?.page
      ? linesQuery.data.page
      : page;
  const totalCount = isExternal
    ? lines.length
    : (linesQuery.data?.totalCount ??
      (linesQuery.data?.nextCursor
        ? activeDataPage * pageSize + 1
        : (activeDataPage - 1) * pageSize + lines.length));
  const totalPages = Math.max(1, Math.ceil(totalCount / pageSize));
  const rangeStart = totalCount === 0 ? 0 : (activeDataPage - 1) * pageSize + 1;
  const rangeEnd =
    totalCount === 0 ? 0 : Math.min((activeDataPage - 1) * pageSize + lines.length, totalCount);
  const visiblePages = useMemo(() => buildVisiblePages(page, totalPages), [page, totalPages]);

  useEffect(() => {
    if (!isExternal && !linesQuery.isPlaceholderData && page > totalPages) {
      setPage(totalPages);
    }
  }, [isExternal, linesQuery.isPlaceholderData, page, totalPages]);

  const selectedLines = useMemo(
    () => lines.filter((l) => selectedRefs.has(lineRefId(l))),
    [lines, selectedRefs],
  );

  const singleSelectedAccountId = useMemo(() => {
    if (selectedLines.length === 0) {
      return null;
    }
    const firstId = selectedLines[0].accountId;
    return selectedLines.every((l) => l.accountId === firstId) ? firstId : null;
  }, [selectedLines]);

  const filteredBulkTransferTargets = useMemo(() => {
    const candidates =
      singleSelectedAccountId !== null
        ? visibleAccounts.filter((acc) => acc.id !== singleSelectedAccountId)
        : visibleAccounts;
    const singleDate = selectedLines.length === 1 ? selectedLines[0].postingDate : undefined;
    return filterAccountOptions(candidates, {
      mode: "transfer",
      showAll: showAllBulkTransferTargets,
      transactionDate: singleDate,
      selectedAccountIds: typeof bulkTargetAccountId === "number" ? [bulkTargetAccountId] : [],
    });
  }, [
    visibleAccounts,
    singleSelectedAccountId,
    selectedLines,
    showAllBulkTransferTargets,
    bulkTargetAccountId,
  ]);

  const bulkTransferTargetAccounts = filteredBulkTransferTargets.visible;
  const hiddenBulkDepositCount = filteredBulkTransferTargets.hiddenDepositCount;

  function submitBulkLabel(stageAfter: boolean) {
    const pickedLines = lines.filter((l) => selectedRefs.has(lineRefId(l)));
    if (pickedLines.length === 0) {
      setFeedback(null);
      setActionError("Select at least one line first.");
      return;
    }

    const directionError = validateKindForDirections(
      bulkEntryKind,
      pickedLines.map((l) => l.direction),
      true,
    );
    if (directionError) {
      setFeedback(null);
      setActionError(directionError);
      return;
    }

    const needsCategory =
      bulkEntryKind === "spend" || bulkEntryKind === "income" || bulkEntryKind === "refund";
    if (needsCategory && typeof bulkCategoryId !== "number") {
      setFeedback(null);
      setActionError("Please select a category before applying.");
      return;
    }

    const isAccountTargetKind =
      bulkEntryKind === "transfer" || bulkEntryKind === "investment";
    if (
      isAccountTargetKind &&
      typeof bulkTargetAccountId === "number" &&
      pickedLines.some((l) => l.accountId === bulkTargetAccountId)
    ) {
      setFeedback(null);
      setActionError(
        "Target account cannot be the same as a selected transaction's own account. Unselect lines from that account or choose Transfers in transit.",
      );
      return;
    }

    if (stageAfter) {
      if (bulkEntryKind === "unclassified") {
        setFeedback(null);
        setActionError("Choose a classification before staging lines to pair.");
        return;
      }

      const hasNonLoanPaired = pickedLines.some((l) => {
        const hasLentSplit = l.splits.some(
          (s) => s.accountId !== null && s.accountId !== undefined && moneyLentAccountIds.has(s.accountId),
        );
        return l.transferState === "confirmed" && !hasLentSplit;
      });
      if (hasNonLoanPaired) {
        setFeedback(null);
        setActionError("Already-paired lines cannot be paired again (except partial loan splits).");
        return;
      }
    }

    const refs = pickedLines.map((l) => ({ accountId: l.accountId, lineKey: l.lineKey }));
    const cat =
      typeof bulkCategoryId === "number" ? categoryById.get(bulkCategoryId) : undefined;
    const label: LabelInput = {
      entryKind: bulkEntryKind,
      categoryId: bulkCategories.length > 0 && typeof bulkCategoryId === "number" ? bulkCategoryId : null,
      targetAccountId:
        isAccountTargetKind && typeof bulkTargetAccountId === "number"
          ? bulkTargetAccountId
          : null,
      bucket: cat?.kind === "expense" && bulkBucket !== "" ? bulkBucket : null,
      decideLater: bulkDecideLater,
    };
    bulkLabelMutation.mutate({ refs, input: label, pickedLines, stageAfter });
  }

  function toggleSort(field: LineSortField) {
    if (sortBy === field) {
      setSortDir((prev) => (prev === "asc" ? "desc" : "asc"));
    } else {
      setSortBy(field);
      setSortDir(field === "date" || field === "amount" ? "desc" : "asc");
    }
    if (!isExternal) {
      clearPagingAndSelection();
    }
  }

  const bulkCategories = useMemo(
    () => compatibleCategories(categories, bulkEntryKind),
    [categories, bulkEntryKind],
  );

  useEffect(() => {
    if (defaultBulkEntryKind !== undefined) {
      setBulkEntryKind(defaultBulkEntryKind);
    }
  }, [defaultBulkEntryKind]);

  useEffect(() => {
    if (defaultBulkCategoryId !== undefined) {
      setBulkCategoryId(defaultBulkCategoryId);
    }
  }, [defaultBulkCategoryId]);

  useEffect(() => {
    if (defaultBulkBucket !== undefined) {
      setBulkBucket(defaultBulkBucket);
    }
  }, [defaultBulkBucket]);

  useEffect(() => {
    if (bulkCategories.length === 0) {
      setBulkCategoryId("");
    } else if (bulkCategoryId === "" || !bulkCategories.some((c) => c.id === bulkCategoryId)) {
      const preferred =
        defaultBulkCategoryId !== undefined &&
        defaultBulkCategoryId !== "" &&
        bulkCategories.some((c) => c.id === defaultBulkCategoryId)
          ? defaultBulkCategoryId
          : bulkCategories[0].id;
      setBulkCategoryId(preferred);
    }
  }, [bulkCategories, bulkCategoryId, defaultBulkCategoryId]);

  const editCategories = useMemo(
    () => compatibleCategories(categories, editEntryKind, editingLine?.direction),
    [categories, editEntryKind, editingLine?.direction],
  );

  function openEditor(line: LineItem, initialMode?: "single" | "split") {
    if (editingLine && lineRefId(editingLine) === lineRefId(line) && initialMode === undefined) {
      setEditingLine(null);
      return;
    }

    const kind = defaultEntryKindForLine(line);
    const hasSingleAccountTransferSplit =
      (kind === "transfer" || kind === "investment") &&
      line.splits.length === 1 &&
      line.splits[0].accountId !== null;
    const hasMultiSplit =
      line.splits.length > 1 || (line.splits.length === 1 && !hasSingleAccountTransferSplit);
    const mode = initialMode ?? (hasMultiSplit ? "split" : "single");

    setEditingLine(line);
    setEditorMode(mode);
    setEditEntryKind(kind);
    setEditCategoryId(line.categoryId ?? defaultCategoryIdForKind(categories, kind, line.direction));
    setEditTargetAccountId(
      hasSingleAccountTransferSplit ? (line.splits[0].accountId ?? "") : "",
    );
    setEditBucket(
      line.bucket === "need" || line.bucket === "want" ? line.bucket : "",
    );
    setEditNote(line.note ?? "");
    setEditDecideLater(line.decideLater);
    setActionError(null);

    if (line.splits.length > 0) {
      setSplitRows(
        line.splits.map((s, idx) => ({
          key: `split-${idx}`,
          targetType: s.accountId ? "account" : "category",
          categoryId: s.categoryId ?? "",
          accountId: s.accountId ?? "",
          amount: s.amount,
          bucket: s.bucket === "need" || s.bucket === "want" ? s.bucket : "",
        })),
      );
    } else {
      const firstCatId = line.categoryId ?? defaultCategoryIdForKind(categories, kind, line.direction);
      setSplitRows([
        {
          key: "split-0",
          targetType: "category",
          categoryId: firstCatId,
          accountId: "",
          amount: line.amount,
          bucket: "",
        },
        {
          key: "split-1",
          targetType: "category",
          categoryId: "",
          accountId: "",
          amount: "0.00",
          bucket: "",
        },
      ]);
    }
  }

  function clearPagingAndSelection() {
    setPage(1);
    setSelectedRefs(new Set());
    setLastBulkUpdatedLines([]);
  }

  function resetFilters() {
    resetSharedFilters();
    setLabelStateFilter(initialLabelState);
    setFilterEntryKind("");
    setFilterCategoryId("");
    setFilterBucket("");
    clearPagingAndSelection();
  }

  function invalidateAfterMutation() {
    void queryClient.invalidateQueries({ queryKey: ["lines"] });
    void queryClient.invalidateQueries({ queryKey: ["spending"] });
    void queryClient.invalidateQueries({ queryKey: ["accounts"] });
    void queryClient.invalidateQueries({ queryKey: ["unknown-payees"] });
    onExternalLinesUpdated?.();
  }

  const saveLabelMutation = useMutation({
    mutationFn: ({ accountId, lineKey, input }: {
      accountId: number;
      lineKey: string;
      input: LabelInput;
    }) => setLineLabel(accountId, lineKey, input),
    onMutate: () => {
      setActionError(null);
      setFeedback(null);
    },
    onSuccess: (updated) => {
      setEditingLine(null);
      setFeedback(`Saved label for ${formatDateOnly(updated.postingDate)} (${formatInr(updated.amount)}).`);
      invalidateAfterMutation();
    },
    onError: (err) => {
      setActionError(toDisplayErrorMessage(err, "Could not save label."));
    },
  });

  const clearLabelMutation = useMutation({
    mutationFn: ({ accountId, lineKey }: { accountId: number; lineKey: string }) =>
      clearLineLabel(accountId, lineKey),
    onMutate: () => {
      setActionError(null);
      setFeedback(null);
    },
    onSuccess: () => {
      if (editingLine) {
        setEditingLine(null);
      }
      setFeedback("Cleared manual label; line returned to Unclassified.");
      invalidateAfterMutation();
    },
    onError: (err) => {
      setActionError(toDisplayErrorMessage(err, "Could not clear label."));
    },
  });

  const bulkLabelMutation = useMutation({
    mutationFn: ({ refs, input }: {
      refs: Array<{ accountId: number; lineKey: string }>;
      input: LabelInput;
      pickedLines: LineItem[];
      stageAfter: boolean;
    }) => bulkLabelLines(refs, input),
    onMutate: () => {
      setActionError(null);
      setFeedback(null);
      setLastBulkUpdatedLines([]);
    },
    onSuccess: (result, variables) => {
      const updatedLines =
        result.items && result.items.length > 0
          ? result.items
          : buildFallbackBulkUpdatedLines(variables.pickedLines, variables.input);

      if (variables.stageAfter) {
        stagePairLines(updatedLines);
        setSelectedRefs(new Set());
        setLastBulkUpdatedLines([]);
        setFeedback(`Updated ${result.updated} line(s) and staged them in the pairing tray.`);
      } else if (labelStateFilter === "unlabelled" && !isExternal) {
        setSelectedRefs(new Set());
        setLastBulkUpdatedLines(updatedLines);
        setFeedback(`Updated ${result.updated} line(s).`);
      } else {
        if (!isExternal) {
          const updatedByRef = new Map(updatedLines.map((l) => [lineRefId(l), l]));
          queryClient.setQueryData<LinesPageData>(["lines", baseQueryParams], (prev) =>
            prev
              ? {
                  ...prev,
                  items: prev.items.map((item) => updatedByRef.get(lineRefId(item)) ?? item),
                }
              : prev,
          );
        }
        setLastBulkUpdatedLines([]);
        setFeedback(`Updated ${result.updated} line(s).`);
      }
      invalidateAfterMutation();
    },
    onError: (err) => {
      setActionError(toDisplayErrorMessage(err, "Could not bulk-label selected lines."));
    },
  });

  const splitSummary = useMemo(() => {
    if (!editingLine) {
      return null;
    }

    const allValidFormat =
      splitRows.length > 0 &&
      splitRows.every((r) => isValidMoneyString(r.amount) && parsePaise(r.amount) > 0n);

    const validAmounts = splitRows
      .filter((r) => isValidMoneyString(r.amount) && parsePaise(r.amount) > 0n)
      .map((r) => r.amount);

    const allocated = validAmounts.length > 0 ? sumMoneyStrings(validAmounts) : "0.00";
    const remaining = subtractMoneyStrings(editingLine.amount, allocated);
    const matchesExact = allValidFormat && remaining === "0.00";

    return {
      allocated,
      remaining,
      matchesExact,
      allValidFormat,
    };
  }, [editingLine, splitRows]);

  function handleSaveSingle() {
    if (!editingLine) {
      return;
    }

    const directionError = validateKindForDirections(editEntryKind, [editingLine.direction], false);
    if (directionError) {
      setActionError(directionError);
      return;
    }

    const isAccountTargetKind =
      editEntryKind === "transfer" || editEntryKind === "investment";
    if (isAccountTargetKind && typeof editTargetAccountId === "number") {
      saveLabelMutation.mutate({
        accountId: editingLine.accountId,
        lineKey: editingLine.lineKey,
        input: {
          entryKind: editEntryKind,
          note: editNote.trim() || null,
          decideLater: editDecideLater,
          splits: [
            {
              categoryId: null,
              accountId: editTargetAccountId,
              amount: editingLine.amount,
              bucket: null,
            },
          ],
        },
      });
      return;
    }

    const needsCategory =
      editEntryKind === "spend" || editEntryKind === "income" || editEntryKind === "refund";
    if (needsCategory && typeof editCategoryId !== "number") {
      setActionError("Please select a category.");
      return;
    }

    const selectedCategory =
      typeof editCategoryId === "number" ? categoryById.get(editCategoryId) : undefined;

    const payload: LabelInput = {
      entryKind: editEntryKind,
      categoryId: needsCategory && typeof editCategoryId === "number" ? editCategoryId : null,
      bucket:
        selectedCategory?.kind === "expense" && editBucket !== ""
          ? editBucket
          : null,
      note: editNote.trim() || null,
      decideLater: editDecideLater,
    };

    saveLabelMutation.mutate({
      accountId: editingLine.accountId,
      lineKey: editingLine.lineKey,
      input: payload,
    });
  }

  function handleSaveSplits() {
    if (!editingLine) {
      return;
    }

    const directionError = validateKindForDirections(editEntryKind, [editingLine.direction], false);
    if (directionError) {
      setActionError(directionError);
      return;
    }

    for (const row of splitRows) {
      if (row.targetType === "category" && typeof row.categoryId !== "number") {
        setActionError("Choose a category for every category split row.");
        return;
      }
      if (row.targetType === "account" && typeof row.accountId !== "number") {
        setActionError("Choose an account for every account split row.");
        return;
      }
    }

    const splits: SplitItem[] = splitRows.map((row) => {
      const cat =
        row.targetType === "category" && typeof row.categoryId === "number"
          ? categoryById.get(row.categoryId)
          : undefined;

      return {
        categoryId:
          row.targetType === "category" && typeof row.categoryId === "number"
            ? row.categoryId
            : null,
        accountId:
          row.targetType === "account" && typeof row.accountId === "number"
            ? row.accountId
            : null,
        amount: row.amount.trim(),
        bucket: cat?.kind === "expense" && row.bucket !== "" ? row.bucket : null,
      };
    });

    saveLabelMutation.mutate({
      accountId: editingLine.accountId,
      lineKey: editingLine.lineKey,
      input: {
        entryKind: editEntryKind,
        note: editNote.trim() || null,
        decideLater: editDecideLater,
        splits,
      },
    });
  }

  const inlineEditorPanel = editingLine ? (
    <div
      role="region"
      aria-label="Edit line label"
      className="rounded-md border border-primary bg-surface-raised p-4"
    >
      <div className="flex flex-wrap items-start justify-between gap-3">
        <div>
          <h2 className="text-sm font-medium text-foreground">
            {editingLine.description}
          </h2>
          <p className="mt-0.5 text-xs text-muted-foreground tabular-nums">
            {formatDateOnly(editingLine.postingDate)} ·{" "}
            {accountById.get(editingLine.accountId)?.name ?? `Account #${editingLine.accountId}`} ·{" "}
            {editingLine.direction === "D" ? "-" : "+"}
            {formatInr(editingLine.amount)}
          </p>
        </div>

        <div className="flex gap-2">
          <Button
            type="button"
            size="sm"
            variant={editorMode === "single" ? "default" : "outline"}
            onClick={() => setEditorMode("single")}
          >
            Single label
          </Button>
          <Button
            type="button"
            size="sm"
            variant={editorMode === "split" ? "default" : "outline"}
            onClick={() => setEditorMode("split")}
          >
            <Scissors className="h-icon-sm w-icon-sm" aria-hidden="true" />
            Split line
          </Button>
        </div>
      </div>

      <div className="mt-4 flex flex-col gap-4">
        <div className="grid grid-cols-1 gap-3 sm:grid-cols-3">
          <div className="flex flex-col gap-1">
            <label htmlFor="edit-entry-kind" className="text-xs font-medium text-secondary-foreground">
              Entry kind
            </label>
            <select
              id="edit-entry-kind"
              value={editEntryKind}
              onChange={(event) => {
                const nextKind = event.target.value as EditorEntryKind;
                setEditEntryKind(nextKind);
                setEditCategoryId(defaultCategoryIdForKind(categories, nextKind, editingLine.direction));
                if (nextKind !== "transfer" && nextKind !== "investment") {
                  setEditTargetAccountId("");
                }
              }}
              className="h-nav-row rounded-md border border-input bg-card px-3 text-sm text-foreground"
            >
              {entryKindOptionsForLine(editingLine).map((opt) => (
                <option key={opt.value} value={opt.value}>
                  {opt.label}
                </option>
              ))}
            </select>
          </div>

          {editorMode === "single" && editEntryKind !== "transfer" && editCategories.length > 0 ? (
            <div className="flex flex-col gap-1">
              <label htmlFor="edit-category" className="text-xs font-medium text-secondary-foreground">
                Category
              </label>
              <select
                id="edit-category"
                value={editCategoryId}
                onChange={(event) =>
                  setEditCategoryId(event.target.value ? Number(event.target.value) : "")
                }
                className="h-nav-row rounded-md border border-input bg-card px-3 text-sm text-foreground"
              >
                <option value="">Select category...</option>
                {editCategories.map((cat) => (
                  <option key={cat.id} value={cat.id}>
                    {cat.name}
                  </option>
                ))}
              </select>
            </div>
          ) : null}

          {editorMode === "single" &&
          (editEntryKind === "transfer" || editEntryKind === "investment") ? (
            <div className="flex flex-col gap-1">
              <div className="flex items-center justify-between gap-2">
                <label htmlFor="edit-target-account" className="text-xs font-medium text-secondary-foreground">
                  Target account (optional)
                </label>
                {hiddenDepositTransferCount > 0 ? (
                  <button
                    type="button"
                    onClick={() => setShowAllTransferTargets((prev) => !prev)}
                    className="text-xs font-medium text-primary underline"
                  >
                    {showAllTransferTargets ? "Hide inactive FDs" : "Show all accounts"}
                  </button>
                ) : null}
              </div>
              <select
                id="edit-target-account"
                value={editTargetAccountId}
                onChange={(event) =>
                  setEditTargetAccountId(event.target.value ? Number(event.target.value) : "")
                }
                className="h-nav-row rounded-md border border-input bg-card px-3 text-sm text-foreground"
              >
                <option value="">Transfers in transit (default)</option>
                <GroupedAccountOptions
                  accounts={transferTargetAccounts.filter((acc) => acc.id !== editingLine.accountId)}
                  formatRegularLabel={(acc) =>
                    acc.archived ? `${acc.name} (archived)` : `${acc.name} (${acc.kind})`
                  }
                />
              </select>
            </div>
          ) : null}

          {editorMode === "single" &&
          (editEntryKind === "spend" || editEntryKind === "refund") &&
          typeof editCategoryId === "number" &&
          categoryById.get(editCategoryId)?.kind === "expense" ? (
            <div className="flex flex-col gap-1">
              <label htmlFor="edit-bucket" className="text-xs font-medium text-secondary-foreground">
                Bucket
              </label>
              <select
                id="edit-bucket"
                value={editBucket}
                onChange={(event) => setEditBucket(event.target.value as "" | "need" | "want")}
                className="h-nav-row rounded-md border border-input bg-card px-3 text-sm text-foreground"
              >
                <option value="">
                  Category default ({categoryById.get(editCategoryId)?.defaultBucket})
                </option>
                <option value="need">Need</option>
                <option value="want">Want</option>
              </select>
            </div>
          ) : null}
        </div>

        {editorMode === "split" ? (
          <div className="flex flex-col gap-3 rounded-md border border-border bg-card p-4">
            <div className="flex flex-wrap items-center justify-between gap-2">
              <span className="text-xs font-medium text-foreground">
                Split rows (line total: {formatInr(editingLine.amount)})
              </span>
              <div className="flex flex-wrap items-center gap-2">
                {hiddenDepositTransferCount > 0 &&
                editEntryKind !== "spend" &&
                splitRows.some((r) => r.targetType === "account") ? (
                  <button
                    type="button"
                    onClick={() => setShowAllTransferTargets((prev) => !prev)}
                    className="text-xs font-medium text-primary underline"
                  >
                    {showAllTransferTargets ? "Hide inactive FDs" : "Show all accounts"}
                  </button>
                ) : null}
                <Button
                type="button"
                size="xs"
                variant="outline"
                onClick={() => {
                  const nextAmount =
                    splitSummary && parsePaise(splitSummary.remaining) > 0n
                      ? splitSummary.remaining
                      : "0.00";
                  setSplitRows((prev) => [
                    ...prev,
                    {
                      key: `split-${Date.now()}-${prev.length}`,
                      targetType: "category",
                      categoryId: defaultCategoryIdForKind(
                        categories,
                        editEntryKind,
                        editingLine.direction,
                      ),
                      accountId: "",
                      amount: nextAmount,
                      bucket: "",
                    },
                  ]);
                }}
              >
                <Plus className="h-icon-sm w-icon-sm" aria-hidden="true" />
                Add split row
              </Button>
              </div>
            </div>

            <SplitCalculatorBar
              mode="fixed"
              totalPaise={parsePaise(editingLine.amount)}
              rowCount={splitRows.length}
              onApplyValues={(values) => {
                setSplitRows((prev) =>
                  prev.map((row, idx) => ({
                    ...row,
                    amount: values[idx] ?? row.amount,
                  })),
                );
              }}
            />

            {splitRows.map((row, idx) => (
              <div key={row.key} className="grid grid-cols-1 gap-2 sm:grid-cols-5">
                <select
                  aria-label={`Split ${idx + 1} target type`}
                  value={row.targetType}
                  onChange={(event) => {
                    const targetType = event.target.value as "category" | "account";
                    setSplitRows((prev) =>
                      prev.map((r) =>
                        r.key === row.key
                          ? {
                              ...r,
                              targetType,
                              categoryId:
                                targetType === "category"
                                  ? defaultCategoryIdForKind(
                                      categories,
                                      editEntryKind,
                                      editingLine.direction,
                                    )
                                  : "",
                              accountId:
                                targetType === "account"
                                  ? (editEntryKind === "spend"
                                      ? moneyLentAccounts[0]?.id
                                      : transferTargetAccounts[0]?.id) ?? ""
                                  : "",
                            }
                          : r,
                      ),
                    );
                  }}
                  className="h-8 rounded-md border border-input bg-card px-2 text-xs text-foreground"
                >
                  <option value="category">Category</option>
                  <option value="account">Account</option>
                </select>

                {row.targetType === "category" ? (
                  <select
                    aria-label={`Split ${idx + 1} category`}
                    value={row.categoryId}
                    onChange={(event) => {
                      const categoryId = event.target.value ? Number(event.target.value) : "";
                      setSplitRows((prev) =>
                        prev.map((r) => (r.key === row.key ? { ...r, categoryId } : r)),
                      );
                    }}
                    className="h-8 rounded-md border border-input bg-card px-2 text-xs text-foreground sm:col-span-2"
                  >
                    <option value="">Select category...</option>
                    {editCategories.map((cat) => (
                      <option key={cat.id} value={cat.id}>
                        {cat.name}
                      </option>
                    ))}
                  </select>
                ) : (
                  <select
                    aria-label={`Split ${idx + 1} account`}
                    value={row.accountId}
                    onChange={(event) => {
                      const accountId = event.target.value ? Number(event.target.value) : "";
                      setSplitRows((prev) =>
                        prev.map((r) => (r.key === row.key ? { ...r, accountId } : r)),
                      );
                    }}
                    className="h-8 rounded-md border border-input bg-card px-2 text-xs text-foreground sm:col-span-2"
                  >
                    <option value="">Select account...</option>
                    {editEntryKind === "spend" ? (
                      <GroupedAccountOptions
                        accounts={moneyLentAccounts}
                        loanGroupPrefix=""
                      />
                    ) : (
                      <GroupedAccountOptions
                        accounts={transferTargetAccounts}
                        formatRegularLabel={(acc) =>
                          acc.archived ? `${acc.name} (archived)` : `${acc.name} (${acc.kind})`
                        }
                      />
                    )}
                  </select>
                )}

                <input
                  aria-label={`Split ${idx + 1} amount`}
                  type="text"
                  inputMode="decimal"
                  value={row.amount}
                  onChange={(event) => {
                    const amount = event.target.value;
                    setSplitRows((prev) =>
                      prev.map((r) => (r.key === row.key ? { ...r, amount } : r)),
                    );
                  }}
                  className="h-8 rounded-md border border-input bg-card px-2 text-xs text-foreground tabular-nums"
                />

                <div className="flex items-center justify-between gap-1">
                  <select
                    aria-label={`Split ${idx + 1} bucket`}
                    value={row.bucket}
                    disabled={row.targetType !== "category"}
                    onChange={(event) => {
                      const bucket = event.target.value as "" | "need" | "want";
                      setSplitRows((prev) =>
                        prev.map((r) => (r.key === row.key ? { ...r, bucket } : r)),
                      );
                    }}
                    className="h-8 w-full rounded-md border border-input bg-card px-2 text-xs text-foreground disabled:opacity-50"
                  >
                    <option value="">Default</option>
                    <option value="need">Need</option>
                    <option value="want">Want</option>
                  </select>

                  <Button
                    type="button"
                    size="xs"
                    variant="ghost"
                    aria-label={`Remove split ${idx + 1}`}
                    disabled={splitRows.length <= 1}
                    onClick={() =>
                      setSplitRows((prev) => prev.filter((r) => r.key !== row.key))
                    }
                  >
                    <Trash2 className="h-icon-sm w-icon-sm" aria-hidden="true" />
                  </Button>
                </div>
              </div>
            ))}

            {splitSummary ? (
              <p
                className={cn(
                  "text-xs font-medium tabular-nums",
                  splitSummary.matchesExact ? "text-positive" : "text-destructive",
                )}
              >
                Allocated {formatInr(splitSummary.allocated)} of {formatInr(editingLine.amount)} ·
                Remaining{" "}
                {isValidMoneyString(splitSummary.remaining)
                  ? formatInr(splitSummary.remaining)
                  : formatPaise(0n)}
                {!splitSummary.matchesExact
                  ? " (splits must sum exactly to the line amount)"
                  : ""}
              </p>
            ) : null}
          </div>
        ) : null}

        <div className="grid grid-cols-1 gap-3 sm:grid-cols-2">
          <div className="flex flex-col gap-1">
            <label htmlFor="edit-note" className="text-xs font-medium text-secondary-foreground">
              Note (optional)
            </label>
            <input
              id="edit-note"
              type="text"
              maxLength={400}
              value={editNote}
              onChange={(event) => setEditNote(event.target.value)}
              className="h-nav-row rounded-md border border-input bg-card px-3 text-sm text-foreground"
            />
          </div>

          <label className="flex items-center gap-2 self-end pb-2 text-sm text-foreground">
            <input
              type="checkbox"
              checked={editDecideLater}
              onChange={(event) => setEditDecideLater(event.target.checked)}
            />
            Decide later
          </label>
        </div>

        <div className="flex flex-wrap items-center justify-between gap-3 border-t border-border pt-3">
          <div className="flex gap-2">
            {editorMode === "single" ? (
              <Button
                type="button"
                disabled={saveLabelMutation.isPending}
                onClick={handleSaveSingle}
              >
                {saveLabelMutation.isPending ? "Saving..." : "Save label"}
              </Button>
            ) : (
              <Button
                type="button"
                disabled={saveLabelMutation.isPending || !(splitSummary?.matchesExact ?? false)}
                onClick={handleSaveSplits}
              >
                {saveLabelMutation.isPending ? "Saving..." : "Save splits"}
              </Button>
            )}

            <Button type="button" variant="outline" onClick={() => setEditingLine(null)}>
              Cancel
            </Button>
          </div>

          {editingLine.labelSource === "manual" ? (
            <Button
              type="button"
              variant="ghost"
              disabled={clearLabelMutation.isPending}
              onClick={() =>
                clearLabelMutation.mutate({
                  accountId: editingLine.accountId,
                  lineKey: editingLine.lineKey,
                })
              }
            >
              Clear manual label
            </Button>
          ) : null}
        </div>
      </div>
    </div>
  ) : null;

  const allVisibleSelected =
    lines.length > 0 && lines.every((l) => selectedRefs.has(lineRefId(l)));

  return (
    <div className={cn(!embedded && "tt-reveal", "flex flex-col gap-6")}>
      {!embedded ? (
        <header>
          <h1 className="text-title font-medium text-foreground">Lines &amp; labelling</h1>
          <p className="mt-1 text-sm text-secondary-foreground">
            Filter statement rows, assign categories or splits, and batch-label matching transactions.
          </p>
        </header>
      ) : null}

      <div className={cn(!isExternal && "flex flex-col gap-5 xl:flex-row xl:items-start")}>
        {!isExternal ? (
          <LineFilterBar
            layout="sidebar"
            accounts={visibleAccounts}
            accountIds={filters.accountIds}
            onAccountIdsChange={(ids) => {
              setAccountIds(ids);
              clearPagingAndSelection();
            }}
            from={filters.from}
            onFromChange={(value) => {
              setFrom(value);
              clearPagingAndSelection();
            }}
            to={filters.to}
            onToChange={(value) => {
              setTo(value);
              clearPagingAndSelection();
            }}
            minAmount={filters.minAmount}
            onMinAmountChange={(value) => {
              setMinAmount(value);
              clearPagingAndSelection();
            }}
            maxAmount={filters.maxAmount}
            onMaxAmountChange={(value) => {
              setMaxAmount(value);
              clearPagingAndSelection();
            }}
            direction={filters.direction}
            onDirectionChange={(value) => {
              setDirection(value);
              clearPagingAndSelection();
            }}
            searchClauses={filters.searchClauses}
            onSearchClausesChange={(clauses) => {
              setSearchClauses(clauses);
              clearPagingAndSelection();
            }}
            onReset={resetFilters}
            showLabelState
            labelState={labelStateFilter}
            onLabelStateChange={(value) => {
              setLabelStateFilter(value);
              clearPagingAndSelection();
            }}
            showClassification
            categories={categories}
            entryKind={filterEntryKind}
            onEntryKindChange={(value) => {
              setFilterEntryKind(value);
              if (value !== "" && value !== "unclassified" && labelStateFilter === "unlabelled") {
                setLabelStateFilter("any");
              }
              clearPagingAndSelection();
            }}
            categoryId={filterCategoryId}
            onCategoryIdChange={(value) => {
              setFilterCategoryId(value);
              if (value !== "" && labelStateFilter === "unlabelled") {
                setLabelStateFilter("any");
              }
              clearPagingAndSelection();
            }}
            bucket={filterBucket}
            onBucketChange={(value) => {
              setFilterBucket(value);
              if (value !== "" && labelStateFilter === "unlabelled") {
                setLabelStateFilter("any");
              }
              clearPagingAndSelection();
            }}
          />
        ) : null}

        <div className="flex min-w-0 flex-1 flex-col gap-4">
          {actionError ? (
        <div
          role="alert"
          className="flex items-start gap-2 rounded-lg border border-destructive bg-destructive-soft p-4 text-sm text-destructive"
        >
          <AlertCircle className="mt-0.5 h-icon-sm w-icon-sm shrink-0" aria-hidden="true" />
          <p>{actionError}</p>
        </div>
      ) : null}

      {feedback ? (
        <div
          role="status"
          className="flex flex-wrap items-center justify-between gap-3 rounded-lg border border-positive bg-positive-soft p-4 text-sm text-positive"
        >
          <div className="flex items-center gap-2">
            <CheckCircle2 className="h-icon-sm w-icon-sm shrink-0" aria-hidden="true" />
            <p>{feedback}</p>
          </div>
          {!isExternal && lastBulkUpdatedLines.length > 0 ? (
            <div className="flex flex-wrap items-center gap-2">
              {getPairingEligibilityError(lastBulkUpdatedLines, moneyLentAccountIds) === null ? (
                <Button
                  type="button"
                  size="sm"
                  variant="outline"
                  onClick={() => {
                    stagePairLines(lastBulkUpdatedLines);
                    const count = lastBulkUpdatedLines.length;
                    setLastBulkUpdatedLines([]);
                    setFeedback(`Staged ${count} line(s) in the pairing tray.`);
                  }}
                >
                  <Link2 className="size-icon-sm" aria-hidden="true" />
                  Stage to pair
                </Button>
              ) : null}
              <Button
                type="button"
                size="sm"
                variant="outline"
                onClick={() => {
                  const refsToRestore = new Set(lastBulkUpdatedLines.map(lineRefId));
                  setLabelStateFilter("any");
                  setPage(1);
                  setSelectedRefs(refsToRestore);
                  setLastBulkUpdatedLines([]);
                }}
              >
                Show in Any
              </Button>
            </div>
          ) : null}
        </div>
      ) : null}

      {!isExternal ? (
        <TransferPairingTray
          stagedLines={stagedPairLines}
          accounts={accounts}
          onRemoveLine={unstagePairLine}
          onClear={clearStagedPairLines}
          onSuccess={(msg) => {
            setActionError(null);
            setFeedback(msg);
          }}
          onError={(msg) => {
            setFeedback(null);
            setActionError(msg);
          }}
        />
      ) : null}

      {selectedRefs.size > 0 ? (
        <section
          aria-label="Bulk label selected lines"
          className="tt-glass-card flex flex-wrap items-end gap-3 rounded-xl border border-border p-3"
        >
          <div className="flex items-center gap-2 self-center">
            <span className="text-sm font-medium text-foreground">
              {selectedRefs.size} selected
            </span>
            <Button
              type="button"
              size="xs"
              variant="ghost"
              onClick={() => setSelectedRefs(new Set())}
            >
              Clear selection
            </Button>
          </div>

          <div className="flex flex-col gap-1">
            <label htmlFor="bulk-kind" className="text-xs text-secondary-foreground">
              Entry kind
            </label>
            <select
              id="bulk-kind"
              value={bulkEntryKind}
              onChange={(event) => {
                const nextKind = event.target.value as EditorEntryKind;
                setBulkEntryKind(nextKind);
                if (nextKind !== "transfer" && nextKind !== "investment") {
                  setBulkTargetAccountId("");
                  setShowAllBulkTransferTargets(false);
                }
              }}
              className="h-8 rounded-md border border-input bg-input-bg px-2 text-xs text-foreground"
            >
              <option value="spend">Spend</option>
              <option value="income">Income</option>
              <option value="refund">Refund</option>
              <option value="transfer">Transfer</option>
              <option value="card_payment">Card payment</option>
              <option value="investment">Investment</option>
              <option value="unclassified">Unclassified</option>
            </select>
          </div>

          {bulkCategories.length > 0 ? (
            <div className="flex flex-col gap-1">
              <label htmlFor="bulk-category" className="text-xs text-secondary-foreground">
                Category
              </label>
              <select
                id="bulk-category"
                value={bulkCategoryId}
                onChange={(event) =>
                  setBulkCategoryId(event.target.value ? Number(event.target.value) : "")
                }
                className="h-8 rounded-md border border-input bg-input-bg px-2 text-xs text-foreground"
              >
                {bulkCategories.map((cat) => (
                  <option key={cat.id} value={cat.id}>
                    {cat.name}
                  </option>
                ))}
              </select>
            </div>
          ) : null}

          {bulkEntryKind === "transfer" || bulkEntryKind === "investment" ? (
            <div className="flex flex-col gap-1">
              <div className="flex items-center justify-between gap-2">
                <label htmlFor="bulk-target-account" className="text-xs text-secondary-foreground">
                  Target account (optional)
                </label>
                {hiddenBulkDepositCount > 0 ? (
                  <button
                    type="button"
                    onClick={() => setShowAllBulkTransferTargets((prev) => !prev)}
                    className="text-xs font-medium text-primary underline"
                  >
                    {showAllBulkTransferTargets ? "Hide inactive FDs" : "Show all accounts"}
                  </button>
                ) : null}
              </div>
              <select
                id="bulk-target-account"
                value={bulkTargetAccountId}
                onChange={(event) =>
                  setBulkTargetAccountId(event.target.value ? Number(event.target.value) : "")
                }
                className="h-8 rounded-md border border-input bg-input-bg px-2 text-xs text-foreground"
              >
                <option value="">Transfers in transit (default)</option>
                <GroupedAccountOptions
                  accounts={bulkTransferTargetAccounts}
                  formatRegularLabel={(acc) =>
                    acc.archived ? `${acc.name} (archived)` : `${acc.name} (${acc.kind})`
                  }
                />
              </select>
            </div>
          ) : null}

          {bulkEntryKind === "spend" || bulkEntryKind === "refund" ? (
            <div className="flex flex-col gap-1">
              <label htmlFor="bulk-bucket" className="text-xs text-secondary-foreground">
                Bucket override
              </label>
              <select
                id="bulk-bucket"
                value={bulkBucket}
                onChange={(event) => setBulkBucket(event.target.value as "" | "need" | "want")}
                className="h-8 rounded-md border border-input bg-input-bg px-2 text-xs text-foreground"
              >
                <option value="">Category default</option>
                <option value="need">Need</option>
                <option value="want">Want</option>
              </select>
            </div>
          ) : null}

          <label className="flex h-8 items-center gap-2 text-xs text-foreground">
            <input
              type="checkbox"
              checked={bulkDecideLater}
              onChange={(event) => setBulkDecideLater(event.target.checked)}
            />
            Decide later
          </label>

          <Button
            type="button"
            size="sm"
            disabled={bulkLabelMutation.isPending}
            onClick={() => submitBulkLabel(false)}
          >
            {bulkLabelMutation.isPending ? "Applying..." : "Apply to selected"}
          </Button>
          {!isExternal ? (
            <>
              <Button
                type="button"
                size="sm"
                variant="outline"
                disabled={bulkLabelMutation.isPending || bulkEntryKind === "unclassified"}
                title={
                  bulkEntryKind === "unclassified"
                    ? "Choose a classification before staging lines to pair"
                    : "Apply this label to selected lines and stage them into the pairing tray"
                }
                onClick={() => submitBulkLabel(true)}
              >
                <Link2 className="size-icon-sm" aria-hidden="true" />
                Apply &amp; stage to pair
              </Button>
              <Button
                type="button"
                size="sm"
                variant="outline"
                onClick={() => {
                  const picked = lines.filter((l) => selectedRefs.has(lineRefId(l)));
                  const eligibilityError = getPairingEligibilityError(picked, moneyLentAccountIds);
                  if (eligibilityError) {
                    setFeedback(null);
                    setActionError(eligibilityError);
                    return;
                  }
                  stagePairLines(picked);
                  setSelectedRefs(new Set());
                  setActionError(null);
                  setFeedback(`Staged ${picked.length} line(s) in the pairing tray.`);
                }}
              >
                <Link2 className="size-icon-sm" aria-hidden="true" />
                Stage to pair
              </Button>
            </>
          ) : null}
        </section>
      ) : null}

      <section
        className={
          isExternal
            ? "flex flex-col gap-3"
            : "tt-glass-card flex flex-col overflow-hidden rounded-xl border border-border"
        }
      >
        {!isExternal ? (
          <div className="flex flex-wrap items-center justify-between gap-2 border-b border-border bg-surface-raised px-4 py-2 text-xs">
            <span className="font-medium text-secondary-foreground tabular-nums">
              {linesQuery.isLoading
                ? "Loading statement lines..."
                : totalCount === 0
                  ? "0 lines matching filters"
                  : `Showing ${rangeStart}–${rangeEnd} of ${totalCount} line${totalCount === 1 ? "" : "s"}`}
            </span>
            <div className="flex items-center gap-2">
              <label htmlFor="lines-page-size" className="text-muted-foreground">
                Rows
              </label>
              <select
                id="lines-page-size"
                value={pageSize}
                onChange={(event) => {
                  const nextSize = Number(event.target.value) as 25 | 50 | 100;
                  setPageSize(nextSize);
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
        ) : null}

        <div
          className={cn(
            isExternal
              ? "overflow-x-auto rounded-lg border border-border bg-card px-4 py-2"
              : "h-lines-table min-h-lines-table max-h-lines-table overflow-auto tt-rubberband-scroll",
          )}
        >
          {!isExternal && linesQuery.isLoading ? (
            <div className="flex h-full items-center justify-center p-6 text-sm text-muted-foreground">
              Loading statement lines...
            </div>
          ) : !isExternal && linesQuery.isError ? (
            <div className="flex h-full items-center justify-center p-6 text-sm text-destructive" role="alert">
              {toDisplayErrorMessage(linesQuery.error, "Could not load statement lines.")}
            </div>
          ) : lines.length === 0 ? (
            <div className="flex h-full items-center justify-center p-6 text-sm text-muted-foreground">
              {emptyMessage ?? "No statement lines match the current filter. Import a statement or adjust filters."}
            </div>
          ) : (
            <table className="w-full border-collapse text-left text-sm">
              <thead className={cn(!isExternal && "sticky top-0 z-10 bg-surface-raised")}>
                <tr className="h-table-row-dense border-b border-border text-xs text-muted-foreground">
                  <th className={cn("py-2 pr-3", !isExternal && "pl-4")}>
                    <input
                      type="checkbox"
                      aria-label="Select all visible lines"
                      checked={allVisibleSelected}
                      onChange={(event) => {
                        setLastBulkUpdatedLines([]);
                        if (event.target.checked) {
                          setSelectedRefs(new Set(lines.map(lineRefId)));
                        } else {
                          setSelectedRefs(new Set());
                        }
                      }}
                    />
                  </th>
                  <th className="py-2 pr-4">
                    <SortableHeader
                      label="Date"
                      active={sortBy === "date"}
                      direction={sortDir}
                      onToggle={() => toggleSort("date")}
                    />
                  </th>
                  <th className="py-2 pr-4">
                    <SortableHeader
                      label="Account"
                      active={sortBy === "account"}
                      direction={sortDir}
                      onToggle={() => toggleSort("account")}
                    />
                  </th>
                  <th className="py-2 pr-4">
                    <SortableHeader
                      label="Description"
                      active={sortBy === "description"}
                      direction={sortDir}
                      onToggle={() => toggleSort("description")}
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
                  <th className="py-2 pr-4">
                    <SortableHeader
                      label="Classification"
                      active={sortBy === "classification"}
                      direction={sortDir}
                      onToggle={() => toggleSort("classification")}
                    />
                  </th>
                  <th className={cn("py-2 text-right font-medium", !isExternal && "pr-4")}>Actions</th>
                </tr>
              </thead>
              <tbody
                className={cn(
                  "divide-y divide-border transition-opacity",
                  !isExternal && linesQuery.isPlaceholderData && "opacity-60",
                )}
              >
                {lines.map((line) => {
                  const key = lineRefId(line);
                  const account = accountById.get(line.accountId);
                  const category =
                    line.categoryId !== null ? categoryById.get(line.categoryId) : undefined;
                  const isChecked = selectedRefs.has(key);
                  const isEditing = editingLine !== null && lineRefId(editingLine) === key;
                  const isStagedForPair =
                    !isExternal && stagedPairLines.some((s) => lineRefId(s) === key);
                  const isUnclassified = line.entryKind === "unclassified";
                  const isPaired = line.transferState === "confirmed";
                  const hasMoneyLentSplit = line.splits.some(
                    (s) => s.accountId !== null && s.accountId !== undefined && moneyLentAccountIds.has(s.accountId),
                  );
                  const isLabelled =
                    line.labelSource !== "none" || line.entryKind !== "unclassified";

                  return (
                    <Fragment key={key}>
                      <tr className="h-table-row">
                        <td className={cn("py-2 pr-3", !isExternal && "pl-4")}>
                            <input
                              type="checkbox"
                              aria-label={`Select line ${line.description}`}
                              checked={isChecked}
                              onChange={(event) => {
                                setLastBulkUpdatedLines([]);
                                setSelectedRefs((prev) => {
                                  const next = new Set(prev);
                                  if (event.target.checked) {
                                    next.add(key);
                                  } else {
                                    next.delete(key);
                                  }
                                  return next;
                                });
                              }}
                            />
                          </td>
                          <td className="py-2 pr-4 whitespace-nowrap text-secondary-foreground tabular-nums">
                            {formatDateOnly(line.postingDate)}
                          </td>
                          <td className="py-2 pr-4 whitespace-nowrap text-secondary-foreground">
                            {account?.name ?? `#${line.accountId}`}
                          </td>
                          <td className="py-2 pr-4">
                            <div className="font-medium text-foreground">{line.description}</div>
                            <div className="text-xs text-muted-foreground">
                              {formatChannelLabel(line.channel)}
                              {line.upiKind ? ` · ${line.upiKind}` : ""}
                              {line.counterpartyVpa ? ` · ${line.counterpartyVpa}` : ""}
                              {line.note ? ` · Note: ${line.note}` : ""}
                            </div>
                          </td>
                          <td
                            className={cn(
                              "py-2 pr-4 text-right font-medium whitespace-nowrap tabular-nums",
                              line.direction === "D" ? "text-foreground" : "text-positive",
                            )}
                          >
                            {line.direction === "D" ? "-" : "+"}
                            {formatInr(line.amount)}
                          </td>
                          <td className="py-2 pr-4">
                            <div className="flex flex-wrap items-center gap-2">
                              <StatusBadge
                                tone={
                                  line.entryKind === "unclassified"
                                    ? "warn"
                                    : line.labelSource === "manual" || line.labelSource === "rule"
                                      ? "ok"
                                      : "warn"
                                }
                                label={line.entryKind.replace(/_/g, " ")}
                              />
                              {line.splits.length > 0 ? (
                                <span className="text-xs text-secondary-foreground">
                                  Split ({line.splits.length})
                                </span>
                              ) : category ? (
                                <span className="text-xs text-foreground">
                                  {category.name}
                                  {line.bucket && line.bucket !== "none" ? ` · ${line.bucket}` : ""}
                                </span>
                              ) : null}
                              {line.decideLater ? (
                                <StatusBadge tone="warn" label="decide later" />
                              ) : null}
                              {isPaired ? (
                                <StatusBadge tone="ok" label="paired" />
                              ) : line.transferState === "suggested" ? (
                                <StatusBadge tone="info" label="suggested pair" />
                              ) : null}
                            </div>
                          </td>
                          <td className={cn("py-2 text-right whitespace-nowrap", !isExternal && "pr-4")}>
                            <div className="flex justify-end gap-2">
                              {!isExternal ? (
                                <Button
                                  type="button"
                                  variant={
                                    isStagedForPair
                                      ? "default"
                                      : isPaired && !hasMoneyLentSplit
                                        ? "ghost"
                                        : "outline"
                                  }
                                  size="sm"
                                  disabled={
                                    !isStagedForPair &&
                                    (isUnclassified || (isPaired && !hasMoneyLentSplit))
                                  }
                                  title={
                                    isUnclassified
                                      ? "Label this line before pairing"
                                      : isPaired && !hasMoneyLentSplit
                                        ? "Already paired in a confirmed transfer"
                                        : isPaired && hasMoneyLentSplit
                                          ? "Already paired; click to pair another partial repayment"
                                          : "Stage this line for pairing"
                                  }
                                  aria-pressed={isStagedForPair}
                                  onClick={() => toggleStagedPairLine(line)}
                                >
                                  <Link2 className="size-icon-sm" aria-hidden="true" />
                                  {isStagedForPair
                                    ? "Staged"
                                    : isPaired
                                      ? hasMoneyLentSplit
                                        ? "Paired (+)"
                                        : "Paired"
                                      : "Pair"}
                                </Button>
                              ) : null}
                              <Button
                                type="button"
                                variant={isEditing ? "default" : "outline"}
                                size="sm"
                                aria-expanded={isEditing}
                                onClick={() => openEditor(line)}
                              >
                                {isEditing ? "Close" : isLabelled ? "Edit label" : "Label"}
                              </Button>
                              {line.labelSource === "manual" ? (
                                <Button
                                  type="button"
                                  variant="ghost"
                                  size="sm"
                                  title="Remove manual label and revert to rule or unclassified"
                                  onClick={() =>
                                    clearLabelMutation.mutate({
                                      accountId: line.accountId,
                                      lineKey: line.lineKey,
                                    })
                                  }
                                >
                                  Unlabel
                                </Button>
                              ) : null}
                              <LineSourceInfo
                                sourceDocumentId={line.sourceDocumentId}
                                sourceFilename={line.sourceFilename}
                                onOpenPreview={() => {
                                  if (line.sourceDocumentId !== null && line.sourceFilename) {
                                    setPreviewSource({
                                      documentId: line.sourceDocumentId,
                                      filename: line.sourceFilename,
                                      accountId: line.accountId,
                                      highlightLine: {
                                        postingDate: line.postingDate,
                                        amount: line.amount,
                                        direction: line.direction,
                                        description: line.description,
                                      },
                                    });
                                  }
                                }}
                              />
                            </div>
                          </td>
                        </tr>
                        {isEditing && inlineEditorPanel ? (
                          <tr className="bg-background">
                            <td colSpan={7} className="p-3">
                              {inlineEditorPanel}
                            </td>
                          </tr>
                        ) : null}
                      </Fragment>
                    );
                  })}
                </tbody>
              </table>
            )}
        </div>

        {!isExternal ? (
          <nav
            aria-label="Statement lines pagination"
            className="flex flex-wrap items-center justify-between gap-2 border-t border-border bg-surface-raised px-4 py-2 text-xs"
          >
            <span className="text-muted-foreground tabular-nums">
              Page {page} of {totalPages}
            </span>
            <div className="flex flex-wrap items-center gap-1">
              <Button
                type="button"
                variant="outline"
                size="xs"
                aria-label="First page"
                disabled={page <= 1 || linesQuery.isFetching}
                onClick={() => setPage(1)}
              >
                <ChevronsLeft className="size-icon-sm" aria-hidden="true" />
              </Button>
              <Button
                type="button"
                variant="outline"
                size="xs"
                aria-label="Previous page"
                disabled={page <= 1 || linesQuery.isFetching}
                onClick={() => setPage((p) => Math.max(1, p - 1))}
              >
                <ChevronLeft className="size-icon-sm" aria-hidden="true" />
                <span>Prev</span>
              </Button>
              {visiblePages.map((item) =>
                typeof item === "number" ? (
                  <Button
                    key={item}
                    type="button"
                    variant={item === page ? "default" : "outline"}
                    size="xs"
                    aria-label={`Page ${item}`}
                    aria-current={item === page ? "page" : undefined}
                    disabled={linesQuery.isFetching}
                    onClick={() => setPage(item)}
                    className="tabular-nums"
                  >
                    {item}
                  </Button>
                ) : (
                  <span key={item} className="px-1 text-muted-foreground" aria-hidden="true">
                    ...
                  </span>
                ),
              )}
              <Button
                type="button"
                variant="outline"
                size="xs"
                aria-label="Next page"
                disabled={page >= totalPages || linesQuery.isFetching}
                onClick={() => setPage((p) => Math.min(totalPages, p + 1))}
              >
                <span>Next</span>
                <ChevronRight className="size-icon-sm" aria-hidden="true" />
              </Button>
              <Button
                type="button"
                variant="outline"
                size="xs"
                aria-label="Last page"
                disabled={page >= totalPages || linesQuery.isFetching}
                onClick={() => setPage(totalPages)}
              >
                <ChevronsRight className="size-icon-sm" aria-hidden="true" />
              </Button>
            </div>
          </nav>
        ) : null}
      </section>
      </div>
      </div>

      <ImportPreviewDialog
        source={previewSource}
        accounts={accounts}
        onClose={() => setPreviewSource(null)}
      />
    </div>
  );
}
