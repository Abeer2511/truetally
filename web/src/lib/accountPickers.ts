import type { Account } from "@/api/client";
import { diffIsoDays } from "@/lib/dates";

export type DepositPickerMode = "transfer" | "everyday";

export const DEFAULT_LOAN_GROUPS = ["Friend loan", "Family loan"] as const;
export const UNGROUPED_LOAN_GROUP_LABEL = "Ungrouped";

export interface FilterAccountPickerOptions {
  mode: DepositPickerMode;
  showAll?: boolean;
  transactionDate?: string | null;
  selectedAccountIds?: Iterable<number | null | undefined>;
}

export interface FilteredAccountOptions<T> {
  visible: T[];
  hiddenDepositCount: number;
  hiddenLoanPartyCount: number;
  hiddenTotalCount: number;
}

export interface LoanAccountGroup<T> {
  groupName: string;
  isUngrouped: boolean;
  accounts: T[];
}

export interface PartitionedAccounts<T> {
  regular: T[];
  loanGroups: LoanAccountGroup<T>[];
}

export function isDepositKind(kind: Account["kind"]): boolean {
  return kind === "fd" || kind === "rd";
}

export function isMoneyLentKind(kind: Account["kind"]): boolean {
  return kind === "money_lent";
}

export function isFdTransferWindowOpen(
  account: Pick<Account, "kind" | "openingDate" | "maturityDate">,
  transactionDateIso?: string | null,
): boolean {
  if (account.kind !== "fd") {
    return true;
  }

  if (!transactionDateIso) {
    return false;
  }

  const daysFromOpening = diffIsoDays(transactionDateIso, account.openingDate);
  if (daysFromOpening !== null && Math.abs(daysFromOpening) <= 7) {
    return true;
  }

  if (account.maturityDate) {
    const daysFromMaturity = diffIsoDays(transactionDateIso, account.maturityDate);
    if (daysFromMaturity !== null && daysFromMaturity >= 0) {
      return true;
    }
  }

  return false;
}

export function filterAccountOptions<
  T extends Pick<Account, "id" | "kind" | "openingDate" | "maturityDate">,
>(
  accounts: readonly T[],
  options: FilterAccountPickerOptions,
): FilteredAccountOptions<T> {
  const selectedIds = new Set<number>();
  if (options.selectedAccountIds) {
    for (const id of options.selectedAccountIds) {
      if (typeof id === "number") {
        selectedIds.add(id);
      }
    }
  }

  let hiddenDepositCount = 0;
  let hiddenLoanPartyCount = 0;
  const filtered: T[] = [];

  for (const account of accounts) {
    const isDeposit = isDepositKind(account.kind);
    const isMoneyLent = isMoneyLentKind(account.kind);
    let shownByRule = !isDeposit && !isMoneyLent;

    if (isDeposit) {
      if (options.mode === "transfer") {
        shownByRule =
          account.kind === "rd"
          || isFdTransferWindowOpen(account, options.transactionDate);
      } else {
        shownByRule = false;
      }
    } else if (isMoneyLent) {
      shownByRule = options.mode === "transfer";
    }

    const alwaysInclude = selectedIds.has(account.id);
    if (!shownByRule && !alwaysInclude) {
      if (isMoneyLent) {
        hiddenLoanPartyCount += 1;
      } else {
        hiddenDepositCount += 1;
      }
    }

    if (options.showAll || shownByRule || alwaysInclude) {
      filtered.push(account);
    }
  }

  const hiddenTotalCount = hiddenDepositCount + hiddenLoanPartyCount;
  return {
    visible: filtered,
    hiddenDepositCount: hiddenTotalCount,
    hiddenLoanPartyCount,
    hiddenTotalCount,
  };
}

function compareLoanGroupNames(a: string, b: string): number {
  const defaultIdxA = DEFAULT_LOAN_GROUPS.findIndex(
    (g) => g.toLowerCase() === a.toLowerCase(),
  );
  const defaultIdxB = DEFAULT_LOAN_GROUPS.findIndex(
    (g) => g.toLowerCase() === b.toLowerCase(),
  );
  if (defaultIdxA >= 0 && defaultIdxB >= 0) {
    return defaultIdxA - defaultIdxB;
  }
  if (defaultIdxA >= 0) {
    return -1;
  }
  if (defaultIdxB >= 0) {
    return 1;
  }
  return a.localeCompare(b, undefined, { sensitivity: "base" });
}

export function partitionAccountsForPicker<
  T extends Pick<Account, "id" | "kind" | "name"> & { loanGroup?: string | null },
>(accounts: readonly T[]): PartitionedAccounts<T> {
  const regular: T[] = [];
  const groupedMap = new Map<string, T[]>();
  const ungrouped: T[] = [];

  for (const account of accounts) {
    if (!isMoneyLentKind(account.kind)) {
      regular.push(account);
      continue;
    }

    const rawGroup = account.loanGroup?.trim();
    if (!rawGroup) {
      ungrouped.push(account);
      continue;
    }

    const existing = groupedMap.get(rawGroup);
    if (existing) {
      existing.push(account);
    } else {
      groupedMap.set(rawGroup, [account]);
    }
  }

  const sortedGroupNames = Array.from(groupedMap.keys()).sort(compareLoanGroupNames);
  const loanGroups: LoanAccountGroup<T>[] = sortedGroupNames.map((groupName) => ({
    groupName,
    isUngrouped: false,
    accounts: [...(groupedMap.get(groupName) ?? [])].sort((a, b) =>
      a.name.localeCompare(b.name, undefined, { sensitivity: "base" }),
    ),
  }));

  if (ungrouped.length > 0) {
    loanGroups.push({
      groupName: UNGROUPED_LOAN_GROUP_LABEL,
      isUngrouped: true,
      accounts: [...ungrouped].sort((a, b) =>
        a.name.localeCompare(b.name, undefined, { sensitivity: "base" }),
      ),
    });
  }

  return { regular, loanGroups };
}
