import { useEffect, useMemo, useRef, useState } from "react";
import { useLocation, useSearchParams } from "react-router";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { AlertCircle, CheckCircle2, ChevronDown, ChevronRight, Eye, Plus, Trash2, X } from "lucide-react";
import {
  bulkLabelLines,
  createCounterparty,
  createCounterpartyRule,
  fetchAccounts,
  fetchCategories,
  fetchCounterparties,
  fetchCounterpartyRules,
  fetchUnknownPayees,
  previewCounterpartyRule,
  retireCounterpartyRule,
  type Category,
  type Counterparty,
  type CounterpartyRuleInput,
  type RulePreview,
  type UnknownPayeeGroup,
} from "@/api/client";
import {
  normalizeQueryMoney,
  serializeSearchClauses,
  useLedgerFilters,
} from "@/app/LedgerFilterContext";
import { LineFilterBar } from "@/features/lines/LineFilterBar";
import { LinesPage } from "@/features/lines/LinesPage";
import { LineSourceInfo } from "@/features/lines/LineSourceInfo";
import { SplitCalculatorBar } from "@/features/lines/SplitCalculatorBar";
import { ImportPreviewDialog, type ImportPreviewSource } from "@/features/import/ImportPreviewDialog";
import { TransfersPanel } from "@/features/transfers/TransfersPanel";
import { filterAccountOptions } from "@/lib/accountPickers";
import { GroupedAccountOptions } from "@/lib/GroupedAccountOptions";
import { formatDateOnly } from "@/lib/dates";
import { toDisplayErrorMessage } from "@/lib/errors";
import { formatInr, parsePaise } from "@/lib/money";
import { cn } from "@/lib/utils";
import { Button } from "@/ui/button";
import { CopyButton } from "@/ui/copy-button";
import { InrMoneyInput } from "@/ui/inr-money-input";
import { MascotIllustration } from "@/ui/mascot";
import { SortableHeader, type SortDirection } from "@/ui/sortable-header";
import { StatusBadge } from "@/ui/status-badge";

type ReviewTab = "unknown" | "transfers" | "decide_later" | "rules" | "lines";
type RuleSortField = "priority" | "counterparty" | "match" | "amount" | "effective" | "status";
type RuleSplitMode = "fixed" | "percent";

interface DraftRuleSplitRow {
  key: string;
  targetType: "category" | "account";
  categoryId: number | "";
  accountId: number | "";
  amount: string;
  percent: string;
  bucket: "" | "need" | "want" | "none";
}

const STANDALONE_RULE_KEY = "__standalone__";

type RuleMatchField = CounterpartyRuleInput["matchField"];
type CounterpartyKind = Counterparty["kind"];
type DefaultEntryKind = NonNullable<Counterparty["defaultEntryKind"]>;

const MATCH_FIELD_LABELS: Record<string, string> = {
  vpa_prefix: "VPA starts with",
  vpa_exact: "Exact VPA",
  name_prefix: "Name starts with",
  name_contains: "Name contains",
  descriptor_contains: "Description contains",
  reference_exact: "Exact reference",
  channel: "Channel",
  institution: "Institution",
};

const ENTRY_KIND_DISPLAY: Record<string, string> = {
  spend: "Spend",
  income: "Income",
  transfer: "Transfer",
  card_payment: "Card payment",
  investment: "Investment",
  refund: "Refund",
  lrs: "LRS outward",
};

const MATCH_FIELD_OPTIONS: Array<{ value: RuleMatchField; label: string }> = [
  { value: "vpa_prefix", label: "VPA prefix" },
  { value: "vpa_exact", label: "VPA exact" },
  { value: "name_prefix", label: "Name prefix" },
  { value: "name_contains", label: "Name contains" },
  { value: "descriptor_contains", label: "Description contains" },
  { value: "reference_exact", label: "Reference exact" },
  { value: "channel", label: "Channel" },
];

const COUNTERPARTY_KIND_OPTIONS: Array<{ value: CounterpartyKind; label: string }> = [
  { value: "merchant", label: "Merchant" },
  { value: "person", label: "Person" },
  { value: "own_account", label: "Own account" },
  { value: "employer", label: "Employer" },
  { value: "government", label: "Government" },
  { value: "institution", label: "Institution" },
  { value: "other", label: "Other" },
];

const ENTRY_KIND_OPTIONS: Array<{ value: DefaultEntryKind; label: string }> = [
  { value: "spend", label: "Spend" },
  { value: "income", label: "Income" },
  { value: "refund", label: "Refund" },
  { value: "transfer", label: "Transfer" },
  { value: "card_payment", label: "Card payment" },
  { value: "investment", label: "Investment" },
];

function categoriesForKind(categories: Category[], kind: DefaultEntryKind): Category[] {
  const active = categories.filter((c) => !c.archived);
  switch (kind) {
    case "spend":
      return active.filter((c) => c.kind === "expense" || c.kind === "tax");
    case "income":
      return active.filter((c) => c.kind === "income");
    case "refund":
      return active.filter((c) => c.kind === "expense");
    default:
      return [];
  }
}

const REVIEW_TABS: ReadonlySet<string> = new Set([
  "unknown",
  "transfers",
  "decide_later",
  "rules",
  "lines",
]);

