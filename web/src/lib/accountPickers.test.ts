import { describe, expect, it } from "vitest";
import {
  filterAccountOptions,
  partitionAccountsForPicker,
} from "./accountPickers";

describe("accountPickers", () => {
  const accounts = [
    {
      id: 1,
      kind: "savings" as const,
      name: "SBI Savings",
      loanGroup: null,
      openingDate: "2026-04-01",
      maturityDate: null,
      archived: false,
    },
    {
      id: 2,
      kind: "rd" as const,
      name: "Axis RD",
      loanGroup: null,
      openingDate: "2026-04-01",
      maturityDate: "2027-04-01",
      archived: false,
    },
    {
      id: 3,
      kind: "money_lent" as const,
      name: "Rahul",
      loanGroup: "Friend loan",
      openingDate: "2026-04-01",
      maturityDate: null,
      archived: false,
    },
    {
      id: 4,
      kind: "money_lent" as const,
      name: "Uncle",
      loanGroup: "Family loan",
      openingDate: "2026-04-01",
      maturityDate: null,
      archived: false,
    },
    {
      id: 5,
      kind: "money_lent" as const,
      name: "Legacy Friend",
      loanGroup: null,
      openingDate: "2026-04-01",
      maturityDate: null,
      archived: false,
    },
  ];

  it("hides deposits and money_lent accounts in everyday mode unless selected or showAll is true", () => {
    const hidden = filterAccountOptions(accounts, { mode: "everyday" });
    expect(hidden.visible.map((a) => a.name)).toEqual(["SBI Savings"]);
    expect(hidden.hiddenDepositCount).toBe(4);
    expect(hidden.hiddenLoanPartyCount).toBe(3);

    const withSelected = filterAccountOptions(accounts, {
      mode: "everyday",
      selectedAccountIds: [3],
    });
    expect(withSelected.visible.map((a) => a.name)).toEqual(["SBI Savings", "Rahul"]);

    const all = filterAccountOptions(accounts, { mode: "everyday", showAll: true });
    expect(all.visible).toHaveLength(5);
  });

  it("partitions regular accounts from loan parties grouped by Friend loan, Family loan, and Ungrouped", () => {
    const { regular, loanGroups } = partitionAccountsForPicker(accounts);
    expect(regular.map((a) => a.name)).toEqual(["SBI Savings", "Axis RD"]);
    expect(loanGroups.map((g) => g.groupName)).toEqual([
      "Friend loan",
      "Family loan",
      "Ungrouped",
    ]);
    expect(loanGroups[0].accounts.map((a) => a.name)).toEqual(["Rahul"]);
    expect(loanGroups[1].accounts.map((a) => a.name)).toEqual(["Uncle"]);
    expect(loanGroups[2].accounts.map((a) => a.name)).toEqual(["Legacy Friend"]);
  });
});
