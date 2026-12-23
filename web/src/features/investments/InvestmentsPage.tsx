import { useEffect, useMemo, useRef, useState, type FormEvent } from "react";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { Link } from "react-router";
import { ArrowUpRight, Plus, Search, Tag, Trash2, X } from "lucide-react";
import { LayoutGroup, motion, useReducedMotion } from "motion/react";
import {
  createSip,
  deleteCostAllocation,
  deleteSip,
  fetchAccounts,
  fetchInvestmentDetail,
  fetchInvestmentsOverview,
  updateInstrumentTags,
  updateSip,
  type InvestmentHolding,
  type MarketCapTier,
  type Sip,
  type SipFrequency,
} from "@/api/client";
import { ImportPreviewDialog, type ImportPreviewSource } from "@/features/import/ImportPreviewDialog";
import { LineSourceInfo } from "@/features/lines/LineSourceInfo";
import { formatDateOnly } from "@/lib/dates";
import { toDisplayErrorMessage } from "@/lib/errors";
import {
  compareMoneyStrings,
  formatGroupedIntegerDigits,
  formatInr,
  formatMoney,
  isNegativeMoney,
  isValidMoneyString,
  isZeroMoney,
  parsePaise,
  subtractMoneyStrings,
  sumMoneyStrings,
} from "@/lib/money";
import { cn } from "@/lib/utils";
import { Button } from "@/ui/button";
import { ConfirmPulse, useConfirmPulse } from "@/ui/confirm-pulse";
import { CopyButton } from "@/ui/copy-button";
import {
  DataTable,
  DataTableBody,
  DataTableCell,
  DataTableHead,
  DataTableHeaderCell,
  DataTableRow,
} from "@/ui/data-table";
import { DisclosurePanel } from "@/ui/disclosure-panel";
import { InrMoneyInput } from "@/ui/inr-money-input";
import { MascotIllustration } from "@/ui/mascot";
import { TT_DURATION_ACTION_S, TT_EASE } from "@/ui/motion-tokens";
import { EmptyState, ErrorState, LoadingState } from "@/ui/state-panels";
import { StatusBadge, type StatusTone } from "@/ui/status-badge";
import { TablePagination } from "@/ui/table-pagination";
import { HoldingValuationChart } from "./HoldingValuationChart";
import {
  apportionWholePercents,
  PortfolioAllocationCard,
  PortfolioPerformanceCard,
} from "./PortfolioCharts";
import {
  MARKET_CAP_OPTIONS,
  SECTOR_SUGGESTIONS,
  StockWalletCard,
} from "./StockWalletCard";

type HoldingTab = "mf" | "stock_in" | "bond" | "stock_us" | "other";
type HoldingSort = "value_desc" | "gain_desc" | "name_asc";

interface TabMeta {
  id: HoldingTab;
  label: string;
  colorVar: string;
}

const TABS: TabMeta[] = [
  { id: "mf", label: "Mutual funds", colorVar: "var(--chart-need)" },
  { id: "stock_in", label: "Stocks & ETFs", colorVar: "var(--chart-want)" },
  { id: "bond", label: "Bonds", colorVar: "var(--chart-savings)" },
  { id: "stock_us", label: "US stocks", colorVar: "var(--info)" },
  { id: "other", label: "NPS / Other", colorVar: "var(--chart-unclassified)" },
];

const HOLDING_KIND_LABELS: Record<string, string> = {
  mf: "Mutual fund",
  stock_in: "Indian stock",
  etf: "ETF",
  stock_us: "US stock",
  bond: "Bond",
  other: "Other",
};

const ENTRY_KIND_LABELS: Record<string, string> = {
  investment: "Investment",
  spend: "Spend",
  income: "Income",
  transfer: "Transfer",
  card_payment: "Card payment",
  refund: "Refund",
  adjustment: "Adjustment",
  opening_balance: "Opening balance",
  unclassified: "Unclassified",
};

const SNAPSHOT_ORIGIN_LABELS: Record<string, string> = {
  statement: "Statement",
  manual: "Manual",
  estimate: "Estimate",
};

const SIP_FREQUENCY_LABELS: Record<SipFrequency, string> = {
  monthly: "Monthly",
  quarterly: "Quarterly",
  weekly: "Weekly",
};

const ALLOCATION_KIND_LABELS: Record<string, string> = {
  initial: "Initial",
  buy: "Buy",
  sell: "Sell",
  adjustment: "Adjustment",
};

function formatHoldingKind(kind: string): string {
  return HOLDING_KIND_LABELS[kind] ?? kind;
}

function formatEntryKind(kind: string): string {
  return ENTRY_KIND_LABELS[kind] ?? kind;
}

function formatOriginLabel(origin: string): string {
  return SNAPSHOT_ORIGIN_LABELS[origin] ?? origin;
}

function formatMarketCapLabel(cap: string | null | undefined): string | null {
  if (!cap) {
    return null;
  }
  return MARKET_CAP_OPTIONS.find((opt) => opt.value === cap)?.label ?? cap;
}