export function ReviewPage({ initialTab = "unknown" }: { initialTab?: ReviewTab }) {
  const queryClient = useQueryClient();
  const [searchParams, setSearchParams] = useSearchParams();
  const location = useLocation();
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
  } = useLedgerFilters();

  const queryTab = searchParams.get("tab");
  const resolvedQueryTab =
    queryTab && REVIEW_TABS.has(queryTab) ? (queryTab as ReviewTab) : null;

  const [activeTab, setActiveTab] = useState<ReviewTab>(resolvedQueryTab ?? initialTab);
  const lastAppliedRouteRef = useRef<string | null>(null);

  useEffect(() => {
    if (resolvedQueryTab) {
      setActiveTab(resolvedQueryTab);
    }
  }, [resolvedQueryTab]);

  useEffect(() => {
    const queryFrom = searchParams.get("from");
    const queryTo = searchParams.get("to");
    if (queryFrom === null && queryTo === null) {
      return;
    }

    const routeKey = `${location.key}:${location.search}`;
    if (lastAppliedRouteRef.current === routeKey) {
      return;
    }

    lastAppliedRouteRef.current = routeKey;
    if (queryFrom !== null) {
      setFrom(queryFrom);
    }
    if (queryTo !== null) {
      setTo(queryTo);
    }
  }, [location.key, location.search, searchParams, setFrom, setTo]);
  const [ruleSortBy, setRuleSortBy] = useState<RuleSortField>("priority");
  const [ruleSortDir, setRuleSortDir] = useState<SortDirection>("asc");

  // Rule creator state (inline on an UnknownPayeeGroup or standalone in Rules tab)
  const [editingGroupKey, setEditingGroupKey] = useState<string | null>(null);
  const [editingGroupSnapshot, setEditingGroupSnapshot] = useState<UnknownPayeeGroup | null>(null);
  const [cpMode, setCpMode] = useState<"new" | "existing">("new");
  const [existingCpId, setExistingCpId] = useState<number | "">("");
  const [newCpName, setNewCpName] = useState("");
  const [newCpKind, setNewCpKind] = useState<CounterpartyKind>("merchant");
  const [newCpEntryKind, setNewCpEntryKind] = useState<DefaultEntryKind>("spend");
  const [newCpCategoryId, setNewCpCategoryId] = useState<number | "">("");
  const [newCpBucket, setNewCpBucket] = useState<"" | "need" | "want">("");
  const [newCpOwnAccountId, setNewCpOwnAccountId] = useState<number | "">("");

  const [ruleMatchField, setRuleMatchField] = useState<RuleMatchField>("vpa_prefix");
  const [rulePattern, setRulePattern] = useState("");
  const [ruleAccountId, setRuleAccountId] = useState<number | "">("");
  const [ruleDirection, setRuleDirection] = useState<"" | "D" | "C">("");
  const [ruleAmount, setRuleAmount] = useState("");
  const [rulePriority, setRulePriority] = useState("100");
  const [ruleAppliesAll, setRuleAppliesAll] = useState(true);
  const [ruleAppliesDate, setRuleAppliesDate] = useState("");
  const [showAllRuleAccounts, setShowAllRuleAccounts] = useState(false);
  const [ruleSplitEnabled, setRuleSplitEnabled] = useState(false);
  const [ruleSplitMode, setRuleSplitMode] = useState<RuleSplitMode>("percent");
  const [ruleSplitRows, setRuleSplitRows] = useState<DraftRuleSplitRow[]>([]);
  const [showRetiredRules, setShowRetiredRules] = useState(false);
  const [previewResult, setPreviewResult] = useState<RulePreview | null>(null);

  const [feedback, setFeedback] = useState<string | null>(null);
  const [actionError, setActionError] = useState<string | null>(null);
  const [previewSource, setPreviewSource] = useState<ImportPreviewSource | null>(null);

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

  const unknownQueryParams = useMemo(
    () => ({
      accountIds: filters.accountIds.length > 0 ? filters.accountIds.join(",") : undefined,
      from: filters.from || undefined,
      to: filters.to || undefined,
      minAmount: normalizedMinAmount,
      maxAmount: normalizedMaxAmount,
      direction: filters.direction !== "any" ? filters.direction : undefined,
      searchClauses: serializedSearchClauses,
    }),
    [
      filters.accountIds,
      filters.from,
      filters.to,
      normalizedMinAmount,
      normalizedMaxAmount,
      filters.direction,
      serializedSearchClauses,
    ],
  );

  const unknownQuery = useQuery({
    queryKey: ["unknown-payees", unknownQueryParams],
    queryFn: () => fetchUnknownPayees(unknownQueryParams),
    retry: false,
  });

  const counterpartiesQuery = useQuery({
    queryKey: ["counterparties"],
    queryFn: fetchCounterparties,
    retry: false,
  });

  const rulesQuery = useQuery({
    queryKey: ["counterparty-rules"],
    queryFn: () => fetchCounterpartyRules(),
    retry: false,
  });

  const categoriesQuery = useQuery({
    queryKey: ["categories"],
    queryFn: fetchCategories,
    retry: false,
  });

  const accountsQuery = useQuery({
    queryKey: ["accounts"],
    queryFn: () => fetchAccounts(false),
    retry: false,
  });

  const counterparties = counterpartiesQuery.data ?? [];
  const rules = rulesQuery.data ?? [];
  const categories = categoriesQuery.data ?? [];
  const accounts = accountsQuery.data ?? [];

  const cpMap = useMemo(() => {
    const map = new Map<number, Counterparty>();
    for (const cp of counterparties) {
      map.set(cp.id, cp);
    }
    return map;
  }, [counterparties]);

  const visibleAccounts = useMemo(
    () => accounts.filter((a) => a.kind !== "clearing" && !a.archived),
    [accounts],
  );

  const filteredRuleScopeAccounts = useMemo(
    () =>
      filterAccountOptions(visibleAccounts, {
        mode: "everyday",
        showAll: showAllRuleAccounts,
        selectedAccountIds: [ruleAccountId === "" ? null : ruleAccountId],
      }),
    [visibleAccounts, showAllRuleAccounts, ruleAccountId],
  );

  const filteredOwnTargetAccounts = useMemo(
    () =>
      filterAccountOptions(visibleAccounts, {
        mode: "transfer",
        showAll: showAllRuleAccounts,
        transactionDate: ruleAppliesDate || null,
        selectedAccountIds: [newCpOwnAccountId === "" ? null : newCpOwnAccountId],
      }),
    [visibleAccounts, showAllRuleAccounts, ruleAppliesDate, newCpOwnAccountId],
  );

  const compatibleCats = useMemo(
    () => categoriesForKind(categories, newCpEntryKind),
    [categories, newCpEntryKind],
  );

  function invalidateReviewQueries() {
    void queryClient.invalidateQueries({ queryKey: ["unknown-payees"] });
    void queryClient.invalidateQueries({ queryKey: ["counterparties"] });
    void queryClient.invalidateQueries({ queryKey: ["counterparty-rules"] });
    void queryClient.invalidateQueries({ queryKey: ["lines"] });
    void queryClient.invalidateQueries({ queryKey: ["entries"] });
    void queryClient.invalidateQueries({ queryKey: ["transfers"] });
    void queryClient.invalidateQueries({ queryKey: ["spending"] });
  }

  function closeRuleBuilder() {
    setEditingGroupKey(null);
    setEditingGroupSnapshot(null);
    setPreviewResult(null);
  }

  function openStandaloneRuleBuilder() {
    setEditingGroupKey(STANDALONE_RULE_KEY);
    setEditingGroupSnapshot(null);
    setActionError(null);
    setPreviewResult(null);

    const cats = categoriesForKind(categories, "spend");
    setCpMode("new");
    setExistingCpId("");
    setNewCpName("");
    setNewCpKind("merchant");
    setNewCpEntryKind("spend");
    setNewCpCategoryId(cats[0]?.id ?? "");
    setNewCpBucket("");
    setNewCpOwnAccountId("");

    setRuleMatchField("descriptor_contains");
    setRulePattern("");
    setRuleAccountId("");
    setRuleDirection("");
    setRuleAmount("");
    setRulePriority("100");
    setRuleAppliesAll(true);
    setRuleAppliesDate("");
    setRuleSplitEnabled(false);
    setRuleSplitMode("percent");
    setRuleSplitRows([]);
  }

  function openRuleBuilderForGroup(group: UnknownPayeeGroup) {
    setEditingGroupKey(group.groupKey);
    setEditingGroupSnapshot(group);
    setActionError(null);
    setPreviewResult(null);

    if (group.suggestedCounterpartyId) {
      setCpMode("existing");
      setExistingCpId(group.suggestedCounterpartyId);
    } else {
      setCpMode("new");
      setExistingCpId("");
    }

    const defaultDir = parsePaise(group.totalOut) >= parsePaise(group.totalIn) ? "D" : "C";
    const defaultKind: DefaultEntryKind = defaultDir === "D" ? "spend" : "income";
    const cats = categoriesForKind(categories, defaultKind);

    setNewCpName(group.displayGuess);
    setNewCpKind("merchant");
    setNewCpEntryKind(defaultKind);
    setNewCpCategoryId(cats[0]?.id ?? "");
    setNewCpBucket("");
    setNewCpOwnAccountId("");

    setRuleMatchField(group.matchField);
    setRulePattern(group.pattern);
    setRuleAccountId("");
    setRuleDirection("");
    setRuleAmount("");
    setRulePriority("100");
    setRuleAppliesAll(true);
    setRuleAppliesDate(group.sample[0]?.postingDate ?? "");
    setRuleSplitEnabled(false);
    setRuleSplitMode("percent");
    setRuleSplitRows([]);
  }

  const previewMutation = useMutation({
    mutationFn: previewCounterpartyRule,
    onMutate: () => {
      setActionError(null);
    },
    onSuccess: (data) => {
      setPreviewResult(data);
    },
    onError: (err) => {
      setActionError(toDisplayErrorMessage(err, "Could not preview rule."));
    },
  });

  const decideLaterMutation = useMutation({
    mutationFn: (group: UnknownPayeeGroup) =>
      bulkLabelLines(
        group.sample.map((s) => ({ accountId: s.accountId, lineKey: s.lineKey })),
        { decideLater: true },
      ),
    onMutate: () => {
      setActionError(null);
      setFeedback(null);
    },
    onSuccess: (res) => {
      setFeedback(`Moved ${res.updated} sample line(s) to Decide later.`);
      invalidateReviewQueries();
    },
    onError: (err) => {
      setActionError(toDisplayErrorMessage(err, "Could not mark decide later."));
    },
  });

  const retireRuleMutation = useMutation({
    mutationFn: retireCounterpartyRule,
    onMutate: () => {
      setActionError(null);
      setFeedback(null);
    },
    onSuccess: () => {
      setFeedback("Rule retired and affected lines re-derived.");
      invalidateReviewQueries();
    },
    onError: (err) => {
      setActionError(toDisplayErrorMessage(err, "Could not retire rule."));
    },
  });

  const saveRuleMutation = useMutation({
    mutationFn: async () => {
      let targetCpId: number;
      if (cpMode === "existing") {
        if (existingCpId === "") {
          throw new Error("Select an existing counterparty.");
        }
        targetCpId = existingCpId;
      } else {
        const trimmedName = newCpName.trim();
        if (!trimmedName) {
          throw new Error("Counterparty name is required.");
        }
        if (newCpKind === "own_account" && newCpOwnAccountId === "") {
          throw new Error("Select which of your own accounts this counterparty represents.");
        }
        const needsCat =
          newCpEntryKind === "spend" || newCpEntryKind === "income" || newCpEntryKind === "refund";
        if (needsCat && newCpCategoryId === "") {
          throw new Error("Please select a default category.");
        }
        const createdCp = await createCounterparty({
          displayName: trimmedName,
          kind: newCpKind,
          ownAccountId: newCpOwnAccountId === "" ? null : newCpOwnAccountId,
          defaultCategoryId: newCpCategoryId === "" ? null : newCpCategoryId,
          defaultBucket: newCpBucket || null,
          defaultEntryKind: newCpEntryKind,
        });
        targetCpId = createdCp.id;
      }

      const priority = Number(rulePriority.trim() || "100");
      if (!Number.isInteger(priority)) {
        throw new Error("Priority must be an integer.");
      }

      if (!ruleAppliesAll && !ruleAppliesDate) {
        throw new Error("Select an effective start date or choose All past data.");
      }

      const trimmedAmount = ruleAmount.trim();
      const normalizedAmount = trimmedAmount ? normalizeQueryMoney(trimmedAmount) : undefined;
      if (trimmedAmount && (!normalizedAmount || parsePaise(normalizedAmount) <= 0n)) {
        throw new Error("Exact amount must be a positive decimal amount (e.g. 499.00).");
      }

      let splitModePayload: RuleSplitMode | null = null;
      let splitsPayload: NonNullable<CounterpartyRuleInput["splits"]> = [];
      if (ruleSplitEnabled) {
        if (ruleSplitRows.length === 0) {
          throw new Error("Add at least one split line or turn off Split lines.");
        }

        // Enforce owner rule: no exact amount lock -> percentage splits ONLY.
        if (!normalizedAmount && ruleSplitMode === "fixed") {
          throw new Error("A rule without an exact amount lock can only use percentage splits (%).");
        }

        splitModePayload = ruleSplitMode;
        let pctTotalHundredths = 0n;
        let fixedTotalPaise = 0n;

        splitsPayload = ruleSplitRows.map((row, idx) => {
          const isCat = row.targetType === "category";
          if (isCat && typeof row.categoryId !== "number") {
            throw new Error(`Select a category for split line ${idx + 1}.`);
          }
          if (!isCat && typeof row.accountId !== "number") {
            throw new Error(`Select a target account for split line ${idx + 1}.`);
          }

          if (ruleSplitMode === "fixed") {
            const amt = normalizeQueryMoney(row.amount.trim());
            if (!amt || parsePaise(amt) <= 0n) {
              throw new Error(`Enter a positive ₹ amount for split line ${idx + 1}.`);
            }
            fixedTotalPaise += parsePaise(amt);
            return {
              categoryId: isCat ? (row.categoryId as number) : null,
              accountId: !isCat ? (row.accountId as number) : null,
              amount: amt,
              percent: null,
              bucket: isCat && row.bucket ? row.bucket : null,
            };
          }

          const pctClean = row.percent.trim().replace(/%$/, "").trim();
          if (!/^\d{1,3}(?:\.\d{1,2})?$/.test(pctClean)) {
            throw new Error(`Enter a valid percentage (0.01–100.00) for split line ${idx + 1}.`);
          }
          const [whole, frac = ""] = pctClean.split(".");
          const scaled = BigInt(whole) * 100n + BigInt(frac.padEnd(2, "0"));
          if (scaled <= 0n || scaled > 10_000n) {
            throw new Error(`Percentage for split line ${idx + 1} must be between 0.01 and 100.00.`);
          }
          pctTotalHundredths += scaled;
          return {
            categoryId: isCat ? (row.categoryId as number) : null,
            accountId: !isCat ? (row.accountId as number) : null,
            amount: null,
            percent: `${BigInt(whole).toString()}.${frac.padEnd(2, "0")}`,
            bucket: isCat && row.bucket ? row.bucket : null,
          };
        });

        if (ruleSplitMode === "fixed" && normalizedAmount && fixedTotalPaise !== parsePaise(normalizedAmount)) {
          throw new Error(`Fixed split amounts must add up to ₹${normalizedAmount}.`);
        }

        if (ruleSplitMode === "percent" && pctTotalHundredths !== 10_000n) {
          throw new Error("Percentage splits must add up to 100.00%.");
        }
      }

      return createCounterpartyRule({
        counterpartyId: targetCpId,
        matchField: ruleMatchField,
        pattern: rulePattern.trim(),
        accountId: ruleAccountId === "" ? null : ruleAccountId,
        direction: ruleDirection || null,
        amount: normalizedAmount ?? null,
        priority,
        appliesFrom: ruleAppliesAll ? null : ruleAppliesDate,
        splitMode: splitModePayload,
        splits: splitsPayload,
      });
    },
    onMutate: () => {
      setActionError(null);
      setFeedback(null);
    },
    onSuccess: () => {
      closeRuleBuilder();
      setFeedback("Rule saved and matching lines re-derived.");
      invalidateReviewQueries();
    },
    onError: (err) => {
      setActionError(toDisplayErrorMessage(err, "Could not save rule."));
    },
  });

  function handlePreviewClick() {
    setActionError(null);
    const cpIdForPreview: number | undefined =
      cpMode === "existing" && typeof existingCpId === "number"
        ? existingCpId
        : counterparties[0]?.id;

    if (cpIdForPreview === undefined) {
      setActionError("Create or select a counterparty first to preview.");
      return;
    }

    if (!rulePattern.trim()) {
      setActionError("Pattern is required.");
      return;
    }

    const trimmedAmount = ruleAmount.trim();
    const normalizedAmount = trimmedAmount ? normalizeQueryMoney(trimmedAmount) : undefined;
    if (trimmedAmount && (!normalizedAmount || parsePaise(normalizedAmount) <= 0n)) {
      setActionError("Exact amount must be a positive decimal amount (e.g. 499.00).");
      return;
    }

    const priority = Number(rulePriority.trim() || "100");
    previewMutation.mutate({
      counterpartyId: cpIdForPreview,
      matchField: ruleMatchField,
      pattern: rulePattern.trim(),
      accountId: ruleAccountId === "" ? null : ruleAccountId,
      direction: ruleDirection || null,
      amount: normalizedAmount ?? null,
      priority: Number.isInteger(priority) ? priority : 100,
      appliesFrom: ruleAppliesAll ? null : (ruleAppliesDate || null),
    });
  }

  const sortedRules = useMemo(() => {
    const factor = ruleSortDir === "asc" ? 1 : -1;
    return [...rules].sort((a, b) => {
      let cmp = 0;
      switch (ruleSortBy) {
        case "priority":
          cmp = a.priority - b.priority;
          break;
        case "counterparty": {
          const nameA = cpMap.get(a.counterpartyId)?.displayName ?? `#${a.counterpartyId}`;
          const nameB = cpMap.get(b.counterpartyId)?.displayName ?? `#${b.counterpartyId}`;
          cmp = nameA.localeCompare(nameB, undefined, { sensitivity: "base" });
          break;
        }
        case "match":
          cmp = `${a.matchField}:${a.pattern}`.localeCompare(`${b.matchField}:${b.pattern}`, undefined, {
            sensitivity: "base",
          });
          break;
        case "amount": {
          const amtA = a.amount ? parsePaise(a.amount) : -1n;
          const amtB = b.amount ? parsePaise(b.amount) : -1n;
          cmp = amtA < amtB ? -1 : amtA > amtB ? 1 : 0;
          break;
        }
        case "effective":
          cmp = (a.effectiveFrom ?? "").localeCompare(b.effectiveFrom ?? "");
          break;
        case "status": {
          const stA = a.retired ? "retired" : a.isSystem ? "system" : "active";
          const stB = b.retired ? "retired" : b.isSystem ? "system" : "active";
          cmp = stA.localeCompare(stB);
          break;
        }
      }
      return cmp !== 0 ? cmp * factor : b.id - a.id;
    });
  }, [rules, ruleSortBy, ruleSortDir, cpMap]);

  const activeRules = useMemo(
    () => sortedRules.filter((r) => !r.retired),
    [sortedRules],
  );

  const retiredRules = useMemo(
    () => sortedRules.filter((r) => r.retired),
    [sortedRules],
  );

  const activeCounterparties = useMemo(() => {
    const activeCpIds = new Set(activeRules.map((r) => r.counterpartyId));
    const retiredCpIds = new Set(retiredRules.map((r) => r.counterpartyId));
    return counterparties.filter((cp) => !cp.archived && (activeCpIds.has(cp.id) || !retiredCpIds.has(cp.id)));
  }, [counterparties, activeRules, retiredRules]);

  function toggleRuleSort(field: RuleSortField) {
    if (ruleSortBy === field) {
      setRuleSortDir((prev) => (prev === "asc" ? "desc" : "asc"));
    } else {
      setRuleSortBy(field);
      setRuleSortDir("asc");
    }
  }

  const unknownGroups = unknownQuery.data ?? [];

  const selectedExistingCp =
    cpMode === "existing" && typeof existingCpId === "number"
      ? cpMap.get(existingCpId)
      : undefined;

  const previewBulkEntryKind: DefaultEntryKind =
    cpMode === "new"
      ? newCpEntryKind
      : (selectedExistingCp?.defaultEntryKind ?? "spend");
  const previewBulkCategoryId: number | "" =
    cpMode === "new"
      ? newCpCategoryId
      : (selectedExistingCp?.defaultCategoryId ?? "");
  const previewBulkBucket: "" | "need" | "want" =
    cpMode === "new"
      ? newCpBucket
      : selectedExistingCp?.defaultBucket === "need" || selectedExistingCp?.defaultBucket === "want"
        ? selectedExistingCp.defaultBucket
        : "";

  function renderRuleToggleButton(isOpen: boolean, onOpen: () => void) {
    return (
      <Button
        type="button"
        size="sm"
        variant={isOpen ? "outline" : "default"}
        onClick={() => (isOpen ? closeRuleBuilder() : onOpen())}
      >
        {isOpen ? (
          <X className="size-icon-sm" aria-hidden="true" />
        ) : (
          <Plus className="size-icon-sm" aria-hidden="true" />
        )}
        {isOpen ? "Close rule" : "Create rule"}
      </Button>
    );
  }

  const ruleBuilderPanel =
    editingGroupKey !== null ? (
      <div className="mt-4 flex flex-col gap-4 rounded-xl border border-border bg-background p-4">
        <section className="flex flex-col gap-3 rounded-lg border border-border bg-card p-4">
          <div className="flex flex-wrap items-center justify-between gap-3">
            <h3 className="text-sm font-medium text-foreground">
              1. Counterparty &amp; default classification
            </h3>
            <div className="flex flex-wrap items-center gap-4">
              <label className="flex items-center gap-1.5 text-sm text-foreground">
                <input
                  type="radio"
                  checked={cpMode === "new"}
                  onChange={() => setCpMode("new")}
                />
                New counterparty
              </label>
              <label className="flex items-center gap-1.5 text-sm text-foreground">
                <input
                  type="radio"
                  checked={cpMode === "existing"}
                  onChange={() => setCpMode("existing")}
                />
                Existing counterparty
              </label>
            </div>
          </div>

          {cpMode === "existing" ? (
            <div>
              <label htmlFor="existing-cp" className="block text-xs font-medium text-secondary-foreground">
                Select counterparty
              </label>
              <select
                id="existing-cp"
                value={existingCpId}
                onChange={(e) => setExistingCpId(e.target.value ? Number(e.target.value) : "")}
                className="mt-1 h-nav-row w-full rounded-md border border-border bg-card px-3 text-sm text-foreground"
              >
                <option value="">Choose counterparty...</option>
                {counterparties
                  .filter((c) => !c.archived)
                  .map((c) => (
                    <option key={c.id} value={c.id}>
                      {c.displayName} ({c.kind})
                    </option>
                  ))}
              </select>
            </div>
          ) : (
            <div className="grid gap-3 md:grid-cols-3">
              <div>
                <label htmlFor="new-cp-name" className="block text-xs font-medium text-secondary-foreground">
                  Display name
                </label>
                <input
                  id="new-cp-name"
                  type="text"
                  value={newCpName}
                  onChange={(e) => setNewCpName(e.target.value)}
                  placeholder="e.g. Netflix"
                  className="mt-1 h-nav-row w-full rounded-md border border-border bg-card px-3 text-sm text-foreground"
                />
              </div>
              <div>
                <label htmlFor="new-cp-kind" className="block text-xs font-medium text-secondary-foreground">
                  Counterparty kind
                </label>
                <select
                  id="new-cp-kind"
                  value={newCpKind}
                  onChange={(e) => setNewCpKind(e.target.value as CounterpartyKind)}
                  className="mt-1 h-nav-row w-full rounded-md border border-border bg-card px-3 text-sm text-foreground"
                >
                  {COUNTERPARTY_KIND_OPTIONS.map((opt) => (
                    <option key={opt.value} value={opt.value}>
                      {opt.label}
                    </option>
                  ))}
                </select>
              </div>
              <div>
                <label htmlFor="new-cp-entry-kind" className="block text-xs font-medium text-secondary-foreground">
                  Default entry kind
                </label>
                <select
                  id="new-cp-entry-kind"
                  value={newCpEntryKind}
                  onChange={(e) => {
                    const next = e.target.value as DefaultEntryKind;
                    setNewCpEntryKind(next);
                    const cats = categoriesForKind(categories, next);
                    setNewCpCategoryId(cats[0]?.id ?? "");
                  }}
                  className="mt-1 h-nav-row w-full rounded-md border border-border bg-card px-3 text-sm text-foreground"
                >
                  {ENTRY_KIND_OPTIONS.map((opt) => (
                    <option key={opt.value} value={opt.value}>
                      {opt.label}
                    </option>
                  ))}
                </select>
              </div>

              {compatibleCats.length > 0 ? (
                <div>
                  <label htmlFor="new-cp-cat" className="block text-xs font-medium text-secondary-foreground">
                    Default category
                  </label>
                  <select
                    id="new-cp-cat"
                    value={newCpCategoryId}
                    onChange={(e) => setNewCpCategoryId(e.target.value ? Number(e.target.value) : "")}
                    className="mt-1 h-nav-row w-full rounded-md border border-border bg-card px-3 text-sm text-foreground"
                  >
                    {compatibleCats.map((c) => (
                      <option key={c.id} value={c.id}>
                        {c.name} ({c.defaultBucket})
                      </option>
                    ))}
                  </select>
                </div>
              ) : null}

              {newCpEntryKind === "spend" || newCpEntryKind === "refund" ? (
                <div>
                  <label htmlFor="new-cp-bucket" className="block text-xs font-medium text-secondary-foreground">
                    Bucket override
                  </label>
                  <select
                    id="new-cp-bucket"
                    value={newCpBucket}
                    onChange={(e) => setNewCpBucket(e.target.value as "" | "need" | "want")}
                    className="mt-1 h-nav-row w-full rounded-md border border-border bg-card px-3 text-sm text-foreground"
                  >
                    <option value="">Category default</option>
                    <option value="need">Need</option>
                    <option value="want">Want</option>
                  </select>
                </div>
              ) : null}

              {newCpKind === "own_account" ? (
                <div>
                  <div className="flex items-center justify-between gap-2">
                    <label htmlFor="new-cp-own-acc" className="block text-xs font-medium text-secondary-foreground">
                      Own account
                    </label>
                    {filteredOwnTargetAccounts.hiddenDepositCount > 0 ? (
                      <button
                        type="button"
                        onClick={() => setShowAllRuleAccounts((prev) => !prev)}
                        className="text-xs font-medium text-primary underline"
                      >
                        {showAllRuleAccounts ? "Hide deposit accounts" : "Show all accounts"}
                      </button>
                    ) : null}
                  </div>
                  <select
                    id="new-cp-own-acc"
                    value={newCpOwnAccountId}
                    onChange={(e) => setNewCpOwnAccountId(e.target.value ? Number(e.target.value) : "")}
                    className="mt-1 h-nav-row w-full rounded-md border border-border bg-card px-3 text-sm text-foreground"
                  >
                    <option value="">Select account...</option>
                    <GroupedAccountOptions accounts={filteredOwnTargetAccounts.visible} />
                  </select>
                </div>
              ) : null}
            </div>
          )}
        </section>

        <section className="flex flex-col gap-3 rounded-lg border border-border bg-card p-4">
          <h3 className="text-sm font-medium text-foreground">
            2. Match condition
          </h3>
          <div className="grid gap-3 md:grid-cols-4">
            <div>
              <label htmlFor="rule-field" className="block text-xs font-medium text-secondary-foreground">
                Match field
              </label>
              <select
                id="rule-field"
                value={ruleMatchField}
                onChange={(e) => setRuleMatchField(e.target.value as RuleMatchField)}
                className="mt-1 h-nav-row w-full rounded-md border border-border bg-card px-3 text-sm text-foreground"
              >
                {MATCH_FIELD_OPTIONS.map((m) => (
                  <option key={m.value} value={m.value}>
                    {m.label}
                  </option>
                ))}
              </select>
            </div>
            <div>
              <label htmlFor="rule-pattern" className="block text-xs font-medium text-secondary-foreground">
                Pattern
              </label>
              <input
                id="rule-pattern"
                type="text"
                value={rulePattern}
                onChange={(e) => setRulePattern(e.target.value)}
                className="mt-1 h-nav-row w-full rounded-md border border-border bg-card px-3 text-sm text-foreground"
              />
            </div>
            <div>
              <div className="flex items-center justify-between gap-2">
                <label htmlFor="rule-account" className="block text-xs font-medium text-secondary-foreground">
                  Account scope
                </label>
                {filteredRuleScopeAccounts.hiddenDepositCount > 0 ? (
                  <button
                    type="button"
                    onClick={() => setShowAllRuleAccounts((prev) => !prev)}
                    className="text-xs font-medium text-primary underline"
                  >
                    {showAllRuleAccounts ? "Hide deposit accounts" : "Show all accounts"}
                  </button>
                ) : null}
              </div>
              <select
                id="rule-account"
                value={ruleAccountId}
                onChange={(e) => setRuleAccountId(e.target.value ? Number(e.target.value) : "")}
                className="mt-1 h-nav-row w-full rounded-md border border-border bg-card px-3 text-sm text-foreground"
              >
                <option value="">Any account</option>
                {filteredRuleScopeAccounts.visible.map((a) => (
                  <option key={a.id} value={a.id}>
                    {a.name}
                  </option>
                ))}
              </select>
            </div>
            <div>
              <label htmlFor="rule-direction" className="block text-xs font-medium text-secondary-foreground">
                Direction
              </label>
              <select
                id="rule-direction"
                value={ruleDirection}
                onChange={(e) => setRuleDirection(e.target.value as "" | "D" | "C")}
                className="mt-1 h-nav-row w-full rounded-md border border-border bg-card px-3 text-sm text-foreground"
              >
                <option value="">Any</option>
                <option value="D">Debit (out)</option>
                <option value="C">Credit (in)</option>
              </select>
            </div>
            <div>
              <label htmlFor="rule-amount" className="block text-xs font-medium text-secondary-foreground">
                Exact amount (optional)
              </label>
              <InrMoneyInput
                id="rule-amount"
                placeholder="Any"
                value={ruleAmount}
                onChange={(next) => {
                  setRuleAmount(next);
                  // Without an amount lock, force percentage mode when split lines are enabled.
                  if (!next.trim() && ruleSplitMode === "fixed") {
                    setRuleSplitMode("percent");
                  }
                }}
                className="mt-1"
              />
            </div>
            <div>
              <label htmlFor="rule-priority" className="block text-xs font-medium text-secondary-foreground">
                Priority (lower wins)
              </label>
              <input
                id="rule-priority"
                type="number"
                value={rulePriority}
                onChange={(e) => setRulePriority(e.target.value)}
                className="mt-1 h-nav-row w-full rounded-md border border-border bg-card px-3 text-sm text-foreground tabular-nums"
              />
            </div>
            <div className="md:col-span-2">
              <span className="block text-xs font-medium text-secondary-foreground">
                Applies from (D-060)
              </span>
              <div className="mt-1 flex h-nav-row flex-wrap items-center gap-3">
                <label className="flex items-center gap-1.5 text-sm text-foreground">
                  <input
                    type="checkbox"
                    checked={ruleAppliesAll}
                    onChange={(e) => setRuleAppliesAll(e.target.checked)}
                  />
                  All past data
                </label>
                {!ruleAppliesAll ? (
                  <input
                    type="date"
                    aria-label="Effective from date"
                    value={ruleAppliesDate}
                    onChange={(e) => setRuleAppliesDate(e.target.value)}
                    className="h-nav-row rounded-md border border-border bg-card px-2 text-sm text-foreground"
                  />
                ) : null}
              </div>
            </div>
          </div>

          {/* Optional automatic split lines */}
          <div className="mt-2 flex flex-col gap-3 rounded-md border border-border bg-card p-3">
            <div className="flex flex-wrap items-center justify-between gap-2">
              <label className="flex cursor-pointer items-center gap-2 text-xs font-medium text-foreground">
                <input
                  type="checkbox"
                  checked={ruleSplitEnabled}
                  onChange={(e) => {
                    const enabled = e.target.checked;
                    setRuleSplitEnabled(enabled);
                    if (enabled && ruleSplitRows.length === 0) {
                      const hasLock = Boolean(ruleAmount.trim() && normalizeQueryMoney(ruleAmount.trim()));
                      setRuleSplitMode(hasLock ? "fixed" : "percent");
                      const selectedCpCat =
                        cpMode === "new" && typeof newCpCategoryId === "number"
                          ? newCpCategoryId
                          : cpMode === "existing" && typeof existingCpId === "number"
                            ? (cpMap.get(existingCpId)?.defaultCategoryId ?? "")
                            : "";
                      const defaultCatId =
                        selectedCpCat || (categories.find((c) => !c.archived && c.kind === "expense")?.id ?? "");
                      setRuleSplitRows([
                        {
                          key: `rsplit-${Date.now()}-0`,
                          targetType: "category",
                          categoryId: defaultCatId,
                          accountId: "",
                          amount: "",
                          percent: "50.00",
                          bucket: "",
                        },
                        {
                          key: `rsplit-${Date.now()}-1`,
                          targetType: "account",
                          categoryId: "",
                          accountId: "",
                          amount: "",
                          percent: "50.00",
                          bucket: "",
                        },
                      ]);
                    }
                  }}
                />
                Split matching lines across multiple categories / loan accounts
              </label>

              {ruleSplitEnabled ? (
                <div className="flex items-center gap-2 text-xs">
                  <label className="flex items-center gap-1">
                    <input
                      type="radio"
                      name="rule-split-mode"
                      checked={ruleSplitMode === "percent"}
                      onChange={() => setRuleSplitMode("percent")}
                    />
                    By percentage (%)
                  </label>
                  <label
                    className={
                      !ruleAmount.trim()
                        ? "flex cursor-not-allowed items-center gap-1 text-muted-foreground"
                        : "flex items-center gap-1"
                    }
                  >
                    <input
                      type="radio"
                      name="rule-split-mode"
                      checked={ruleSplitMode === "fixed"}
                      disabled={!ruleAmount.trim()}
                      onChange={() => setRuleSplitMode("fixed")}
                    />
                    Exact amounts (₹)
                  </label>
                </div>
              ) : null}
            </div>

            {ruleSplitEnabled && !ruleAmount.trim() ? (
              <p className="text-xs text-muted-foreground">
                No exact amount lock is set, so this rule can only use <strong>percentage (%)</strong> splits. Enter an
                exact amount above to unlock fixed ₹ splits.
              </p>
            ) : null}

            {ruleSplitEnabled ? (
              <div className="flex flex-col gap-2">
                <SplitCalculatorBar
                  mode={ruleSplitMode}
                  totalPaise={
                    ruleAmount.trim() && normalizeQueryMoney(ruleAmount.trim())
                      ? parsePaise(normalizeQueryMoney(ruleAmount.trim())!)
                      : 0n
                  }
                  rowCount={ruleSplitRows.length}
                  onApplyValues={(values) => {
                    setRuleSplitRows((prev) =>
                      prev.map((row, idx) =>
                        ruleSplitMode === "fixed"
                          ? { ...row, amount: values[idx] ?? row.amount }
                          : { ...row, percent: values[idx] ?? row.percent },
                      ),
                    );
                  }}
                />

                {ruleSplitRows.map((row, idx) => (
                  <div key={row.key} className="grid grid-cols-1 gap-2 sm:grid-cols-5">
                    <select
                      aria-label={`Rule split ${idx + 1} target type`}
                      value={row.targetType}
                      onChange={(e) => {
                        const nextType = e.target.value as "category" | "account";
                        setRuleSplitRows((prev) =>
                          prev.map((r) =>
                            r.key === row.key
                              ? {
                                  ...r,
                                  targetType: nextType,
                                  categoryId:
                                    nextType === "category"
                                      ? (categories.find((c) => !c.archived)?.id ?? "")
                                      : "",
                                  accountId: "",
                                  bucket: "",
                                }
                              : r,
                          ),
                        );
                      }}
                      className="h-nav-row rounded-md border border-border bg-background px-2 text-xs text-foreground"
                    >
                      <option value="category">Category</option>
                      <option value="account">Account / Loan party</option>
                    </select>

                    {row.targetType === "category" ? (
                      <select
                        aria-label={`Rule split ${idx + 1} category`}
                        value={row.categoryId}
                        onChange={(e) => {
                          const catId = e.target.value ? Number(e.target.value) : "";
                          setRuleSplitRows((prev) =>
                            prev.map((r) => (r.key === row.key ? { ...r, categoryId: catId } : r)),
                          );
                        }}
                        className="h-nav-row rounded-md border border-border bg-background px-2 text-xs text-foreground sm:col-span-2"
                      >
                        <option value="">Select category</option>
                        {categories
                          .filter((c) => !c.archived && c.kind !== "equity" && c.kind !== "suspense")
                          .map((c) => (
                            <option key={c.id} value={c.id}>
                              {c.name} ({c.kind})
                            </option>
                          ))}
                      </select>
                    ) : (
                      <select
                        aria-label={`Rule split ${idx + 1} account`}
                        value={row.accountId}
                        onChange={(e) => {
                          const accId = e.target.value ? Number(e.target.value) : "";
                          setRuleSplitRows((prev) =>
                            prev.map((r) => (r.key === row.key ? { ...r, accountId: accId } : r)),
                          );
                        }}
                        className="h-nav-row rounded-md border border-border bg-background px-2 text-xs text-foreground sm:col-span-2"
                      >
                        <option value="">Select account</option>
                        <GroupedAccountOptions accounts={accounts.filter((a) => !a.archived && a.kind !== "clearing")} />
                      </select>
                    )}

                    {ruleSplitMode === "fixed" ? (
                      <InrMoneyInput
                        size="sm"
                        ariaLabel={`Rule split ${idx + 1} amount`}
                        value={row.amount}
                        onChange={(val) => {
                          setRuleSplitRows((prev) =>
                            prev.map((r) =>
                              r.key === row.key ? { ...r, amount: val } : r,
                            ),
                          );
                        }}
                      />
                    ) : (
                      <div className="flex h-nav-row items-center rounded-md border border-border bg-input-bg px-2">
                        <input
                          type="text"
                          inputMode="decimal"
                          aria-label={`Rule split ${idx + 1} percent`}
                          placeholder="25.00"
                          value={row.percent}
                          onChange={(e) => {
                            const val = e.target.value;
                            setRuleSplitRows((prev) =>
                              prev.map((r) =>
                                r.key === row.key ? { ...r, percent: val } : r,
                              ),
                            );
                          }}
                          className="w-full bg-transparent text-xs tabular-nums text-foreground outline-none"
                        />
                        <span className="ml-1 text-xs text-muted-foreground">%</span>
                      </div>
                    )}

                    <div className="flex items-center justify-end gap-1">
                      {row.targetType === "category" ? (
                        <select
                          aria-label={`Rule split ${idx + 1} bucket`}
                          value={row.bucket}
                          onChange={(e) => {
                            const val = e.target.value as "" | "need" | "want" | "none";
                            setRuleSplitRows((prev) =>
                              prev.map((r) => (r.key === row.key ? { ...r, bucket: val } : r)),
                            );
                          }}
                          className="h-nav-row flex-1 rounded-md border border-border bg-background px-1 text-xs text-foreground"
                        >
                          <option value="">Default</option>
                          <option value="need">Need</option>
                          <option value="want">Want</option>
                          <option value="none">None</option>
                        </select>
                      ) : null}
                      <Button
                        type="button"
                        size="sm"
                        variant="outline"
                        aria-label={`Remove rule split ${idx + 1}`}
                        onClick={() =>
                          setRuleSplitRows((prev) => prev.filter((r) => r.key !== row.key))
                        }
                      >
                        <Trash2 className="size-icon-sm" aria-hidden="true" />
                      </Button>
                    </div>
                  </div>
                ))}

                <div className="flex items-center justify-between">
                  <Button
                    type="button"
                    size="sm"
                    variant="outline"
                    onClick={() =>
                      setRuleSplitRows((prev) => [
                        ...prev,
                        {
                          key: `rsplit-${Date.now()}-${prev.length}`,
                          targetType: "account",
                          categoryId: "",
                          accountId: "",
                          amount: "",
                          percent: "",
                          bucket: "",
                        },
                      ])
                    }
                  >
                    <Plus className="size-icon-sm" aria-hidden="true" />
                    Add split line
                  </Button>
                </div>
              </div>
            ) : null}
          </div>
        </section>

        {previewResult ? (
          <section className="flex flex-col gap-3 rounded-lg border border-border bg-surface-raised p-4">
            <div className="flex flex-wrap items-center justify-between gap-2">
              <h3 className="text-sm font-medium text-foreground">
                3. Matching lines preview
              </h3>
              <p className="text-xs font-medium text-foreground tabular-nums">
                Preview: matches {previewResult.matchedLines} line
                {previewResult.matchedLines === 1 ? "" : "s"} (
                {formatInr(previewResult.matchedAmount)});{" "}
                {previewResult.overriddenByManual} manual label
                {previewResult.overriddenByManual === 1 ? "" : "s"} will still win.
              </p>
            </div>
            <LinesPage
              embedded
              externalLines={previewResult.sample}
              emptyMessage="No statement lines match this rule."
              onExternalLinesUpdated={handlePreviewClick}
              defaultBulkEntryKind={previewBulkEntryKind}
              defaultBulkCategoryId={previewBulkCategoryId}
              defaultBulkBucket={previewBulkBucket}
            />
          </section>
        ) : null}

        <div className="flex flex-wrap items-center justify-end gap-2 border-t border-border pt-3">
          <Button
            type="button"
            size="sm"
            variant="outline"
            disabled={previewMutation.isPending}
            onClick={handlePreviewClick}
          >
            <Eye className="size-icon-sm" aria-hidden="true" />
            {previewMutation.isPending ? "Previewing..." : "Preview impact"}
          </Button>
          <Button
            type="button"
            size="sm"
            disabled={saveRuleMutation.isPending}
            onClick={() => saveRuleMutation.mutate()}
          >
            {saveRuleMutation.isPending ? "Saving..." : "Save rule"}
          </Button>
        </div>
      </div>
    ) : null;

  return (
    <div className="tt-reveal flex flex-col gap-6">
      <header className="flex flex-wrap items-start justify-between gap-4">
        <div>
          <h1 className="text-title font-medium text-foreground">Review</h1>
          <p className="mt-1 text-sm text-secondary-foreground">
            Group unknown payees into reusable rules, confirm transfers and loans, and clear items marked for later.
          </p>
        </div>
      </header>

      <nav
        aria-label="Review sections"
        className="inline-flex w-fit max-w-full flex-wrap gap-1 rounded-lg border border-border bg-surface-raised p-1"
      >
        {(
          [
            { id: "unknown", label: "Unknown payees", count: unknownGroups.length },
            { id: "transfers", label: "Transfers & loans", count: null },
            { id: "decide_later", label: "Decide later", count: null },
            {
              id: "rules",
              label: "Rules & counterparties",
              count: rules.filter((r) => !r.retired).length,
            },
            { id: "lines", label: "All lines", count: null },
          ] as const
        ).map((tab) => (
          <button
            key={tab.id}
            type="button"
            aria-current={activeTab === tab.id ? "page" : undefined}
            onClick={() => {
              setActiveTab(tab.id);
              if (searchParams.size > 0) {
                setSearchParams({}, { replace: true });
              }
              if (tab.id !== "unknown" && tab.id !== "rules") {
                closeRuleBuilder();
              } else if (tab.id === "unknown" && editingGroupKey === STANDALONE_RULE_KEY) {
                closeRuleBuilder();
              } else if (tab.id === "rules" && editingGroupKey !== null && editingGroupKey !== STANDALONE_RULE_KEY) {
                closeRuleBuilder();
              }
            }}
            className={cn(
              "tt-transition-action inline-flex shrink-0 items-center gap-1 rounded-md px-3 py-1 text-sm font-medium whitespace-nowrap outline-none focus-visible:ring-2 focus-visible:ring-primary/30",
              activeTab === tab.id
                ? "bg-card text-foreground"
                : "text-secondary-foreground hover:text-foreground",
            )}
          >
            <span>{tab.label}</span>
            {tab.count !== null ? (
              <span className="tabular-nums text-xs text-muted-foreground">({tab.count})</span>
            ) : null}
          </button>
        ))}
      </nav>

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

      <div className="min-h-review-panel">
      {activeTab === "unknown" ? (
        <div className="flex flex-col gap-5 xl:flex-row xl:items-start">
          <LineFilterBar
            layout="sidebar"
            ariaLabel="Filter unknown payees"
            accounts={visibleAccounts}
            accountIds={filters.accountIds}
            onAccountIdsChange={setAccountIds}
            from={filters.from}
            onFromChange={setFrom}
            to={filters.to}
            onToChange={setTo}
            minAmount={filters.minAmount}
            onMinAmountChange={setMinAmount}
            maxAmount={filters.maxAmount}
            onMaxAmountChange={setMaxAmount}
            direction={filters.direction}
            onDirectionChange={setDirection}
            searchClauses={filters.searchClauses}
            onSearchClausesChange={setSearchClauses}
            onReset={resetSharedFilters}
          />

          <div className="flex min-w-0 flex-1 flex-col gap-3">
            {editingGroupKey !== null &&
            editingGroupKey !== STANDALONE_RULE_KEY &&
            editingGroupSnapshot !== null &&
            !unknownGroups.some((g) => g.groupKey === editingGroupKey) ? (
              <article className="tt-glass-card rounded-xl border border-border p-5">
                <div className="flex flex-wrap items-start justify-between gap-4">
                  <div>
                    <div className="flex flex-wrap items-center gap-2">
                      <h2 className="text-base font-medium text-foreground">
                        {editingGroupSnapshot.displayGuess}
                      </h2>
                      <StatusBadge tone="ok" label="All lines labelled" />
                    </div>
                    <p className="mt-1 text-xs text-muted-foreground">
                      All transactions in this group are now labelled. Click Save rule below if you still want this rule for future imports.
                    </p>
                  </div>
                  {renderRuleToggleButton(true, () => {})}
                </div>
                {ruleBuilderPanel}
              </article>
            ) : null}

            {unknownQuery.isLoading ? (
              <div className="tt-glass-card rounded-xl border border-border p-6 text-sm text-muted-foreground">
                Grouping unlabelled payees...
              </div>
            ) : unknownGroups.length === 0 ? (
              <div className="tt-glass-card flex flex-col gap-4 rounded-xl border border-border p-6 text-sm text-secondary-foreground">
                <div className="flex flex-wrap items-center justify-between gap-4">
                  <div className="flex items-center gap-4">
                    <MascotIllustration size="sm" />
                    <span>
                      No unknown payee groups right now. Everything imported is either labelled, matched by a rule, or marked Decide later.
                    </span>
                  </div>
                  {renderRuleToggleButton(
                    editingGroupKey === STANDALONE_RULE_KEY,
                    openStandaloneRuleBuilder,
                  )}
                </div>
                {editingGroupKey === STANDALONE_RULE_KEY ? ruleBuilderPanel : null}
              </div>
            ) : (
              <section
                aria-label="Unknown payee groups"
                className="tt-glass-card overflow-hidden rounded-xl border border-border"
              >
                <div className="hidden grid-cols-12 gap-3 border-b border-border bg-surface-raised px-4 py-2 text-xs font-medium text-muted-foreground lg:grid">
                  <span className="col-span-3">Payee &amp; match rule</span>
                  <span className="col-span-2">Activity</span>
                  <span className="col-span-4">Sample transactions</span>
                  <span className="col-span-3 text-right">Actions</span>
                </div>
                <div className="divide-y divide-border">
                  {unknownGroups.map((group) => {
                    const isEditing = editingGroupKey === group.groupKey;
                    const hasOut = group.totalOut !== "0.00";
                    const hasIn = group.totalIn !== "0.00";
                    return (
                      <article key={group.groupKey} className="px-4 py-3">
                        <div className="grid grid-cols-1 gap-3 lg:grid-cols-12 lg:items-center">
                          <div className="flex min-w-0 flex-col gap-1 lg:col-span-3">
                            <h2 className="truncate text-sm font-medium text-foreground">
                              {group.displayGuess}
                            </h2>
                            <div className="flex min-w-0 items-center gap-1">
                              <StatusBadge
                                tone="neutral"
                                label={`${MATCH_FIELD_LABELS[group.matchField] ?? group.matchField}: ${group.pattern}`}
                                className="max-w-full truncate"
                              />
                              <CopyButton
                                value={group.pattern}
                                variant="ghost"
                                size="xs"
                                ariaLabel={`Copy pattern ${group.pattern}`}
                              />
                            </div>
                          </div>

                          <div className="flex flex-wrap items-baseline gap-x-3 gap-y-1 text-xs tabular-nums lg:col-span-2 lg:flex-col lg:gap-y-0">
                            <span className="font-medium text-foreground">
                              {group.lineCount} line{group.lineCount === 1 ? "" : "s"}
                            </span>
                            {hasOut ? (
                              <span className="text-secondary-foreground">
                                Out {formatInr(group.totalOut)}
                              </span>
                            ) : null}
                            {hasIn ? (
                              <span className="text-positive">
                                In {formatInr(group.totalIn)}
                              </span>
                            ) : null}
                            {!hasOut && !hasIn ? (
                              <span className="text-muted-foreground">₹0.00</span>
                            ) : null}
                          </div>

                          <ul className="flex min-w-0 flex-col gap-1 text-xs text-secondary-foreground lg:col-span-4">
                            {group.sample.map((sample) => (
                              <li
                                key={`${sample.accountId}:${sample.lineKey}`}
                                className="flex items-center justify-between gap-2"
                              >
                                <span className="min-w-0 truncate">
                                  <span className="tabular-nums text-muted-foreground">
                                    {formatDateOnly(sample.postingDate)}
                                  </span>{" "}
                                  · {sample.description}
                                </span>
                                <span className="flex shrink-0 items-center gap-1 font-medium text-foreground tabular-nums">
                                  <span>
                                    {sample.direction === "D" ? "-" : "+"}
                                    {formatInr(sample.amount)}
                                  </span>
                                  <LineSourceInfo
                                    sourceDocumentId={sample.sourceDocumentId}
                                    sourceFilename={sample.sourceFilename}
                                    onOpenPreview={() => {
                                      if (sample.sourceDocumentId !== null && sample.sourceFilename) {
                                        setPreviewSource({
                                          documentId: sample.sourceDocumentId,
                                          filename: sample.sourceFilename,
                                          accountId: sample.accountId,
                                          highlightLine: {
                                            postingDate: sample.postingDate,
                                            amount: sample.amount,
                                            direction: sample.direction,
                                            description: sample.description,
                                          },
                                        });
                                      }
                                    }}
                                  />
                                </span>
                              </li>
                            ))}
                          </ul>

                          <div className="flex flex-wrap items-center gap-2 lg:col-span-3 lg:justify-end">
                            {renderRuleToggleButton(isEditing, () => openRuleBuilderForGroup(group))}
                            <Button
                              type="button"
                              size="sm"
                              variant="outline"
                              disabled={decideLaterMutation.isPending}
                              onClick={() => decideLaterMutation.mutate(group)}
                            >
                              Decide later
                            </Button>
                          </div>
                        </div>

                        {isEditing ? (
                          <div className="mt-3 border-t border-border pt-3">{ruleBuilderPanel}</div>
                        ) : null}
                      </article>
                    );
                  })}
                </div>
              </section>
            )}
          </div>
        </div>
      ) : null}

      {activeTab === "transfers" ? <TransfersPanel embedded /> : null}

      {activeTab === "decide_later" ? <LinesPage initialLabelState="decide_later" embedded /> : null}

      {activeTab === "rules" ? (
        <section className="flex flex-col gap-6">
          <div className="tt-glass-card rounded-xl border border-border p-5">
            <div className="flex flex-wrap items-start justify-between gap-4">
              <div>
                <h2 className="text-base font-medium text-foreground">Counterparty rules</h2>
                <p className="mt-1 text-xs text-muted-foreground">
                  Sorted by priority (lowest wins, newest breaks ties). Manual labels always override rules.
                </p>
              </div>
              {renderRuleToggleButton(
                editingGroupKey === STANDALONE_RULE_KEY,
                openStandaloneRuleBuilder,
              )}
            </div>
            {editingGroupKey === STANDALONE_RULE_KEY ? ruleBuilderPanel : null}
            <div className="mt-4 overflow-x-auto">
              <table className="w-full border-collapse text-left text-sm">
                <thead>
                  <tr className="border-b border-border text-xs text-muted-foreground">
                    <th className="py-2 pr-3">
                      <SortableHeader
                        label="Priority"
                        active={ruleSortBy === "priority"}
                        direction={ruleSortDir}
                        onToggle={() => toggleRuleSort("priority")}
                      />
                    </th>
                    <th className="py-2 pr-3">
                      <SortableHeader
                        label="Counterparty"
                        active={ruleSortBy === "counterparty"}
                        direction={ruleSortDir}
                        onToggle={() => toggleRuleSort("counterparty")}
                      />
                    </th>
                    <th className="py-2 pr-3">
                      <SortableHeader
                        label="Match"
                        active={ruleSortBy === "match"}
                        direction={ruleSortDir}
                        onToggle={() => toggleRuleSort("match")}
                      />
                    </th>
                    <th className="py-2 pr-3 text-right">
                      <SortableHeader
                        label="Amount"
                        align="right"
                        active={ruleSortBy === "amount"}
                        direction={ruleSortDir}
                        onToggle={() => toggleRuleSort("amount")}
                      />
                    </th>
                    <th className="py-2 pr-3">
                      <SortableHeader
                        label="Effective"
                        active={ruleSortBy === "effective"}
                        direction={ruleSortDir}
                        onToggle={() => toggleRuleSort("effective")}
                      />
                    </th>
                    <th className="py-2 pr-3">
                      <SortableHeader
                        label="Status"
                        active={ruleSortBy === "status"}
                        direction={ruleSortDir}
                        onToggle={() => toggleRuleSort("status")}
                      />
                    </th>
                    <th className="py-2 text-right font-medium">Action</th>
                  </tr>
                </thead>
                <tbody>
                  {activeRules.length === 0 ? (
                    <tr>
                      <td colSpan={7} className="py-4 text-center text-xs text-muted-foreground">
                        No active rules.
                      </td>
                    </tr>
                  ) : (
                    activeRules.map((rule) => {
                      const cp = cpMap.get(rule.counterpartyId);
                      return (
                        <tr key={rule.id} className="border-b border-border last:border-b-0">
                          <td className="py-2.5 pr-3 tabular-nums">{rule.priority}</td>
                          <td className="py-2.5 pr-3 font-medium text-foreground">
                            {cp?.displayName ?? `#${rule.counterpartyId}`}
                          </td>
                          <td className="py-2 pr-3 text-xs text-secondary-foreground">
                            <span className="inline-flex items-center gap-1">
                              <span>
                                {MATCH_FIELD_LABELS[rule.matchField] ?? rule.matchField}: <code>{rule.pattern}</code>
                              </span>
                              <CopyButton
                                value={rule.pattern}
                                variant="ghost"
                                size="xs"
                                ariaLabel={`Copy pattern ${rule.pattern}`}
                              />
                            </span>
                          </td>
                          <td className="py-2.5 pr-3 text-right text-xs text-foreground tabular-nums">
                            <div className="flex flex-col items-end gap-0.5">
                              <span>{rule.amount ? formatInr(rule.amount) : "Any"}</span>
                              {rule.splits && rule.splits.length > 0 ? (
                                <StatusBadge
                                  tone="info"
                                  label={`${rule.splits.length} split (${rule.splitMode === "fixed" ? "₹" : "%"})`}
                                />
                              ) : null}
                            </div>
                          </td>
                          <td className="py-2.5 pr-3 text-xs text-muted-foreground">
                            {rule.effectiveFrom ? formatDateOnly(rule.effectiveFrom) : "All past"}
                          </td>
                          <td className="py-2.5 pr-3">
                            <StatusBadge
                              tone="ok"
                              label={rule.isSystem ? "System" : "Active"}
                            />
                          </td>
                          <td className="py-2.5 text-right">
                            <Button
                              type="button"
                              size="sm"
                              variant="outline"
                              disabled={retireRuleMutation.isPending}
                              onClick={() => retireRuleMutation.mutate(rule.id)}
                            >
                              <Trash2 className="size-icon-sm" aria-hidden="true" />
                              Retire
                            </Button>
                          </td>
                        </tr>
                      );
                    })
                  )}
                </tbody>
              </table>
            </div>
          </div>

          {retiredRules.length > 0 ? (
            <div className="tt-glass-card rounded-xl border border-border p-5">
              <button
                type="button"
                aria-expanded={showRetiredRules}
                onClick={() => setShowRetiredRules((prev) => !prev)}
                className="flex w-full items-center justify-between text-left"
              >
                <span className="inline-flex items-center gap-2 text-sm font-medium text-foreground">
                  {showRetiredRules ? (
                    <ChevronDown className="size-icon-sm text-muted-foreground" aria-hidden="true" />
                  ) : (
                    <ChevronRight className="size-icon-sm text-muted-foreground" aria-hidden="true" />
                  )}
                  Retired rules ({retiredRules.length})
                </span>
                <span className="text-xs text-muted-foreground">
                  {showRetiredRules ? "Hide" : "Show"}
                </span>
              </button>

              {showRetiredRules ? (
                <div className="mt-4 overflow-x-auto">
                  <table className="w-full border-collapse text-left text-sm">
                    <thead>
                      <tr className="border-b border-border text-xs text-muted-foreground">
                        <th className="py-2 pr-3 font-medium">Priority</th>
                        <th className="py-2 pr-3 font-medium">Counterparty</th>
                        <th className="py-2 pr-3 font-medium">Match</th>
                        <th className="py-2 pr-3 text-right font-medium">Amount</th>
                        <th className="py-2 pr-3 font-medium">Effective</th>
                        <th className="py-2 font-medium">Status</th>
                      </tr>
                    </thead>
                    <tbody>
                      {retiredRules.map((rule) => {
                        const cp = cpMap.get(rule.counterpartyId);
                        return (
                          <tr key={rule.id} className="border-b border-border last:border-b-0">
                            <td className="py-2.5 pr-3 tabular-nums text-muted-foreground">{rule.priority}</td>
                            <td className="py-2.5 pr-3 font-medium text-secondary-foreground">
                              {cp?.displayName ?? `#${rule.counterpartyId}`}
                            </td>
                            <td className="py-2.5 pr-3 text-xs text-muted-foreground">
                              {rule.matchField}: <code>{rule.pattern}</code>
                            </td>
                            <td className="py-2.5 pr-3 text-right text-xs text-muted-foreground tabular-nums">
                              {rule.amount ? formatInr(rule.amount) : "Any"}
                            </td>
                            <td className="py-2.5 pr-3 text-xs text-muted-foreground">
                              {rule.effectiveFrom ? formatDateOnly(rule.effectiveFrom) : "All past"}
                            </td>
                            <td className="py-2.5">
                              <StatusBadge tone="neutral" label="Retired" />
                            </td>
                          </tr>
                        );
                      })}
                    </tbody>
                  </table>
                </div>
              ) : null}
            </div>
          ) : null}

          <div className="tt-glass-card rounded-xl border border-border p-5">
            <h2 className="text-base font-medium text-foreground">Counterparties ({activeCounterparties.length})</h2>
            <div className="mt-3 grid gap-3 sm:grid-cols-2 lg:grid-cols-3">
              {activeCounterparties.map((cp) => (
                <div
                  key={cp.id}
                  className="flex items-center justify-between rounded-lg border border-border bg-background px-4 py-3 text-sm"
                >
                  <div>
                    <div className="font-medium text-foreground">{cp.displayName}</div>
                    <div className="text-xs text-muted-foreground">
                      {cp.kind} · {cp.defaultEntryKind ? (ENTRY_KIND_DISPLAY[cp.defaultEntryKind] ?? cp.defaultEntryKind) : "Auto"}
                    </div>
                  </div>
                  <StatusBadge tone="ok" label="Active" />
                </div>
              ))}
            </div>
          </div>
        </section>
      ) : null}

      {activeTab === "lines" ? <LinesPage initialLabelState="unlabelled" embedded /> : null}
      </div>

      <ImportPreviewDialog
        source={previewSource}
        accounts={accounts}
        onClose={() => setPreviewSource(null)}
      />
    </div>
  );
}
