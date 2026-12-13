import type { Account } from "@/api/client";
import { diffIsoDays } from "@/lib/dates";

export type DepositPickerMode = "transfer" | "everyday";

export interface FilterAccountPickerOptions {
  mode: DepositPickerMode;
  showAll?: boolean;
  transactionDate?: string | null;
  selectedAccountIds?: Iterable<number | null | undefined>;
}

export interface FilteredAccountOptions<T> {
  visible: T[];
  hiddenDepositCount: number;
}

export function isDepositKind(kind: Account["kind"]): boolean {
  return kind === "fd" || kind === "rd";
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
  const filtered: T[] = [];

  for (const account of accounts) {
    const isDeposit = isDepositKind(account.kind);
    let shownByRule = !isDeposit;

    if (isDeposit) {
      if (options.mode === "transfer") {
        shownByRule =
          account.kind === "rd"
          || isFdTransferWindowOpen(account, options.transactionDate);
      } else {
        shownByRule = false;
      }
    }

    const alwaysInclude = selectedIds.has(account.id);
    if (!shownByRule && !alwaysInclude) {
      hiddenDepositCount += 1;
    }

    if (options.showAll || shownByRule || alwaysInclude) {
      filtered.push(account);
    }
  }

  return {
    visible: filtered,
    hiddenDepositCount,
  };
}