function originTone(origin: string): StatusTone {
  switch (origin) {
    case "statement":
      return "ok";
    case "manual":
    case "estimate":
      return "warn";
    default:
      return "neutral";
  }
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

function formatUnits(raw: string | null, currency: string): string {
  if (!raw) {
    return "—";
  }
  const trimmed = raw.trim().replace(/(\.\d*?[1-9])0+$/, "$1").replace(/\.0+$/, "");
  const [intPart, fracPart] = trimmed.split(".");
  if (!/^\d+$/.test(intPart)) {
    return trimmed;
  }
  const groupedInt = formatGroupedIntegerDigits(intPart, currency);
  return fracPart ? `${groupedInt}.${fracPart}` : groupedInt;
}

function formatUnitPrice(raw: string | null, currency: string): string {
  if (!raw) {
    return "—";
  }
  const cleaned = raw.trim().replace(/(\.\d*?[1-9])0+$/, "$1").replace(/\.0+$/, "");
  const neg = cleaned.startsWith("-");
  const unsigned = neg ? cleaned.slice(1) : cleaned;
  const [intPart, fracPart = ""] = unsigned.split(".");
  const prefix = currency === "INR" ? "₹" : currency === "USD" ? "$" : `${currency} `;
  const sign = neg ? "-" : "";

  if (!/^\d+$/.test(intPart)) {
    return `${sign}${prefix}${unsigned}`;
  }
  const groupedInt = formatGroupedIntegerDigits(intPart, currency);
  return fracPart ? `${sign}${prefix}${groupedInt}.${fracPart}` : `${sign}${prefix}${groupedInt}`;
}

function formatSignedInr(value: string): string {
  if (isZeroMoney(value)) {
    return formatInr("0.00");
  }
  return isNegativeMoney(value) ? formatInr(value) : `+${formatInr(value)}`;
}

function formatPercent(value: number | null): string {
  if (value === null) {
    return "—";
  }
  const sign = value > 0 ? "+" : "";
  return `${sign}${value.toFixed(2)}%`;
}

function formatNativeMoney(value: string, currency: string): string {
  const neg = value.startsWith("-");
  const unsigned = neg ? value.slice(1) : value;
  const [intPart, fracRaw = ""] = unsigned.split(".");
  const fracPart = fracRaw.slice(0, 2).padEnd(2, "0");
  return formatMoney(`${neg ? "-" : ""}${intPart}.${fracPart}`, currency);
}

export interface DynamicPageMetrics {
  detailHeightPx: number;
  windowHeightPx: number;
  isSideBySide: boolean;
  headerHeightPx: number;
  cardHeightsPx: number[];
  listPaddingY?: number;
  gapPx?: number;
  footerHeightPx?: number;
  fallbackCardHeightPx?: number;
  defaultPageSize?: number;
  minCards?: number;
}

/**
 * Computes how many complete holding cards fit inside the available vertical space
 * beside the detail panel (or viewport height on stacked screens) without clipping
 * any card mid-row. Falls back to defaultPageSize when DOM layout metrics are 0.
 */
export function computeDynamicHoldingsPerPage({
  detailHeightPx,
  windowHeightPx,
  isSideBySide,
  headerHeightPx,
  cardHeightsPx,
  listPaddingY = 32,
  gapPx = 12,
  footerHeightPx = 44,
  fallbackCardHeightPx = 116,
  defaultPageSize = 8,
  minCards = 3,
}: DynamicPageMetrics): { withoutPaginationLimit: number; withPaginationLimit: number } {
  const measuredHeights = cardHeightsPx.filter((h) => h > 0);
  if (headerHeightPx <= 0 && measuredHeights.length === 0) {
    return {
      withoutPaginationLimit: defaultPageSize,
      withPaginationLimit: defaultPageSize,
    };
  }

  const avgCardHeight =
    measuredHeights.length > 0
      ? measuredHeights.reduce((sum, h) => sum + h, 0) / measuredHeights.length
      : fallbackCardHeightPx;
  const stride = avgCardHeight + gapPx;

  const sideBySideBudget = Math.max(detailHeightPx, Math.round(windowHeightPx * 0.7), 560);
  const stackedBudget = Math.max(460, Math.min(720, Math.round(windowHeightPx * 0.62)));
  const totalBudgetPx = isSideBySide ? sideBySideBudget : stackedBudget;

  const effectiveHeaderPx = headerHeightPx > 0 ? headerHeightPx : 104;
  const availableNoFooter = Math.max(
    avgCardHeight * minCards,
    totalBudgetPx - effectiveHeaderPx - listPaddingY,
  );
  const availableWithFooter = Math.max(
    avgCardHeight * minCards,
    availableNoFooter - footerHeightPx,
  );

  const withoutPaginationLimit = Math.max(
    minCards,
    Math.floor((availableNoFooter + gapPx) / stride),
  );
  const withPaginationLimit = Math.max(
    minCards,
    Math.floor((availableWithFooter + gapPx) / stride),
  );

  return { withoutPaginationLimit, withPaginationLimit };
}

export function InvestmentsPage() {
  const reducedMotion = useReducedMotion();
  const queryClient = useQueryClient();
  const [activeTab, setActiveTab] = useState<HoldingTab>("mf");
  const [holdingPage, setHoldingPage] = useState(1);
  const [layoutCapacity, setLayoutCapacity] = useState({
    withoutPaginationLimit: 8,
    withPaginationLimit: 8,
  });
  const [selectedInstrumentId, setSelectedInstrumentId] = useState<number | null>(null);
  const detailSectionRef = useRef<HTMLElement | null>(null);
  const listHeaderRef = useRef<HTMLDivElement | null>(null);
  const listCardsRef = useRef<HTMLDivElement | null>(null);
  const measuredCardHeightsRef = useRef<Map<number, number>>(new Map());
  const detailReadyRef = useRef(false);
  const pendingJumpInstrumentIdRef = useRef<number | null>(null);
  const [searchQuery, setSearchQuery] = useState("");
  const [sortBy, setSortBy] = useState<HoldingSort>("value_desc");
  const [showAddSip, setShowAddSip] = useState(false);
  const [showEditTags, setShowEditTags] = useState(false);
  const [tagSector, setTagSector] = useState("");
  const [tagMarketCap, setTagMarketCap] = useState<"" | MarketCapTier>("");
  const [tagError, setTagError] = useState<string | null>(null);
  const [previewSource, setPreviewSource] = useState<ImportPreviewSource | null>(null);
  const [sipFeedback, setSipFeedback] = useState<string | null>(null);
  const sipPulse = useConfirmPulse();
  const tagPulse = useConfirmPulse();

  // Add SIP form state
  const [sipPattern, setSipPattern] = useState("");
  const [sipAmount, setSipAmount] = useState("");
  const [sipMatchExact, setSipMatchExact] = useState(true);
  const [sipFrequency, setSipFrequency] = useState<SipFrequency>("monthly");
  const [sipDebitDay, setSipDebitDay] = useState("");
  const [sipSourceAccountId, setSipSourceAccountId] = useState("");
  const [sipStartDate, setSipStartDate] = useState("");
  const [sipError, setSipError] = useState<string | null>(null);

  const overviewQuery = useQuery({
    queryKey: ["investments", "overview"],
    queryFn: fetchInvestmentsOverview,
  });

  const accountsQuery = useQuery({
    queryKey: ["accounts", "all"],
    queryFn: () => fetchAccounts(true),
  });

  const holdings = overviewQuery.data?.holdings ?? [];
  const performance = overviewQuery.data?.performance ?? [];
  const wallet = overviewQuery.data?.wallet ?? {
    walletAccountId: null,
    walletAccountName: null,
    fundedInr: "0.00",
    allocatedToStocksInr: "0.00",
    unallocatedCashInr: "0.00",
  };

  const summary = useMemo(() => {
    const total = sumMoneyStrings(holdings.map((h) => h.valueInr));
    const withCost = holdings.filter((h) => h.costInr !== null);
    const costBasisTotal =
      withCost.length > 0 ? sumMoneyStrings(withCost.map((h) => h.costInr!)) : null;
    const valueOnCostBasis =
      withCost.length > 0 ? sumMoneyStrings(withCost.map((h) => h.valueInr)) : null;
    const totalGain =
      costBasisTotal !== null && valueOnCostBasis !== null
        ? subtractMoneyStrings(valueOnCostBasis, costBasisTotal)
        : null;

    const monthlySip = sumMoneyStrings(holdings.map((h) => h.monthlySipTotal));
    const activeSipCount = holdings.reduce((acc, h) => acc + h.activeSipCount, 0);
    const sipFundsCount = holdings.filter((h) => h.activeSipCount > 0).length;

    let latestAsOf: string | null = null;
    for (const h of holdings) {
      if (latestAsOf === null || h.asOf > latestAsOf) {
        latestAsOf = h.asOf;
      }
    }

    const tabTotals = TABS.map((tab) => {
      const items = holdings.filter((h) => matchesTab(h, tab.id));
      return {
        ...tab,
        count: items.length,
        total: sumMoneyStrings(items.map((h) => h.valueInr)),
      };
    });

    const percents = apportionWholePercents(tabTotals.map((t) => t.total));
    const tabBreakdown = tabTotals.map((tab, index) => ({
      ...tab,
      sharePct: percents[index] ?? 0,
    }));

    const topTab = [...tabBreakdown].sort((a, b) => b.sharePct - a.sharePct)[0];
    const topClassSummary =
      topTab && parsePaise(total) > 0n
        ? `Mostly in ${topTab.label.toLowerCase()} (${topTab.sharePct}%)`
        : "No holdings imported yet";

    return {
      total,
      costBasisTotal,
      costCoverageCount: withCost.length,
      totalGain,
      monthlySip,
      activeSipCount,
      sipFundsCount,
      latestAsOf,
      tabBreakdown,
      topClassSummary,
    };
  }, [holdings]);

  const tabHoldings = useMemo(
    () => holdings.filter((h) => matchesTab(h, activeTab)),
    [holdings, activeTab],
  );

  const visibleHoldings = useMemo(() => {
    const trimmed = searchQuery.trim().toLowerCase();
    const filtered = trimmed
      ? tabHoldings.filter(
          (h) =>
            h.name.toLowerCase().includes(trimmed) ||
            (h.isin ?? "").toLowerCase().includes(trimmed) ||
            (h.symbol ?? "").toLowerCase().includes(trimmed) ||
            (h.sector ?? "").toLowerCase().includes(trimmed) ||
            h.accountName.toLowerCase().includes(trimmed),
        )
      : tabHoldings;

    const sorted = [...filtered];
    sorted.sort((a, b) => {
      if (sortBy === "name_asc") {
        return a.name.localeCompare(b.name);
      }
      if (sortBy === "gain_desc") {
        const gainA = a.unrealisedGainInr ?? a.valueChangeInr;
        const gainB = b.unrealisedGainInr ?? b.valueChangeInr;
        if (gainA === null && gainB === null) {
          return compareMoneyStrings(b.valueInr, a.valueInr);
        }
        if (gainA === null) {
          return 1;
        }
        if (gainB === null) {
          return -1;
        }
        const cmp = compareMoneyStrings(gainB, gainA);
        return cmp !== 0 ? cmp : compareMoneyStrings(b.valueInr, a.valueInr);
      }
      const valueCmp = compareMoneyStrings(b.valueInr, a.valueInr);
      return valueCmp !== 0 ? valueCmp : a.name.localeCompare(b.name);
    });
    return sorted;
  }, [tabHoldings, searchQuery, sortBy]);

  const visibleValueTotal = useMemo(
    () => sumMoneyStrings(visibleHoldings.map((h) => h.valueInr)),
    [visibleHoldings],
  );

  const holdingShareByInstrumentId = useMemo(() => {
    const percents = apportionWholePercents(visibleHoldings.map((h) => h.valueInr));
    const map = new Map<number, number>();
    visibleHoldings.forEach((h, idx) => {
      map.set(h.instrumentId, percents[idx] ?? 0);
    });
    return map;
  }, [visibleHoldings]);

  const effectiveSelectedId = useMemo(() => {
    if (
      selectedInstrumentId !== null &&
      visibleHoldings.some((h) => h.instrumentId === selectedInstrumentId)
    ) {
      return selectedInstrumentId;
    }
    return visibleHoldings[0]?.instrumentId ?? tabHoldings[0]?.instrumentId ?? null;
  }, [selectedInstrumentId, visibleHoldings, tabHoldings]);

  const detailQuery = useQuery({
    queryKey: ["investments", "detail", effectiveSelectedId],
    queryFn: () => fetchInvestmentDetail(effectiveSelectedId!),
    enabled: effectiveSelectedId !== null,
  });

  detailReadyRef.current = !detailQuery.isLoading && Boolean(detailQuery.data);

  useEffect(() => {
    const measureLayout = () => {
      if (typeof window === "undefined") {
        return;
      }
      const headerEl = listHeaderRef.current;
      const cardsEl = listCardsRef.current;
      const detailEl = detailSectionRef.current;
      if (!headerEl && !cardsEl && !detailEl) {
        return;
      }

      if (cardsEl) {
        const cardNodes = cardsEl.querySelectorAll<HTMLElement>("[data-holding-card]");
        cardNodes.forEach((node) => {
          const idAttr = node.getAttribute("data-instrument-id");
          const idNum = idAttr ? Number(idAttr) : NaN;
          if (Number.isFinite(idNum) && node.offsetHeight > 0) {
            measuredCardHeightsRef.current.set(idNum, node.offsetHeight);
          }
        });
      }

      const relevantHeights: number[] = [];
      for (const item of visibleHoldings) {
        const measured = measuredCardHeightsRef.current.get(item.instrumentId);
        if (measured && measured > 0) {
          relevantHeights.push(measured);
        }
      }

      const nextDetailHeight =
        detailEl && detailReadyRef.current && detailEl.offsetHeight > 0
          ? detailEl.offsetHeight
          : 0;
      const isSideBySide =
        typeof window.matchMedia === "function"
          ? window.matchMedia("(min-width: 1280px)").matches
          : window.innerWidth >= 1280;

      const nextCapacity = computeDynamicHoldingsPerPage({
        detailHeightPx: nextDetailHeight,
        windowHeightPx: window.innerHeight || 768,
        isSideBySide,
        headerHeightPx: headerEl?.offsetHeight ?? 0,
        cardHeightsPx: relevantHeights,
      });

      setLayoutCapacity((prev) =>
        prev.withoutPaginationLimit === nextCapacity.withoutPaginationLimit &&
        prev.withPaginationLimit === nextCapacity.withPaginationLimit
          ? prev
          : nextCapacity,
      );
    };

    measureLayout();

    let observer: ResizeObserver | null = null;
    if (typeof ResizeObserver !== "undefined") {
      observer = new ResizeObserver(measureLayout);
      if (detailSectionRef.current) {
        observer.observe(detailSectionRef.current);
      }
      if (listHeaderRef.current) {
        observer.observe(listHeaderRef.current);
      }
      if (listCardsRef.current) {
        observer.observe(listCardsRef.current);
      }
    }

    window.addEventListener("resize", measureLayout);
    return () => {
      observer?.disconnect();
      window.removeEventListener("resize", measureLayout);
    };
  }, [visibleHoldings, effectiveSelectedId, detailQuery.data, showAddSip, showEditTags]);

  const needsHoldingPagination = visibleHoldings.length > layoutCapacity.withoutPaginationLimit;
  const holdingsPageSize = needsHoldingPagination
    ? layoutCapacity.withPaginationLimit
    : layoutCapacity.withoutPaginationLimit;
  const totalHoldingPages = Math.max(1, Math.ceil(visibleHoldings.length / holdingsPageSize));
  const safeHoldingPage = Math.min(holdingPage, totalHoldingPages);
  const pageStartIdx = (safeHoldingPage - 1) * holdingsPageSize;
  const pageEndIdx = Math.min(visibleHoldings.length, pageStartIdx + holdingsPageSize);
  const pagedHoldings = useMemo(
    () => visibleHoldings.slice(pageStartIdx, pageEndIdx),
    [visibleHoldings, pageStartIdx, pageEndIdx],
  );

  useEffect(() => {
    const targetId = pendingJumpInstrumentIdRef.current;
    if (targetId === null) {
      return;
    }
    const idx = visibleHoldings.findIndex((h) => h.instrumentId === targetId);
    pendingJumpInstrumentIdRef.current = null;
    if (idx >= 0) {
      const targetPage = Math.floor(idx / holdingsPageSize) + 1;
      setHoldingPage(targetPage);
    }
  }, [visibleHoldings, holdingsPageSize]);

  const bankAccounts = useMemo(
    () => (accountsQuery.data ?? []).filter((a) => !a.archived && a.kind === "savings"),
    [accountsQuery.data],
  );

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
    void queryClient.invalidateQueries({ queryKey: ["net-worth"] });
  }

  const createSipMutation = useMutation({
    mutationFn: createSip,
    onSuccess: (created) => {
      resetSipForm();
      setShowAddSip(false);
      setSipFeedback(`Saved SIP matching ${created.labelPattern}`);
      sipPulse.trigger();
      invalidateInvestments();
    },
    onError: (err) => {
      setSipError(toDisplayErrorMessage(err, "Could not add SIP"));
    },
  });

  const toggleSipMutation = useMutation({
    mutationFn: ({ sipId, active }: { sipId: number; active: boolean }) =>
      updateSip(sipId, { active }),
    onSuccess: (updated) => {
      setSipFeedback(updated.active ? "SIP resumed" : "SIP paused");
      sipPulse.trigger();
      invalidateInvestments();
    },
    onError: (err) => setSipError(toDisplayErrorMessage(err, "Could not update SIP")),
  });

  const deleteSipMutation = useMutation({
    mutationFn: (sipId: number) => deleteSip(sipId),
    onSuccess: () => {
      setSipFeedback("Removed SIP rule");
      sipPulse.trigger();
      invalidateInvestments();
    },
    onError: (err) => setSipError(toDisplayErrorMessage(err, "Could not delete SIP")),
  });

  const deleteAllocationMutation = useMutation({
    mutationFn: (allocationId: number) => deleteCostAllocation(allocationId),
    onSuccess: () => {
      invalidateInvestments();
    },
  });

  const updateTagsMutation = useMutation({
    mutationFn: ({
      instrumentId,
      sector,
      marketCap,
    }: {
      instrumentId: number;
      sector: string | null;
      marketCap: MarketCapTier | null;
    }) => updateInstrumentTags(instrumentId, { sector, marketCap }),
    onSuccess: () => {
      setTagError(null);
      setShowEditTags(false);
      tagPulse.trigger();
      invalidateInvestments();
    },
    onError: (err) => setTagError(toDisplayErrorMessage(err, "Could not update holding tags")),
  });

  function handleAddSip(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    setSipError(null);

    if (effectiveSelectedId === null) {
      return;
    }

    const pattern = sipPattern.trim();
    if (!pattern) {
      setSipError("Enter statement text to match, such as ICCL or the fund name.");
      return;
    }

    const normalizedAmount = normalizeAmount(sipAmount);
    if (!normalizedAmount || normalizedAmount === "0.00") {
      setSipError("Enter a valid positive SIP amount.");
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

  function handleSelectInstrumentFromWallet(instrumentId: number) {
    const match = holdings.find((h) => h.instrumentId === instrumentId);
    if (match) {
      const matchingTab = TABS.find((t) => matchesTab(match, t.id));
      if (matchingTab) {
        setActiveTab(matchingTab.id);
      }
    }
    pendingJumpInstrumentIdRef.current = instrumentId;
    setSelectedInstrumentId(instrumentId);
    setShowEditTags(false);
    setShowAddSip(false);
  }

  const activeTabMeta = TABS.find((t) => t.id === activeTab) ?? TABS[0];

  return (
    <div className="tt-reveal flex flex-col gap-6">
      <header className="flex flex-col gap-4 sm:flex-row sm:items-start sm:justify-between">
        <div className="min-w-0 flex-1">
          <h1 className="text-title font-medium text-foreground">Investments</h1>
          <p className="mt-1 text-sm text-secondary-foreground">
            Track portfolio growth over time, market &amp; sector mix, broker wallet cash allocations, and SIP
            reconciliation.
          </p>
        </div>
        <Button asChild variant="outline" size="sm" className="shrink-0 self-start">
          <Link to="/import">
            <span>Import CAS / Holdings</span>
            <ArrowUpRight className="size-icon-sm" strokeWidth={1.5} aria-hidden="true" />
          </Link>
        </Button>
      </header>

      {overviewQuery.isError ? (
        <ErrorState
          title="Could not load investments"
          message={toDisplayErrorMessage(overviewQuery.error, "Unable to fetch holdings right now.")}
          onRetry={() => void overviewQuery.refetch()}
        />
      ) : null}

      {/* Bento Cockpit Row 1: Deep Pine-Ink Performance Hero + Market/Sector Donut */}
      <div className="grid grid-cols-1 gap-4 xl:grid-cols-12">
        <PortfolioPerformanceCard
          holdings={holdings}
          performance={performance}
          totalValueInr={summary.total}
          costBasisTotal={summary.costBasisTotal}
          costCoverageCount={summary.costCoverageCount}
          totalGainInr={summary.totalGain}
          latestAsOf={summary.latestAsOf}
          topClassSummary={summary.topClassSummary}
        />

        <PortfolioAllocationCard
          holdings={holdings}
          totalValueInr={summary.total}
          onSelectSector={(sectorLabel) => {
            setSearchQuery(sectorLabel);
            setHoldingPage(1);
          }}
        />
      </div>

      {/* Bento Cockpit Row 2: Broker Cash & Cost Allocation + Active SIPs */}
      <div className="grid grid-cols-1 gap-4 lg:grid-cols-12">
        <StockWalletCard
          holdings={holdings}
          accounts={accountsQuery.data ?? []}
          wallet={wallet}
          onSelectInstrument={handleSelectInstrumentFromWallet}
        />

        <section
          aria-label="Active SIP commitment"
          className="tt-glass-card flex flex-col justify-between gap-4 rounded-xl border border-border p-5 lg:col-span-4"
        >
          <div>
            <p className="text-xs text-muted-foreground">Active SIPs</p>
            <p className="mt-1 text-figure font-medium tabular-nums text-foreground">
              {formatInr(summary.monthlySip)}/mo
            </p>
            <p className="mt-2 text-xs text-secondary-foreground tabular-nums">
              {summary.activeSipCount > 0
                ? `${summary.activeSipCount} active rule${summary.activeSipCount === 1 ? "" : "s"} linked across ${summary.sipFundsCount} fund${summary.sipFundsCount === 1 ? "" : "s"}`
                : "No active SIP rules linked yet"}
            </p>
          </div>

          <div className="border-t border-border pt-3 text-xs text-muted-foreground">
            Open any mutual fund below to link clearing narrations (ICCL, BSE StAR, or AMC debits) directly to
            your statement lines.
          </div>
        </section>
      </div>

      {/* Compact Asset-Class Selector Strip */}
      <LayoutGroup id="investments-category-tabs">
        <div
          className="flex flex-wrap items-center gap-2"
          role="tablist"
          aria-label="Investment categories"
        >
          {summary.tabBreakdown.map((tab) => {
            const isSelected = activeTab === tab.id;
            const hasHoldings = tab.count > 0 || parsePaise(tab.total) > 0n;
            return (
              <button
                key={tab.id}
                type="button"
                role="tab"
                aria-selected={isSelected}
                onClick={() => {
                  setActiveTab(tab.id);
                  setHoldingPage(1);
                  setShowAddSip(false);
                  setShowEditTags(false);
                  setSipError(null);
                }}
                className={cn(
                  "tt-transition-action tt-card-lift relative inline-flex items-center gap-2 rounded-lg border px-3 py-2 text-xs whitespace-nowrap outline-none focus-visible:ring-2 focus-visible:ring-primary/30",
                  isSelected
                    ? "border-primary text-foreground font-medium"
                    : "tt-glass-card border-border text-secondary-foreground hover:bg-surface-raised hover:text-foreground",
                )}
              >
                {isSelected ? (
                  <motion.span
                    layoutId="tt-investments-tab-pill"
                    aria-hidden="true"
                    transition={
                      reducedMotion
                        ? { duration: 0 }
                        : { duration: TT_DURATION_ACTION_S, ease: TT_EASE }
                    }
                    className="absolute inset-0 rounded-lg bg-primary-soft"
                  />
                ) : null}
                <span
                  aria-hidden="true"
                  style={{ backgroundColor: tab.colorVar }}
                  className="relative z-10 inline-block size-2 shrink-0 rounded-sm"
                />
                <span className="relative z-10">{tab.label}</span>
                <span className="relative z-10 font-mono text-muted-foreground tabular-nums">({tab.count})</span>
                {hasHoldings ? (
                  <span className="relative z-10 font-medium tabular-nums text-foreground">
                    · {formatInr(tab.total)}
                  </span>
                ) : null}
              </button>
            );
          })}
        </div>
      </LayoutGroup>

      {overviewQuery.isLoading ? (
        <LoadingState label="Loading holdings..." />
      ) : tabHoldings.length === 0 ? (
        <EmptyState
          illustration={<MascotIllustration size="md" />}
          title={`No ${activeTabMeta.label.toLowerCase()} imported yet`}
          description={
            <>
              Import a CDSL CAS PDF (or INDmoney holdings file for US stocks) on{" "}
              <Link to="/import" className="font-medium text-primary underline">
                Import
              </Link>{" "}
              to populate this category.
            </>
          }
        />
      ) : (
        <div className="grid grid-cols-1 gap-6 xl:grid-cols-12 xl:items-start">
          {/* Holdings list */}
          <aside
            className="tt-glass-card flex flex-col overflow-hidden rounded-xl border border-border xl:col-span-5"
            aria-label="Holdings list"
          >
            <div ref={listHeaderRef} className="flex flex-col gap-3 border-b border-border p-4">
              <div className="flex items-center justify-between gap-2">
                <h2 className="text-sm font-medium text-foreground">{activeTabMeta.label}</h2>
                <span className="text-xs text-muted-foreground tabular-nums">
                  {needsHoldingPagination
                    ? `${pageStartIdx + 1}–${pageEndIdx} of ${visibleHoldings.length}`
                    : `${visibleHoldings.length} of ${tabHoldings.length}`}{" "}
                  · {formatInr(visibleValueTotal)}
                </span>
              </div>

              <div className="grid grid-cols-1 gap-2 sm:grid-cols-2">
                <div className="tt-transition-action flex h-nav-row items-center gap-2 rounded-md border border-input bg-input-bg px-3 focus-within:border-primary focus-within:ring-2 focus-within:ring-primary/30">
                  <Search
                    className="size-icon-sm shrink-0 text-muted-foreground"
                    strokeWidth={1.5}
                    aria-hidden="true"
                  />
                  <input
                    type="text"
                    value={searchQuery}
                    onChange={(e) => {
                      setSearchQuery(e.target.value);
                      setHoldingPage(1);
                    }}
                    aria-label="Search holdings"
                    placeholder="Search name, ISIN, sector"
                    className="h-full min-w-0 flex-1 bg-transparent text-xs text-foreground placeholder:text-muted-foreground outline-none"
                  />
                  {searchQuery ? (
                    <button
                      type="button"
                      aria-label="Clear search"
                      onClick={() => {
                        setSearchQuery("");
                        setHoldingPage(1);
                      }}
                      className="tt-transition-action shrink-0 text-muted-foreground hover:text-foreground"
                    >
                      <X className="size-icon-sm" strokeWidth={1.5} aria-hidden="true" />
                    </button>
                  ) : null}
                </div>

                <select
                  aria-label="Sort holdings"
                  value={sortBy}
                  onChange={(e) => {
                    setSortBy(e.target.value as HoldingSort);
                    setHoldingPage(1);
                  }}
                  className="h-nav-row w-full rounded-md border border-input bg-input-bg px-3 text-xs text-foreground outline-none focus:border-primary focus:ring-2 focus:ring-primary/30"
                >
                  <option value="value_desc">Value: high to low</option>
                  <option value="gain_desc">Gain: high to low</option>
                  <option value="name_asc">Name: A to Z</option>
                </select>
              </div>
            </div>

            <div ref={listCardsRef} className="flex flex-col gap-3 p-4">
              {visibleHoldings.length === 0 ? (
                <div className="rounded-lg border border-border bg-card p-5 text-sm text-secondary-foreground">
                  No holdings match the current search.{" "}
                  <button
                    type="button"
                    onClick={() => {
                      setSearchQuery("");
                      setHoldingPage(1);
                    }}
                    className="font-medium text-primary underline"
                  >
                    Clear search
                  </button>
                </div>
              ) : (
                <motion.div
                  key={`${activeTab}-${sortBy}-${safeHoldingPage}-${searchQuery}`}
                  initial={reducedMotion ? false : { opacity: 0, y: 4 }}
                  animate={{ opacity: 1, y: 0 }}
                  transition={{ duration: reducedMotion ? 0 : TT_DURATION_ACTION_S, ease: TT_EASE }}
                  className="flex flex-col gap-3"
                >
                  {pagedHoldings.map((item) => {
                  const isSelected = item.instrumentId === effectiveSelectedId;
                  const classShare = holdingShareByInstrumentId.get(item.instrumentId) ?? 0;
                  const capLabel = formatMarketCapLabel(item.marketCap);
                  return (
                    <button
                      key={item.instrumentId}
                      type="button"
                      data-holding-card="true"
                      data-instrument-id={item.instrumentId}
                      aria-current={isSelected ? "true" : undefined}
                      onClick={() => {
                        setSelectedInstrumentId(item.instrumentId);
                        setShowAddSip(false);
                        setShowEditTags(false);
                        setSipError(null);
                      }}
                      className={cn(
                        "tt-transition-action flex w-full min-w-0 flex-col gap-3 rounded-lg border p-4 text-left outline-none focus-visible:ring-2 focus-visible:ring-primary/30",
                        isSelected
                          ? "border-primary bg-primary-soft"
                          : "border-border bg-card hover:bg-surface-raised",
                      )}
                    >
                      <div className="flex items-start justify-between gap-3">
                        <div className="min-w-0 flex-1">
                          <span className="block text-sm font-medium text-foreground">
                            {item.name}
                          </span>
                          <span className="mt-1 block text-xs text-muted-foreground">
                            {item.accountName}
                            {item.symbol ? ` · ${item.symbol}` : ""}
                            {item.sector ? ` · ${item.sector}` : ""}
                            {capLabel ? ` · ${capLabel}` : ""}
                          </span>
                        </div>
                        <div className="shrink-0 text-right tabular-nums">
                          <span className="block text-sm font-medium text-foreground whitespace-nowrap">
                            {formatInr(item.valueInr)}
                          </span>
                          <span className="mt-1 block text-xs text-muted-foreground whitespace-nowrap">
                            {classShare}% of tab
                          </span>
                        </div>
                      </div>

                      <div className="flex flex-wrap items-center justify-between gap-2 border-t border-border pt-2 text-xs">
                        <span className="tabular-nums text-secondary-foreground">
                          {formatUnits(item.units, item.currency)} units @{" "}
                          {formatUnitPrice(item.price, item.currency)}
                        </span>
                        {item.unrealisedGainInr !== null ? (
                          <span
                            className={cn(
                              "font-medium tabular-nums whitespace-nowrap",
                              isNegativeMoney(item.unrealisedGainInr)
                                ? "text-destructive"
                                : "text-positive",
                            )}
                          >
                            {formatSignedInr(item.unrealisedGainInr)} (
                            {formatPercent(item.unrealisedGainPercent)})
                          </span>
                        ) : item.valueChangeInr !== null ? (
                          <span
                            className={cn(
                              "font-medium tabular-nums whitespace-nowrap",
                              isNegativeMoney(item.valueChangeInr)
                                ? "text-destructive"
                                : "text-positive",
                            )}
                          >
                            {formatSignedInr(item.valueChangeInr)} vs prev
                          </span>
                        ) : null}
                      </div>

                      {item.activeSipCount > 0 ? (
                        <div>
                          <StatusBadge
                            tone="info"
                            label={`${item.activeSipCount} SIP · ${formatInr(item.monthlySipTotal)}/mo`}
                          />
                        </div>
                      ) : null}
                    </button>
                  );
                })}
                </motion.div>
              )}
            </div>

            {needsHoldingPagination ? (
              <TablePagination
                ariaLabel="Holdings list pagination"
                page={safeHoldingPage}
                totalPages={totalHoldingPages}
                onPageChange={setHoldingPage}
              />
            ) : null}
          </aside>

          {/* Holding detail */}
          <section
            ref={detailSectionRef}
            className="tt-glass-card flex flex-col gap-5 rounded-xl border border-border p-5 xl:col-span-7"
          >
            {detailQuery.isLoading || !detailQuery.data ? (
              <LoadingState label="Loading holding details..." />
            ) : (
              <>
                <div className="flex flex-wrap items-start justify-between gap-4 border-b border-border pb-4">
                  <div className="min-w-0 flex-1">
                    <div className="flex flex-wrap items-center gap-2">
                      <StatusBadge
                        tone="neutral"
                        label={formatHoldingKind(detailQuery.data.holding.kind)}
                      />
                      <StatusBadge
                        tone={originTone(detailQuery.data.holding.origin)}
                        label={formatOriginLabel(detailQuery.data.holding.origin)}
                      />
                      {detailQuery.data.holding.sector ? (
                        <StatusBadge tone="info" label={detailQuery.data.holding.sector} />
                      ) : null}
                      {formatMarketCapLabel(detailQuery.data.holding.marketCap) ? (
                        <StatusBadge
                          tone="neutral"
                          label={formatMarketCapLabel(detailQuery.data.holding.marketCap)!}
                        />
                      ) : null}
                      {detailQuery.data.holding.isin ? (
                        <span className="inline-flex items-center gap-1 font-mono text-xs text-muted-foreground">
                          <span>{detailQuery.data.holding.isin}</span>
                          <CopyButton
                            value={detailQuery.data.holding.isin}
                            variant="ghost"
                            size="xs"
                            ariaLabel={`Copy ISIN ${detailQuery.data.holding.isin}`}
                          />
                        </span>
                      ) : null}
                      {detailQuery.data.holding.symbol ? (
                        <span className="inline-flex items-center gap-1 font-mono text-xs text-muted-foreground">
                          <span>{detailQuery.data.holding.symbol}</span>
                          <CopyButton
                            value={detailQuery.data.holding.symbol}
                            variant="ghost"
                            size="xs"
                            ariaLabel={`Copy symbol ${detailQuery.data.holding.symbol}`}
                          />
                        </span>
                      ) : null}
                    </div>

                    <div className="mt-2 flex flex-wrap items-center gap-2">
                      <h2 className="text-base font-medium text-foreground">
                        {detailQuery.data.holding.name}
                      </h2>
                      <ConfirmPulse active={tagPulse.active} pulseKey={tagPulse.pulseKey}>
                        <Button
                          type="button"
                          size="xs"
                          variant="outline"
                          onClick={() => {
                            if (!showEditTags) {
                              setTagSector(detailQuery.data.holding.sector ?? "");
                              setTagMarketCap(
                                (detailQuery.data.holding.marketCap ?? "") as "" | MarketCapTier,
                              );
                              setTagError(null);
                            }
                            setShowEditTags((prev) => !prev);
                          }}
                        >
                          <Tag className="size-icon-sm" strokeWidth={1.5} aria-hidden="true" />
                          {showEditTags ? "Close tags" : "Edit sector / cap"}
                        </Button>
                      </ConfirmPulse>
                    </div>
                    <p className="mt-1 text-xs text-muted-foreground">
                      {detailQuery.data.holding.accountName} · As of{" "}
                      {formatDateOnly(detailQuery.data.holding.asOf)}
                    </p>
                  </div>

                  <div className="shrink-0 text-right">
                    <p className="text-xs text-muted-foreground">Current value</p>
                    <p className="mt-1 text-figure font-medium tabular-nums text-foreground whitespace-nowrap">
                      {formatInr(detailQuery.data.holding.valueInr)}
                    </p>
                    {detailQuery.data.holding.unrealisedGainInr !== null ? (
                      <p
                        className={cn(
                          "mt-1 text-xs font-medium tabular-nums",
                          isNegativeMoney(detailQuery.data.holding.unrealisedGainInr)
                            ? "text-destructive"
                            : "text-positive",
                        )}
                      >
                        {formatSignedInr(detailQuery.data.holding.unrealisedGainInr)} (
                        {formatPercent(detailQuery.data.holding.unrealisedGainPercent)})
                      </p>
                    ) : null}
                  </div>
                </div>

                {/* Inline Sector & Market Cap tag editor */}
                <DisclosurePanel open={showEditTags}>
                  <form
                    onSubmit={(e) => {
                      e.preventDefault();
                      updateTagsMutation.mutate({
                        instrumentId: detailQuery.data.holding.instrumentId,
                        sector: tagSector.trim() || null,
                        marketCap: tagMarketCap || null,
                      });
                    }}
                    className="flex flex-wrap items-end gap-3 rounded-lg border border-border bg-surface-raised p-4"
                  >
                    <datalist id="tt-detail-sector-presets">
                      {SECTOR_SUGGESTIONS.map((s) => (
                        <option key={s} value={s} />
                      ))}
                    </datalist>

                    <label className="flex min-w-44 flex-1 flex-col gap-1 text-xs font-medium text-foreground">
                      Sector
                      <input
                        type="text"
                        list="tt-detail-sector-presets"
                        aria-label="Holding sector"
                        value={tagSector}
                        placeholder="Financials, IT & Tech..."
                        onChange={(e) => setTagSector(e.target.value)}
                        className="h-nav-row rounded-md border border-input bg-input-bg px-3 text-xs font-normal text-foreground"
                      />
                    </label>

                    <label className="flex min-w-36 flex-col gap-1 text-xs font-medium text-foreground">
                      Market cap tier
                      <select
                        aria-label="Holding market cap tier"
                        value={tagMarketCap}
                        onChange={(e) => setTagMarketCap(e.target.value as "" | MarketCapTier)}
                        className="h-nav-row rounded-md border border-input bg-input-bg px-3 text-xs font-normal text-foreground"
                      >
                        {MARKET_CAP_OPTIONS.map((opt) => (
                          <option key={opt.value || "untagged"} value={opt.value}>
                            {opt.label}
                          </option>
                        ))}
                      </select>
                    </label>

                    <div className="flex gap-2">
                      <Button type="submit" size="sm" disabled={updateTagsMutation.isPending}>
                        {updateTagsMutation.isPending ? "Saving..." : "Save tags"}
                      </Button>
                      <Button
                        type="button"
                        size="sm"
                        variant="outline"
                        onClick={() => setShowEditTags(false)}
                      >
                        Cancel
                      </Button>
                    </div>

                    {tagError ? (
                      <p role="alert" className="w-full text-xs font-medium text-destructive">
                        {tagError}
                      </p>
                    ) : null}
                  </form>
                </DisclosurePanel>

                {/* Spacious 2-column detail metrics */}
                <div className="grid grid-cols-1 gap-3 sm:grid-cols-2">
                  <div className="rounded-lg border border-border bg-card p-4">
                    <p className="text-xs text-muted-foreground">
                      Units &amp; {detailQuery.data.holding.kind === "mf" ? "NAV" : "price"}
                    </p>
                    <p className="mt-1 text-base font-medium tabular-nums text-foreground">
                      {formatUnits(
                        detailQuery.data.holding.units,
                        detailQuery.data.holding.currency,
                      )}{" "}
                      units
                    </p>
                    <p className="mt-1 text-xs tabular-nums text-muted-foreground">
                      At{" "}
                      {formatUnitPrice(
                        detailQuery.data.holding.price,
                        detailQuery.data.holding.currency,
                      )}
                    </p>
                  </div>

                  <div className="rounded-lg border border-border bg-card p-4">
                    <p className="text-xs text-muted-foreground">Invested cost</p>
                    <p className="mt-1 text-base font-medium tabular-nums text-foreground">
                      {detailQuery.data.holding.costInr
                        ? formatInr(detailQuery.data.holding.costInr)
                        : "Not in CAS"}
                    </p>
                    <p className="mt-1 text-xs tabular-nums text-muted-foreground">
                      {detailQuery.data.holding.costSource === "allocated"
                        ? "Allocated via broker wallet / manual entries"
                        : detailQuery.data.holding.unrealisedGainInr !== null
                          ? `Unrealised gain ${formatSignedInr(detailQuery.data.holding.unrealisedGainInr)}`
                          : "Use Deploy broker cash above to assign stock cost"}
                    </p>
                  </div>

                  <div className="rounded-lg border border-border bg-card p-4">
                    <p className="text-xs text-muted-foreground">Change vs previous</p>
                    <p
                      className={cn(
                        "mt-1 text-base font-medium tabular-nums",
                        detailQuery.data.holding.valueChangeInr === null
                          ? "text-muted-foreground"
                          : isNegativeMoney(detailQuery.data.holding.valueChangeInr)
                            ? "text-destructive"
                            : "text-positive",
                      )}
                    >
                      {detailQuery.data.holding.valueChangeInr !== null
                        ? formatSignedInr(detailQuery.data.holding.valueChangeInr)
                        : "—"}
                    </p>
                    <p className="mt-1 text-xs tabular-nums text-muted-foreground">
                      {detailQuery.data.holding.previousAsOf
                        ? `Since ${formatDateOnly(detailQuery.data.holding.previousAsOf)}`
                        : "Single snapshot recorded"}
                    </p>
                  </div>

                  <div className="rounded-lg border border-border bg-card p-4">
                    <p className="text-xs text-muted-foreground">Custody &amp; history</p>
                    <p className="mt-1 text-base font-medium text-foreground">
                      {detailQuery.data.holding.accountName}
                    </p>
                    <p className="mt-1 text-xs tabular-nums text-muted-foreground">
                      {detailQuery.data.holding.historyCount} snapshot
                      {detailQuery.data.holding.historyCount === 1 ? "" : "s"} ·{" "}
                      {detailQuery.data.holding.currency}
                    </p>
                  </div>
                </div>

                {/* Per-holding trajectory chart */}
                <HoldingValuationChart
                  holdingName={detailQuery.data.holding.name}
                  currency={detailQuery.data.holding.currency}
                  snapshots={detailQuery.data.snapshots}
                />

                {/* Stock Cost Allocations History (when present) */}
                {detailQuery.data.allocations.length > 0 ? (
                  <div className="border-t border-border pt-4">
                    <h3 className="mb-2 text-sm font-medium text-foreground">
                      Cost basis allocations ({detailQuery.data.allocations.length})
                    </h3>
                    <div className="overflow-hidden rounded-lg border border-border bg-card px-4 py-1">
                      <DataTable ariaLabel="Cost basis allocations" tableClassName="text-xs">
                        <DataTableHead>
                          <tr>
                            <DataTableHeaderCell>Date</DataTableHeaderCell>
                            <DataTableHeaderCell>Kind</DataTableHeaderCell>
                            <DataTableHeaderCell>Source wallet</DataTableHeaderCell>
                            <DataTableHeaderCell>Note</DataTableHeaderCell>
                            <DataTableHeaderCell align="right">Amount</DataTableHeaderCell>
                            <DataTableHeaderCell align="right">Action</DataTableHeaderCell>
                          </tr>
                        </DataTableHead>
                        <DataTableBody>
                          {detailQuery.data.allocations.map((alloc) => (
                            <DataTableRow key={alloc.id} dense>
                              <DataTableCell className="whitespace-nowrap tabular-nums text-foreground">
                                {formatDateOnly(alloc.allocationDate)}
                              </DataTableCell>
                              <DataTableCell>
                                <StatusBadge
                                  tone={alloc.kind === "sell" ? "warn" : "info"}
                                  label={ALLOCATION_KIND_LABELS[alloc.kind] ?? alloc.kind}
                                />
                              </DataTableCell>
                              <DataTableCell className="whitespace-nowrap text-secondary-foreground">
                                {alloc.sourceAccountName ?? "Standalone"}
                              </DataTableCell>
                              <DataTableCell className="text-muted-foreground">
                                {alloc.note ?? "—"}
                              </DataTableCell>
                              <DataTableCell align="right" numeric className="font-medium text-foreground">
                                {formatSignedInr(alloc.amountInr)}
                              </DataTableCell>
                              <DataTableCell align="right">
                                <Button
                                  type="button"
                                  size="xs"
                                  variant="outline"
                                  aria-label={`Delete cost allocation ${alloc.id}`}
                                  onClick={() => deleteAllocationMutation.mutate(alloc.id)}
                                >
                                  <Trash2
                                    className="size-icon-sm text-destructive"
                                    strokeWidth={1.5}
                                    aria-hidden="true"
                                  />
                                </Button>
                              </DataTableCell>
                            </DataTableRow>
                          ))}
                        </DataTableBody>
                      </DataTable>
                    </div>
                  </div>
                ) : null}

                {/* SIPs & matched bank lines (Mutual Funds & ETFs only) */}
                {isSipEligible(detailQuery.data.holding) ? (
                  <div className="flex flex-col gap-4 border-t border-border pt-4">
                    <div className="flex flex-wrap items-center justify-between gap-3">
                      <div className="min-w-0">
                        <h3 className="text-sm font-medium text-foreground">
                          SIPs &amp; linked statement lines
                        </h3>
                        <p className="mt-1 text-xs text-muted-foreground">
                          Connect recurring bank debits to this fund using statement text and amount.
                        </p>
                      </div>
                      <ConfirmPulse active={sipPulse.active} pulseKey={sipPulse.pulseKey}>
                        <Button
                          type="button"
                          size="sm"
                          variant={showAddSip ? "outline" : "default"}
                          onClick={() => {
                            setShowAddSip((prev) => !prev);
                            setSipError(null);
                          }}
                        >
                          <Plus className="size-icon-sm" strokeWidth={1.5} aria-hidden="true" />
                          {showAddSip ? "Close form" : "Add SIP"}
                        </Button>
                      </ConfirmPulse>
                    </div>

                    {sipFeedback ? (
                      <p role="status" className="text-xs font-medium text-positive">
                        {sipFeedback}
                      </p>
                    ) : null}

                    <DisclosurePanel open={showAddSip}>
                      <form
                        onSubmit={handleAddSip}
                        className="flex flex-col gap-4 rounded-lg border border-border bg-surface-raised p-4"
                      >
                        <div className="grid grid-cols-1 gap-3 sm:grid-cols-2">
                          <label className="flex flex-col gap-1 text-xs font-medium text-foreground">
                            Statement text to match
                            <input
                              type="text"
                              value={sipPattern}
                              onChange={(e) => setSipPattern(e.target.value)}
                              placeholder="ICCL, BSE StAR, or fund name"
                              className="h-nav-row rounded-md border border-input bg-input-bg px-3 text-xs font-normal text-foreground outline-none focus:border-primary focus:ring-2 focus:ring-primary/30"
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
                              className="h-nav-row rounded-md border border-input bg-input-bg px-2 text-xs font-normal text-foreground outline-none focus:border-primary focus:ring-2 focus:ring-primary/30"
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
                              placeholder="5"
                              className="h-nav-row rounded-md border border-input bg-input-bg px-3 text-xs font-normal text-foreground outline-none focus:border-primary focus:ring-2 focus:ring-primary/30"
                            />
                          </label>
                          <label className="flex flex-col gap-1 text-xs font-medium text-foreground">
                            Bank account (optional)
                            <select
                              value={sipSourceAccountId}
                              onChange={(e) => setSipSourceAccountId(e.target.value)}
                              className="h-nav-row rounded-md border border-input bg-input-bg px-2 text-xs font-normal text-foreground outline-none focus:border-primary focus:ring-2 focus:ring-primary/30"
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
                              className="h-nav-row rounded-md border border-input bg-input-bg px-3 text-xs font-normal text-foreground outline-none focus:border-primary focus:ring-2 focus:ring-primary/30"
                            />
                          </label>
                        </div>

                        <label className="flex items-center gap-2 text-xs text-foreground">
                          <input
                            type="checkbox"
                            checked={sipMatchExact}
                            onChange={(e) => setSipMatchExact(e.target.checked)}
                          />
                          Match exact amount (recommended when multiple SIPs share the same clearing text)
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
                    </DisclosurePanel>

                    {detailQuery.data.sips.length === 0 ? (
                      <p className="text-xs text-muted-foreground">
                        No SIP rules linked to this mutual fund yet.
                      </p>
                    ) : (
                      <div className="flex flex-col gap-2">
                        {detailQuery.data.sips.map((sip: Sip) => (
                          <div
                            key={sip.id}
                            className="flex flex-wrap items-center justify-between gap-3 rounded-lg border border-border bg-card p-3 text-xs"
                          >
                            <div className="flex min-w-0 flex-1 flex-wrap items-center gap-2">
                              <StatusBadge
                                tone={sip.active ? "ok" : "neutral"}
                                label={sip.active ? "Active" : "Paused"}
                              />
                              <span className="font-medium tabular-nums text-foreground whitespace-nowrap">
                                {formatInr(sip.amount)} · {SIP_FREQUENCY_LABELS[sip.frequency]}
                              </span>
                              {sip.debitDay ? (
                                <span className="text-muted-foreground tabular-nums">
                                  Day {sip.debitDay}
                                </span>
                              ) : null}
                              <span className="inline-flex items-center gap-1 text-muted-foreground">
                                <span>
                                  Match <code className="font-mono text-foreground">{sip.labelPattern}</code>
                                  {sip.matchExactAmount ? " (exact)" : ""}
                                </span>
                                <CopyButton
                                  value={sip.labelPattern}
                                  variant="ghost"
                                  size="xs"
                                  ariaLabel={`Copy SIP pattern ${sip.labelPattern}`}
                                />
                              </span>
                              {sip.sourceAccountName ? (
                                <span className="text-muted-foreground">from {sip.sourceAccountName}</span>
                              ) : null}
                              <span className="text-muted-foreground tabular-nums">
                                · {sip.matchedLinesCount} matched line
                                {sip.matchedLinesCount === 1 ? "" : "s"}
                              </span>
                            </div>

                            <div className="flex shrink-0 items-center gap-2">
                              <Button
                                type="button"
                                size="xs"
                                variant="outline"
                                onClick={() =>
                                  toggleSipMutation.mutate({ sipId: sip.id, active: !sip.active })
                                }
                              >
                                {sip.active ? "Pause" : "Resume"}
                              </Button>
                              <Button
                                type="button"
                                size="xs"
                                variant="outline"
                                aria-label={`Delete SIP ${sip.labelPattern}`}
                                onClick={() => deleteSipMutation.mutate(sip.id)}
                              >
                                <Trash2
                                  className="size-icon-sm text-destructive"
                                  strokeWidth={1.5}
                                  aria-hidden="true"
                                />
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
                          No matching bank debit lines found yet. Check the statement text pattern or import
                          bank statements.
                        </p>
                      ) : (
                        <div className="overflow-hidden rounded-lg border border-border bg-card px-4 py-1">
                          <DataTable ariaLabel="Matched SIP statement lines" tableClassName="text-xs">
                            <DataTableHead>
                              <tr>
                                <DataTableHeaderCell>Date</DataTableHeaderCell>
                                <DataTableHeaderCell>Account</DataTableHeaderCell>
                                <DataTableHeaderCell>Description</DataTableHeaderCell>
                                <DataTableHeaderCell>Label</DataTableHeaderCell>
                                <DataTableHeaderCell align="right">Amount</DataTableHeaderCell>
                              </tr>
                            </DataTableHead>
                            <DataTableBody>
                              {detailQuery.data.matchedSipLines.map((line) => (
                                <DataTableRow
                                  key={`${line.sipId}-${line.statementLineId}`}
                                  dense
                                >
                                  <DataTableCell className="whitespace-nowrap tabular-nums text-foreground">
                                    {formatDateOnly(line.postingDate)}
                                  </DataTableCell>
                                  <DataTableCell className="whitespace-nowrap text-secondary-foreground">
                                    {line.accountName}
                                  </DataTableCell>
                                  <DataTableCell className="text-foreground">
                                    <div className="flex items-center gap-2">
                                      <span>{line.description}</span>
                                      <LineSourceInfo
                                        sourceDocumentId={line.sourceDocumentId}
                                        sourceFilename={line.sourceFilename}
                                        onOpenPreview={() =>
                                          setPreviewSource({
                                            documentId: line.sourceDocumentId,
                                            filename:
                                              line.sourceFilename ?? `Document #${line.sourceDocumentId}`,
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
                                  </DataTableCell>
                                  <DataTableCell>
                                    <StatusBadge
                                      tone={line.effectiveEntryKind === "investment" ? "ok" : "warn"}
                                      label={formatEntryKind(line.effectiveEntryKind)}
                                    />
                                  </DataTableCell>
                                  <DataTableCell align="right" numeric className="whitespace-nowrap text-foreground">
                                    {formatInr(line.amount)}
                                  </DataTableCell>
                                </DataTableRow>
                              ))}
                            </DataTableBody>
                          </DataTable>
                        </div>
                      )}
                    </div>
                  </div>
                ) : (
                  <p className="rounded-lg border border-border bg-surface-raised p-4 text-xs text-secondary-foreground">
                    Statement holding snapshot only (units, price, and market value from your imported
                    CAS/holdings; assign cost basis above to track unrealised gains).
                  </p>
                )}

                {/* Snapshot history table */}
                <div className="border-t border-border pt-4">
                  <h3 className="mb-2 text-sm font-medium text-foreground">
                    Snapshot history ({detailQuery.data.snapshots.length})
                  </h3>
                  <div className="overflow-hidden rounded-lg border border-border bg-card px-4 py-1">
                    <DataTable ariaLabel="Snapshot history" tableClassName="text-xs">
                      <DataTableHead>
                        <tr>
                          <DataTableHeaderCell>As of</DataTableHeaderCell>
                          <DataTableHeaderCell align="right">Units</DataTableHeaderCell>
                          <DataTableHeaderCell align="right">
                            {detailQuery.data.holding.kind === "mf" ? "NAV" : "Price"}
                          </DataTableHeaderCell>
                          <DataTableHeaderCell align="right">Cost</DataTableHeaderCell>
                          <DataTableHeaderCell align="right">Value</DataTableHeaderCell>
                          <DataTableHeaderCell>Source</DataTableHeaderCell>
                        </tr>
                      </DataTableHead>
                      <DataTableBody>
                        {detailQuery.data.snapshots.map((snap) => (
                          <DataTableRow key={snap.id} dense>
                            <DataTableCell className="whitespace-nowrap tabular-nums text-foreground">
                              {formatDateOnly(snap.asOf)}
                            </DataTableCell>
                            <DataTableCell align="right" numeric className="text-foreground">
                              {formatUnits(snap.units, snap.currency)}
                            </DataTableCell>
                            <DataTableCell align="right" numeric className="text-foreground">
                              {formatUnitPrice(snap.price, snap.currency)}
                            </DataTableCell>
                            <DataTableCell align="right" numeric className="text-muted-foreground">
                              {snap.costInr ? formatInr(snap.costInr) : "—"}
                            </DataTableCell>
                            <DataTableCell align="right" numeric className="font-medium text-foreground">
                              {formatInr(snap.valueInr)}
                              {snap.currency !== "INR" ? (
                                <span className="ml-2 font-normal text-muted-foreground">
                                  ({formatNativeMoney(snap.value, snap.currency)})
                                </span>
                              ) : null}
                            </DataTableCell>
                            <DataTableCell>
                              <StatusBadge
                                tone={originTone(snap.origin)}
                                label={formatOriginLabel(snap.origin)}
                              />
                            </DataTableCell>
                          </DataTableRow>
                        ))}
                      </DataTableBody>
                    </DataTable>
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
