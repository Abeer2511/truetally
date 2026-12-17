import { useMemo } from "react";
import type { Account } from "@/api/client";
import { partitionAccountsForPicker } from "./accountPickers";

export type PickerAccount = Pick<Account, "id" | "kind" | "name" | "archived"> & {
  loanGroup?: string | null;
  maskedIdentifier?: string | null;
};

export function GroupedAccountOptions<T extends PickerAccount>({
  accounts,
  formatRegularLabel,
  formatLoanLabel,
  loanGroupPrefix = "Loan parties",
}: {
  accounts: readonly T[];
  formatRegularLabel?: (account: T) => string;
  formatLoanLabel?: (account: T) => string;
  loanGroupPrefix?: string;
}) {
  const { regular, loanGroups } = useMemo(
    () => partitionAccountsForPicker(accounts),
    [accounts],
  );

  const regularFormatter = formatRegularLabel ?? ((acc: T) => acc.name);
  const loanFormatter =
    formatLoanLabel
    ?? ((acc: T) => (acc.archived ? `${acc.name} (archived)` : acc.name));

  return (
    <>
      {regular.map((acc) => (
        <option key={acc.id} value={acc.id}>
          {regularFormatter(acc)}
        </option>
      ))}
      {loanGroups.map((group) => (
        <optgroup
          key={group.isUngrouped ? "__ungrouped__" : group.groupName}
          label={loanGroupPrefix ? `${loanGroupPrefix} — ${group.groupName}` : group.groupName}
        >
          {group.accounts.map((acc) => (
            <option key={acc.id} value={acc.id}>
              {loanFormatter(acc)}
            </option>
          ))}
        </optgroup>
      ))}
    </>
  );
}
