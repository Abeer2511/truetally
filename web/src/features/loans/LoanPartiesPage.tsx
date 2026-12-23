import { useMemo, useState } from "react";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import {
  AlertCircle,
  BookOpen,
  CheckCircle2,
  FolderPlus,
  MoreHorizontal,
  Plus,
  UserPlus,
} from "lucide-react";
import { useNavigate } from "react-router";
import {
  createAccount,
  createManualEntry,
  deleteAccount,
  fetchAccounts,
  fetchCategories,
  fetchEntries,
  updateAccount,
  type Account,
  type Category,
  type EntryItem,
} from "@/api/client";
import { useLedgerFilters } from "@/app/LedgerFilterContext";
import {
  DEFAULT_LOAN_GROUPS,
  isDepositKind,
  isMoneyLentKind,
  UNGROUPED_LOAN_GROUP_LABEL,
} from "@/lib/accountPickers";
import { formatDateOnly } from "@/lib/dates";
import { toDisplayErrorMessage } from "@/lib/errors";
import {
  formatInr,
  formatPaise,
  normalizeMoneyInput,
  parsePaise,
  sumMoneyStrings,
} from "@/lib/money";
import { cn } from "@/lib/utils";
import { Button } from "@/ui/button";
import { StatusBadge } from "@/ui/status-badge";

const NEW_GROUP_SENTINEL = "__new_group__";
const UNGROUPED_SENTINEL = "__ungrouped__";

interface GroupSection {
  key: string;
  title: string;
  isUngrouped: boolean;
  isDefaultOrPersisted: boolean;
  people: Account[];
  activeCount: number;
  subtotal: string;
}

interface LedgerDisplayRow {
  entry: EntryItem;
  deltaPaise: bigint;
  deltaText: string;
  balanceAfterText: string;
  counterLabel: string;
}

type QuickEntryMode = "repayment" | "loan_given" | "write_off";

function todayIsoLocal(): string {
  const now = new Date();
  const y = now.getFullYear();
  const m = String(now.getMonth() + 1).padStart(2, "0");
  const d = String(now.getDate()).padStart(2, "0");
  return `${y}-${m}-${d}`;
}

function compareGroupNames(a: string, b: string): number {
  const idxA = DEFAULT_LOAN_GROUPS.findIndex((g) => g.toLowerCase() === a.toLowerCase());
  const idxB = DEFAULT_LOAN_GROUPS.findIndex((g) => g.toLowerCase() === b.toLowerCase());
  if (idxA >= 0 && idxB >= 0) {
    return idxA - idxB;
  }
  if (idxA >= 0) {
    return -1;
  }
  if (idxB >= 0) {
    return 1;
  }
  return a.localeCompare(b, undefined, { sensitivity: "base" });
}

function describeCounterPostings(
  entry: EntryItem,
  personAccountId: number,
  accountById: ReadonlyMap<number, Account>,
  categoryById: ReadonlyMap<number, Category>,
): string {
  const others = entry.postings.filter((p) => p.accountId !== personAccountId);
  if (others.length === 0) {
    return entry.kind;
  }

  return others
    .map((p) => {
      if (p.accountId !== null) {
        return accountById.get(p.accountId)?.name ?? `Account #${p.accountId}`;
      }
      if (p.categoryId !== null) {
        return categoryById.get(p.categoryId)?.name ?? `Category #${p.categoryId}`;
      }
      return "Other";
    })
    .join(", ");
}

export function LoanPartiesPage() {
  const queryClient = useQueryClient();
  const navigate = useNavigate();
  const { openAccountInLedger } = useLedgerFilters();

  const [showArchived, setShowArchived] = useState(false);
  const [customEmptyGroups, setCustomEmptyGroups] = useState<string[]>([]);

  // Add group form
  const [showAddGroupForm, setShowAddGroupForm] = useState(false);
  const [newGroupNameInput, setNewGroupNameInput] = useState("");

  // Rename group state
  const [renamingGroup, setRenamingGroup] = useState<string | null>(null);
  const [renameGroupValue, setRenameGroupValue] = useState("");

  // Add person form
  const [showAddPersonForm, setShowAddPersonForm] = useState(false);
  const [personName, setPersonName] = useState("");
  const [personGroupChoice, setPersonGroupChoice] = useState<string>(DEFAULT_LOAN_GROUPS[0]);
  const [personCustomGroup, setPersonCustomGroup] = useState("");
  const [personOpeningDate, setPersonOpeningDate] = useState(() => todayIsoLocal());
  const [personOpeningBalance, setPersonOpeningBalance] = useState("0.00");

  // Edit person form
  const [editingPerson, setEditingPerson] = useState<Account | null>(null);
  const [editName, setEditName] = useState("");
  const [editGroupChoice, setEditGroupChoice] = useState<string>(DEFAULT_LOAN_GROUPS[0]);
  const [editCustomGroup, setEditCustomGroup] = useState("");
  const [editOpeningDate, setEditOpeningDate] = useState("");
  const [editOpeningBalance, setEditOpeningBalance] = useState("0.00");

  // Row actions & dialogs
  const [openMenuPersonId, setOpenMenuPersonId] = useState<number | null>(null);
  const [archiveConfirmPerson, setArchiveConfirmPerson] = useState<Account | null>(null);
  const [deleteConfirmPerson, setDeleteConfirmPerson] = useState<Account | null>(null);

  // Selected person ledger & pagination
  const [selectedPersonId, setSelectedPersonId] = useState<number | null>(null);
  const [ledgerCursor, setLedgerCursor] = useState<string | undefined>(undefined);
  const [loadedExtraEntries, setLoadedExtraEntries] = useState<EntryItem[]>([]);

  // Quick manual entry on selected person's ledger
  const [showQuickEntryForm, setShowQuickEntryForm] = useState(false);
  const [quickMode, setQuickMode] = useState<QuickEntryMode>("repayment");
  const [quickDate, setQuickDate] = useState(() => todayIsoLocal());
  const [quickAmount, setQuickAmount] = useState("");
  const [quickOffsetAccountId, setQuickOffsetAccountId] = useState<number | "">("");
  const [quickOffsetCategoryId, setQuickOffsetCategoryId] = useState<number | "">("");
  const [quickDescription, setQuickDescription] = useState("");

  const [feedback, setFeedback] = useState<string | null>(null);
  const [actionError, setActionError] = useState<string | null>(null);

  const accountsQuery = useQuery({
    queryKey: ["accounts", { includeArchived: showArchived }],
    queryFn: () => fetchAccounts(showArchived),
    retry: false,
  });

  const categoriesQuery = useQuery({
    queryKey: ["categories"],
    queryFn: fetchCategories,
    retry: false,
  });

  const allAccounts = accountsQuery.data ?? [];
  const categories = categoriesQuery.data ?? [];

  const accountById = useMemo(() => {
    const map = new Map<number, Account>();
    for (const acc of allAccounts) {
      map.set(acc.id, acc);
    }
    return map;
  }, [allAccounts]);

  const categoryById = useMemo(() => {
    const map = new Map<number, Category>();
    for (const cat of categories) {
      map.set(cat.id, cat);
    }
    return map;
  }, [categories]);

  const loanPeople = useMemo(
    () => allAccounts.filter((a) => isMoneyLentKind(a.kind)),
    [allAccounts],
  );

  const selectedPerson = useMemo(
    () => loanPeople.find((p) => p.id === selectedPersonId) ?? null,
    [loanPeople, selectedPersonId],
  );

  const quickTransferOffsetAccounts = useMemo(
    () =>
      allAccounts.filter(
        (a) =>
          !a.archived
          && a.kind !== "clearing"
          && !isMoneyLentKind(a.kind)
          && !isDepositKind(a.kind),
      ),
    [allAccounts],
  );

  const quickExpenseCategories = useMemo(
    () => categories.filter((c) => !c.archived && c.kind === "expense"),
    [categories],
  );

  const allSelectableGroupNames = useMemo(() => {
    const seen = new Map<string, string>();
    for (const g of DEFAULT_LOAN_GROUPS) {
      seen.set(g.toLowerCase(), g);
    }
    for (const g of customEmptyGroups) {
      if (!seen.has(g.toLowerCase())) {
        seen.set(g.toLowerCase(), g);
      }
    }
    for (const person of loanPeople) {
      const g = person.loanGroup?.trim();
      if (g && !seen.has(g.toLowerCase())) {
        seen.set(g.toLowerCase(), g);
      }
    }
    return Array.from(seen.values()).sort(compareGroupNames);
  }, [customEmptyGroups, loanPeople]);

  const groupSections = useMemo<GroupSection[]>(() => {
    const byGroup = new Map<string, Account[]>();
    const ungrouped: Account[] = [];

    for (const name of allSelectableGroupNames) {
      byGroup.set(name, []);
    }

    for (const person of loanPeople) {
      const rawGroup = person.loanGroup?.trim();
      if (!rawGroup) {
        ungrouped.push(person);
        continue;
      }
      const matchedKey = Array.from(byGroup.keys()).find(
        (k) => k.toLowerCase() === rawGroup.toLowerCase(),
      );
      if (matchedKey) {
        byGroup.get(matchedKey)!.push(person);
      } else {
        byGroup.set(rawGroup, [person]);
      }
    }

    const sections: GroupSection[] = Array.from(byGroup.entries())
      .sort(([a], [b]) => compareGroupNames(a, b))
      .map(([groupName, people]) => {
        const sorted = [...people].sort((a, b) =>
          a.name.localeCompare(b.name, undefined, { sensitivity: "base" }),
        );
        const active = sorted.filter((p) => !p.archived);
        return {
          key: `group:${groupName}`,
          title: groupName,
          isUngrouped: false,
          isDefaultOrPersisted: true,
          people: sorted,
          activeCount: active.length,
          subtotal: sumMoneyStrings(active.map((p) => p.balance)),
        };
      });

    if (ungrouped.length > 0) {
      const sorted = [...ungrouped].sort((a, b) =>
        a.name.localeCompare(b.name, undefined, { sensitivity: "base" }),
      );
      const active = sorted.filter((p) => !p.archived);
      sections.push({
        key: "group:__ungrouped__",
        title: UNGROUPED_LOAN_GROUP_LABEL,
        isUngrouped: true,
        isDefaultOrPersisted: true,
        people: sorted,
        activeCount: active.length,
        subtotal: sumMoneyStrings(active.map((p) => p.balance)),
      });
    }

    return sections;
  }, [allSelectableGroupNames, loanPeople]);

  const activeLoanPeople = useMemo(
    () => loanPeople.filter((p) => !p.archived),
    [loanPeople],
  );

  const totalOwed = useMemo(
    () => sumMoneyStrings(activeLoanPeople.map((p) => p.balance)),
    [activeLoanPeople],
  );

  const entriesQuery = useQuery({
    queryKey: ["entries", "loan-party", selectedPersonId, ledgerCursor],
    queryFn: () =>
      fetchEntries({
        accountId: selectedPersonId!,
        cursor: ledgerCursor,
        limit: 100,
      }),
    enabled: selectedPersonId !== null,
    retry: false,
  });

  const personEntries = useMemo(() => {
    const pageItems = entriesQuery.data?.items ?? [];
    if (ledgerCursor === undefined) {
      return pageItems;
    }
    const merged = new Map<number, EntryItem>();
    for (const item of loadedExtraEntries) {
      merged.set(item.id, item);
    }
    for (const item of pageItems) {
      merged.set(item.id, item);
    }
    return Array.from(merged.values());
  }, [entriesQuery.data?.items, loadedExtraEntries, ledgerCursor]);

  const ledgerRows = useMemo<LedgerDisplayRow[]>(() => {
    if (!selectedPerson || personEntries.length === 0) {
      return [];
    }

    let runningAfter = parsePaise(selectedPerson.balance);
    return personEntries.map((entry) => {
      const deltaPaise = entry.postings.reduce(
        (sum, p) => (p.accountId === selectedPerson.id ? sum + parsePaise(p.amount) : sum),
        0n,
      );
      const balanceAfterText = formatPaise(runningAfter);
      runningAfter -= deltaPaise;

      const sign = deltaPaise > 0n ? "+" : deltaPaise < 0n ? "-" : "";
      const absText = formatInr(formatPaise(deltaPaise < 0n ? -deltaPaise : deltaPaise));
      return {
        entry,
        deltaPaise,
        deltaText: `${sign}${absText}`,
        balanceAfterText,
        counterLabel: describeCounterPostings(
          entry,
          selectedPerson.id,
          accountById,
          categoryById,
        ),
      };
    });
  }, [selectedPerson, personEntries, accountById, categoryById]);

  function invalidateAll() {
    void queryClient.invalidateQueries({ queryKey: ["accounts"] });
    void queryClient.invalidateQueries({ queryKey: ["entries"] });
    void queryClient.invalidateQueries({ queryKey: ["lines"] });
    void queryClient.invalidateQueries({ queryKey: ["transfers"] });
  }

  function selectPersonLedger(person: Account) {
    setSelectedPersonId(person.id);
    setLedgerCursor(undefined);
    setLoadedExtraEntries([]);
    setShowQuickEntryForm(false);
    setActionError(null);
  }

  function openAddPersonInGroup(groupTitle: string | null) {
    setEditingPerson(null);
    setOpenMenuPersonId(null);
    setShowAddGroupForm(false);
    setActionError(null);
    setFeedback(null);
    setPersonName("");
    setPersonGroupChoice(groupTitle ?? UNGROUPED_SENTINEL);
    setPersonCustomGroup("");
    setPersonOpeningDate(todayIsoLocal());
    setPersonOpeningBalance("0.00");
    setShowAddPersonForm(true);
  }

  function startEditPerson(person: Account) {
    setOpenMenuPersonId(null);
    setShowAddPersonForm(false);
    setShowAddGroupForm(false);
    setEditingPerson(person);
    setEditName(person.name);
    setEditGroupChoice(person.loanGroup?.trim() || UNGROUPED_SENTINEL);
    setEditCustomGroup("");
    setEditOpeningDate(person.openingDate);
    setEditOpeningBalance(person.openingBalance);
    setActionError(null);
    setFeedback(null);
  }

  const createPersonMutation = useMutation({
    mutationFn: createAccount,
    onMutate: () => {
      setActionError(null);
      setFeedback(null);
    },
    onSuccess: (created) => {
      setShowAddPersonForm(false);
      setPersonName("");
      setPersonCustomGroup("");
      setPersonOpeningBalance("0.00");
      if (created.loanGroup) {
        setCustomEmptyGroups((prev) =>
          prev.filter((g) => g.toLowerCase() !== created.loanGroup!.toLowerCase()),
        );
      }
      setFeedback(`Added loan party "${created.name}".`);
      setSelectedPersonId(created.id);
      setLedgerCursor(undefined);
      setLoadedExtraEntries([]);
      invalidateAll();
    },
    onError: (err) => {
      setActionError(toDisplayErrorMessage(err, "Could not add loan party."));
    },
  });

  const updatePersonMutation = useMutation({
    mutationFn: ({ id, patch }: { id: number; patch: Parameters<typeof updateAccount>[1] }) =>
      updateAccount(id, patch),
    onMutate: () => {
      setActionError(null);
      setFeedback(null);
    },
    onSuccess: (updated) => {
      setEditingPerson(null);
      if (updated.loanGroup) {
        setCustomEmptyGroups((prev) =>
          prev.filter((g) => g.toLowerCase() !== updated.loanGroup!.toLowerCase()),
        );
      }
      setFeedback(`Updated "${updated.name}".`);
      invalidateAll();
    },
    onError: (err) => {
      setActionError(toDisplayErrorMessage(err, "Could not update loan party."));
    },
  });

  const renameGroupMutation = useMutation({
    mutationFn: async ({
      oldName,
      newName,
      people,
    }: {
      oldName: string;
      newName: string;
      people: Account[];
    }) => {
      for (const person of people) {
        await updateAccount(person.id, { loanGroup: newName });
      }
      return { oldName, newName, count: people.length };
    },
    onMutate: () => {
      setActionError(null);
      setFeedback(null);
    },
    onSuccess: ({ oldName, newName, count }) => {
      setRenamingGroup(null);
      setRenameGroupValue("");
      setCustomEmptyGroups((prev) =>
        prev.map((g) => (g.toLowerCase() === oldName.toLowerCase() ? newName : g)),
      );
      setFeedback(
        count > 0
          ? `Renamed group "${oldName}" to "${newName}" (${count} ${count === 1 ? "person" : "people"}).`
          : `Renamed group "${oldName}" to "${newName}".`,
      );
      invalidateAll();
    },
    onError: (err) => {
      setActionError(toDisplayErrorMessage(err, "Could not rename loan group."));
    },
  });

  const archiveMutation = useMutation({
    mutationFn: ({ id, archived }: { id: number; archived: boolean }) =>
      updateAccount(id, { archived }),
    onMutate: () => {
      setActionError(null);
      setFeedback(null);
    },
    onSuccess: (updated) => {
      setArchiveConfirmPerson(null);
      if (updated.archived && selectedPersonId === updated.id && !showArchived) {
        setSelectedPersonId(null);
      }
      setFeedback(
        updated.archived
          ? `Archived "${updated.name}".`
          : `Unarchived "${updated.name}".`,
      );
      invalidateAll();
    },
    onError: (err) => {
      setArchiveConfirmPerson(null);
      setActionError(toDisplayErrorMessage(err, "Could not update archive status."));
    },
  });

  const deleteMutation = useMutation({
    mutationFn: async ({ id, name }: { id: number; name: string }) => {
      await deleteAccount(id);
      return { id, name };
    },
    onMutate: () => {
      setActionError(null);
      setFeedback(null);
    },
    onSuccess: ({ id, name }) => {
      setDeleteConfirmPerson(null);
      if (selectedPersonId === id) {
        setSelectedPersonId(null);
      }
      setFeedback(`Deleted "${name}".`);
      invalidateAll();
    },
    onError: (err) => {
      setDeleteConfirmPerson(null);
      setActionError(toDisplayErrorMessage(err, "Could not delete loan party."));
    },
  });

  const quickEntryMutation = useMutation({
    mutationFn: createManualEntry,
    onMutate: () => {
      setActionError(null);
      setFeedback(null);
    },
    onSuccess: () => {
      setShowQuickEntryForm(false);
      setQuickAmount("");
      setQuickDescription("");
      setFeedback("Recorded entry on loan party ledger.");
      invalidateAll();
    },
    onError: (err) => {
      setActionError(toDisplayErrorMessage(err, "Could not record entry."));
    },
  });

  function resolveGroupInput(choice: string, custom: string): { value: string | null; error: string | null } {
    if (choice === UNGROUPED_SENTINEL) {
      return { value: null, error: null };
    }
    const raw = choice === NEW_GROUP_SENTINEL ? custom.trim() : choice.trim();
    if (choice === NEW_GROUP_SENTINEL && !raw) {
      return { value: null, error: "Enter a name for the new group." };
    }
    if (raw.length > 60) {
      return { value: null, error: "Loan group must be 60 characters or fewer." };
    }
    return { value: raw || null, error: null };
  }

  function handleAddGroupSubmit(event: React.FormEvent) {
    event.preventDefault();
    setActionError(null);
    setFeedback(null);

    const trimmed = newGroupNameInput.trim();
    if (!trimmed) {
      setActionError("Enter a group name (for example, Friend loan or Colleagues).");
      return;
    }
    if (trimmed.length > 60) {
      setActionError("Group name must be 60 characters or fewer.");
      return;
    }

    const exists = allSelectableGroupNames.some(
      (g) => g.toLowerCase() === trimmed.toLowerCase(),
    );
    if (exists) {
      setActionError(`Group "${trimmed}" already exists.`);
      return;
    }

    setCustomEmptyGroups((prev) => [...prev, trimmed]);
    setNewGroupNameInput("");
    setShowAddGroupForm(false);
    setFeedback(`Added group "${trimmed}". Add a person inside it when ready.`);
  }

  function handleAddPersonSubmit(event: React.FormEvent) {
    event.preventDefault();
    setActionError(null);
    setFeedback(null);

    const trimmedName = personName.trim();
    if (!trimmedName) {
      setActionError("Person name is required.");
      return;
    }

    const groupRes = resolveGroupInput(personGroupChoice, personCustomGroup);
    if (groupRes.error) {
      setActionError(groupRes.error);
      return;
    }

    if (!personOpeningDate) {
      setActionError("Opening date is required.");
      return;
    }

    const normalizedBalance = normalizeMoneyInput(personOpeningBalance);
    if (!normalizedBalance) {
      setActionError("Starting balance must be a valid amount (for example, 0.00 or 2500.00).");
      return;
    }

    createPersonMutation.mutate({
      kind: "money_lent",
      name: trimmedName,
      ...(groupRes.value ? { loanGroup: groupRes.value } : {}),
      institution: "self",
      currency: "INR",
      openingDate: personOpeningDate,
      openingBalance: normalizedBalance,
    });
  }

  function handleEditPersonSubmit(event: React.FormEvent) {
    event.preventDefault();
    if (!editingPerson) {
      return;
    }

    setActionError(null);
    setFeedback(null);

    const trimmedName = editName.trim();
    if (!trimmedName) {
      setActionError("Person name is required.");
      return;
    }

    const groupRes = resolveGroupInput(editGroupChoice, editCustomGroup);
    if (groupRes.error) {
      setActionError(groupRes.error);
      return;
    }

    if (!editOpeningDate) {
      setActionError("Opening date is required.");
      return;
    }

    const normalizedBalance = normalizeMoneyInput(editOpeningBalance);
    if (!normalizedBalance) {
      setActionError("Opening balance must be a valid amount (for example, 0.00 or 2500.00).");
      return;
    }

    updatePersonMutation.mutate({
      id: editingPerson.id,
      patch: {
        name: trimmedName,
        loanGroup: groupRes.value,
        openingDate: editOpeningDate,
        openingBalance: normalizedBalance,
      },
    });
  }

  function handleQuickEntrySubmit(event: React.FormEvent) {
    event.preventDefault();
    if (!selectedPerson) {
      return;
    }

    setActionError(null);
    setFeedback(null);

    const normalizedAmount = normalizeMoneyInput(quickAmount, { allowNegative: false });
    if (!normalizedAmount || parsePaise(normalizedAmount) <= 0n) {
      setActionError("Amount must be greater than 0.00.");
      return;
    }

    if (!quickDate) {
      setActionError("Entry date is required.");
      return;
    }

    const negAmount = `-${normalizedAmount}`;
    if (quickMode === "write_off") {
      if (typeof quickOffsetCategoryId !== "number") {
        setActionError("Select an expense category for the write-off.");
        return;
      }

      quickEntryMutation.mutate({
        entryDate: quickDate,
        kind: "adjustment",
        description: quickDescription.trim() || `Loan write-off (${selectedPerson.name})`,
        postings: [
          { accountId: selectedPerson.id, amount: negAmount },
          { categoryId: quickOffsetCategoryId, amount: normalizedAmount },
        ],
      });
      return;
    }

    if (typeof quickOffsetAccountId !== "number") {
      setActionError("Select the cash or bank account involved.");
      return;
    }

    if (quickMode === "repayment") {
      quickEntryMutation.mutate({
        entryDate: quickDate,
        kind: "transfer",
        description: quickDescription.trim() || `Loan repaid by ${selectedPerson.name}`,
        postings: [
          { accountId: selectedPerson.id, amount: negAmount },
          { accountId: quickOffsetAccountId, amount: normalizedAmount },
        ],
      });
      return;
    }

    quickEntryMutation.mutate({
      entryDate: quickDate,
      kind: "transfer",
      description: quickDescription.trim() || `Loan given to ${selectedPerson.name}`,
      postings: [
        { accountId: selectedPerson.id, amount: normalizedAmount },
        { accountId: quickOffsetAccountId, amount: negAmount },
      ],
    });
  }

  return (
    <div className="tt-reveal flex flex-col gap-6">
      <header className="flex flex-col gap-4 lg:flex-row lg:items-start lg:justify-between">
        <div className="min-w-0 flex-1">
          <h1 className="text-title font-medium text-foreground">Loan parties</h1>
          <p className="mt-1 text-sm text-secondary-foreground">
            Group the people you lend money to (like Friend loan or Family loan), inspect each person&apos;s ledger, and archive them once settled to ₹0.00.
          </p>
        </div>

        <div className="flex shrink-0 flex-wrap items-center gap-3">
          <div className="tt-glass-card rounded-lg border border-border px-4 py-2 text-right">
            <div className="text-xs text-muted-foreground">Total owed to you</div>
            <div className="text-base font-medium text-foreground tabular-nums">
              {formatInr(totalOwed)}
            </div>
          </div>

          <Button
            type="button"
            variant="outline"
            onClick={() => {
              setShowAddGroupForm((prev) => !prev);
              setShowAddPersonForm(false);
              setEditingPerson(null);
              setActionError(null);
            }}
          >
            <FolderPlus className="h-icon-sm w-icon-sm" aria-hidden="true" />
            {showAddGroupForm ? "Close group form" : "Add group"}
          </Button>

          <Button
            type="button"
            onClick={() => {
              if (showAddPersonForm) {
                setShowAddPersonForm(false);
              } else {
                openAddPersonInGroup(allSelectableGroupNames[0] ?? DEFAULT_LOAN_GROUPS[0]);
              }
            }}
          >
            <UserPlus className="h-icon-sm w-icon-sm" aria-hidden="true" />
            {showAddPersonForm ? "Close form" : "Add person"}
          </Button>
        </div>
      </header>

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
          className="flex items-center gap-2 rounded-lg border border-positive bg-positive-soft p-4 text-sm text-positive"
        >
          <CheckCircle2 className="h-icon-sm w-icon-sm shrink-0" aria-hidden="true" />
          <p>{feedback}</p>
        </div>
      ) : null}

      {showAddGroupForm ? (
        <section aria-label="Add loan group" className="rounded-lg border border-primary bg-card p-5">
          <h2 className="text-base font-medium text-foreground">New loan group</h2>
          <form onSubmit={handleAddGroupSubmit} className="mt-3 flex flex-wrap items-end gap-3">
            <div className="flex min-w-64 flex-1 flex-col gap-1">
              <label htmlFor="loan-group-name" className="text-xs font-medium text-secondary-foreground">
                Group name
              </label>
              <input
                id="loan-group-name"
                type="text"
                maxLength={60}
                placeholder="e.g. Colleagues or Relatives"
                value={newGroupNameInput}
                onChange={(event) => setNewGroupNameInput(event.target.value)}
                className="h-nav-row rounded-md border border-input bg-card px-3 text-sm text-foreground"
              />
            </div>
            <Button type="submit">Save group</Button>
            <Button type="button" variant="outline" onClick={() => setShowAddGroupForm(false)}>
              Cancel
            </Button>
          </form>
        </section>
      ) : null}

      {showAddPersonForm ? (
        <section aria-label="Add loan party" className="rounded-lg border border-primary bg-card p-5">
          <h2 className="text-base font-medium text-foreground">Add loan party</h2>
          <form onSubmit={handleAddPersonSubmit} className="mt-4 flex flex-col gap-4">
            <div className="grid grid-cols-1 gap-3 sm:grid-cols-4">
              <div className="flex flex-col gap-1">
                <label htmlFor="person-group" className="text-xs font-medium text-secondary-foreground">
                  Group
                </label>
                <select
                  id="person-group"
                  value={personGroupChoice}
                  onChange={(event) => setPersonGroupChoice(event.target.value)}
                  className="h-nav-row rounded-md border border-input bg-card px-3 text-sm text-foreground"
                >
                  {allSelectableGroupNames.map((g) => (
                    <option key={g} value={g}>
                      {g}
                    </option>
                  ))}
                  <option value={NEW_GROUP_SENTINEL}>+ New group...</option>
                  <option value={UNGROUPED_SENTINEL}>Ungrouped (none)</option>
                </select>
                {personGroupChoice === NEW_GROUP_SENTINEL ? (
                  <input
                    aria-label="New group name"
                    type="text"
                    maxLength={60}
                    placeholder="Enter new group name"
                    value={personCustomGroup}
                    onChange={(event) => setPersonCustomGroup(event.target.value)}
                    className="mt-1 h-nav-row rounded-md border border-input bg-card px-3 text-sm text-foreground"
                  />
                ) : null}
              </div>

              <div className="flex flex-col gap-1">
                <label htmlFor="person-name" className="text-xs font-medium text-secondary-foreground">
                  Person name
                </label>
                <input
                  id="person-name"
                  type="text"
                  maxLength={100}
                  placeholder="e.g. Rahul"
                  value={personName}
                  onChange={(event) => setPersonName(event.target.value)}
                  className="h-nav-row rounded-md border border-input bg-card px-3 text-sm text-foreground"
                />
              </div>

              <div className="flex flex-col gap-1">
                <label htmlFor="person-opening-date" className="text-xs font-medium text-secondary-foreground">
                  Tracking start date
                </label>
                <input
                  id="person-opening-date"
                  type="date"
                  value={personOpeningDate}
                  onChange={(event) => setPersonOpeningDate(event.target.value)}
                  className="h-nav-row rounded-md border border-input bg-card px-3 text-sm text-foreground"
                />
              </div>

              <div className="flex flex-col gap-1">
                <label htmlFor="person-opening-balance" className="text-xs font-medium text-secondary-foreground">
                  Already owed to you (₹)
                </label>
                <input
                  id="person-opening-balance"
                  type="text"
                  inputMode="decimal"
                  value={personOpeningBalance}
                  onChange={(event) => setPersonOpeningBalance(event.target.value)}
                  className="h-nav-row rounded-md border border-input bg-card px-3 text-sm text-foreground tabular-nums"
                />
              </div>
            </div>

            <div className="flex gap-2">
              <Button type="submit" disabled={createPersonMutation.isPending}>
                {createPersonMutation.isPending ? "Saving..." : "Save person"}
              </Button>
              <Button type="button" variant="outline" onClick={() => setShowAddPersonForm(false)}>
                Cancel
              </Button>
            </div>
          </form>
        </section>
      ) : null}

      {editingPerson ? (
        <section aria-label="Edit loan party" className="rounded-lg border border-primary bg-card p-5">
          <div className="flex flex-wrap items-center justify-between gap-2">
            <div>
              <h2 className="text-base font-medium text-foreground">Edit {editingPerson.name}</h2>
              <p className="mt-1 text-xs text-muted-foreground">
                {editingPerson.canDelete
                  ? "No transactions recorded yet — you can change any detail or delete them."
                  : "Transactions exist — you can rename, move to another group, adjust opening date/balance, or archive once balance is ₹0.00."}
              </p>
            </div>
          </div>

          <form onSubmit={handleEditPersonSubmit} className="mt-4 flex flex-col gap-4">
            <div className="grid grid-cols-1 gap-3 sm:grid-cols-4">
              <div className="flex flex-col gap-1">
                <label htmlFor="edit-person-group" className="text-xs font-medium text-secondary-foreground">
                  Group
                </label>
                <select
                  id="edit-person-group"
                  value={editGroupChoice}
                  onChange={(event) => setEditGroupChoice(event.target.value)}
                  className="h-nav-row rounded-md border border-input bg-card px-3 text-sm text-foreground"
                >
                  {allSelectableGroupNames.map((g) => (
                    <option key={g} value={g}>
                      {g}
                    </option>
                  ))}
                  <option value={NEW_GROUP_SENTINEL}>+ New group...</option>
                  <option value={UNGROUPED_SENTINEL}>Ungrouped (none)</option>
                </select>
                {editGroupChoice === NEW_GROUP_SENTINEL ? (
                  <input
                    aria-label="Edit new group name"
                    type="text"
                    maxLength={60}
                    placeholder="Enter new group name"
                    value={editCustomGroup}
                    onChange={(event) => setEditCustomGroup(event.target.value)}
                    className="mt-1 h-nav-row rounded-md border border-input bg-card px-3 text-sm text-foreground"
                  />
                ) : null}
              </div>

              <div className="flex flex-col gap-1">
                <label htmlFor="edit-person-name" className="text-xs font-medium text-secondary-foreground">
                  Person name
                </label>
                <input
                  id="edit-person-name"
                  type="text"
                  maxLength={100}
                  value={editName}
                  onChange={(event) => setEditName(event.target.value)}
                  className="h-nav-row rounded-md border border-input bg-card px-3 text-sm text-foreground"
                />
              </div>

              <div className="flex flex-col gap-1">
                <label htmlFor="edit-person-opening-date" className="text-xs font-medium text-secondary-foreground">
                  Tracking start date
                </label>
                <input
                  id="edit-person-opening-date"
                  type="date"
                  value={editOpeningDate}
                  onChange={(event) => setEditOpeningDate(event.target.value)}
                  className="h-nav-row rounded-md border border-input bg-card px-3 text-sm text-foreground"
                />
              </div>

              <div className="flex flex-col gap-1">
                <label htmlFor="edit-person-opening-balance" className="text-xs font-medium text-secondary-foreground">
                  Opening balance (₹)
                </label>
                <input
                  id="edit-person-opening-balance"
                  type="text"
                  inputMode="decimal"
                  value={editOpeningBalance}
                  onChange={(event) => setEditOpeningBalance(event.target.value)}
                  className="h-nav-row rounded-md border border-input bg-card px-3 text-sm text-foreground tabular-nums"
                />
              </div>
            </div>

            <div className="flex flex-wrap items-center justify-between gap-3 border-t border-border pt-3">
              <div className="flex flex-wrap items-center gap-3">
                {editingPerson.canDelete ? (
                  <Button
                    type="button"
                    variant="outline"
                    size="sm"
                    disabled={deleteMutation.isPending}
                    onClick={() => setDeleteConfirmPerson(editingPerson)}
                    className="text-destructive"
                  >
                    Delete person
                  </Button>
                ) : null}
              </div>

              <div className="flex gap-2">
                <Button type="submit" disabled={updatePersonMutation.isPending}>
                  {updatePersonMutation.isPending ? "Saving..." : "Update person"}
                </Button>
                <Button type="button" variant="outline" onClick={() => setEditingPerson(null)}>
                  Cancel
                </Button>
              </div>
            </div>
          </form>
        </section>
      ) : null}

      <div className="flex flex-wrap items-center justify-between gap-3">
        <p className="text-xs text-muted-foreground">
          {activeLoanPeople.length} active {activeLoanPeople.length === 1 ? "person" : "people"} across{" "}
          {groupSections.filter((g) => !g.isUngrouped).length} groups
        </p>

        <label className="inline-flex cursor-pointer items-center gap-2 text-xs text-secondary-foreground">
          <input
            type="checkbox"
            checked={showArchived}
            onChange={(event) => setShowArchived(event.target.checked)}
            className="h-4 w-4 rounded border border-input"
          />
          <span>Show archived</span>
        </label>
      </div>

      {accountsQuery.isLoading ? (
        <p className="text-sm text-muted-foreground">Loading loan parties...</p>
      ) : accountsQuery.isError ? (
        <div className="text-sm text-destructive" role="alert">
          {toDisplayErrorMessage(accountsQuery.error, "Could not load loan parties.")}
        </div>
      ) : (
        <div className="flex flex-col gap-5">
          {groupSections.map((group) => (
            <section
              key={group.key}
              aria-label={`Loan group ${group.title}`}
              className="rounded-xl border border-border bg-card p-5"
            >
              <div className="flex flex-wrap items-center justify-between gap-3 border-b border-border pb-3">
                <div>
                  <div className="flex flex-wrap items-center gap-2">
                    <h2 className="text-base font-medium text-foreground">{group.title}</h2>
                    <span className="text-xs text-muted-foreground tabular-nums">
                      {group.activeCount} active
                    </span>
                  </div>
                  {group.isUngrouped ? (
                    <p className="mt-0.5 text-xs text-muted-foreground">
                      Existing Money lent accounts without a group. Click Edit to place them in Friend loan or Family loan.
                    </p>
                  ) : null}
                </div>

                <div className="flex flex-wrap items-center gap-3">
                  <span className="text-sm font-medium text-foreground tabular-nums">
                    {formatInr(group.subtotal)}
                  </span>
                  {!group.isUngrouped && group.people.length > 0 ? (
                    <Button
                      type="button"
                      variant="ghost"
                      size="sm"
                      onClick={() => {
                        setRenamingGroup(group.title);
                        setRenameGroupValue(group.title);
                        setActionError(null);
                      }}
                    >
                      Rename group
                    </Button>
                  ) : null}
                  <Button
                    type="button"
                    variant="outline"
                    size="sm"
                    onClick={() => openAddPersonInGroup(group.isUngrouped ? null : group.title)}
                  >
                    <Plus className="h-icon-sm w-icon-sm" aria-hidden="true" />
                    Add person
                  </Button>
                </div>
              </div>

              {renamingGroup === group.title ? (
                <form
                  onSubmit={(event) => {
                    event.preventDefault();
                    const nextName = renameGroupValue.trim();
                    if (!nextName || nextName.length > 60) {
                      setActionError("Group name must be between 1 and 60 characters.");
                      return;
                    }
                    if (nextName === group.title) {
                      setRenamingGroup(null);
                      return;
                    }
                    renameGroupMutation.mutate({
                      oldName: group.title,
                      newName: nextName,
                      people: group.people,
                    });
                  }}
                  className="mt-3 flex flex-wrap items-end gap-2 rounded-md border border-border bg-background p-3"
                >
                  <div className="flex flex-col gap-1">
                    <label htmlFor={`rename-${group.key}`} className="text-xs font-medium text-secondary-foreground">
                      New group name
                    </label>
                    <input
                      id={`rename-${group.key}`}
                      type="text"
                      maxLength={60}
                      value={renameGroupValue}
                      onChange={(event) => setRenameGroupValue(event.target.value)}
                      className="h-8 rounded-md border border-input bg-card px-2 text-sm text-foreground"
                    />
                  </div>
                  <Button type="submit" size="sm" disabled={renameGroupMutation.isPending}>
                    Save name
                  </Button>
                  <Button
                    type="button"
                    size="sm"
                    variant="ghost"
                    onClick={() => setRenamingGroup(null)}
                  >
                    Cancel
                  </Button>
                </form>
              ) : null}

              {group.people.length === 0 ? (
                <p className="mt-3 text-xs text-muted-foreground">
                  No people in {group.title} yet. Click <strong>Add person</strong> to add someone.
                </p>
              ) : (
                <div className="mt-3 overflow-x-auto">
                  <table className="w-full border-collapse text-left text-sm">
                    <thead>
                      <tr className="h-table-row-dense border-b border-border text-xs text-muted-foreground">
                        <th className="pr-4 font-medium">Person</th>
                        <th className="pr-4 text-right font-medium">Loan balance</th>
                        <th className="pr-4 font-medium">Last activity</th>
                        <th className="pr-4 font-medium">Status</th>
                        <th className="text-right font-medium">Actions</th>
                      </tr>
                    </thead>
                    <tbody className="divide-y divide-border">
                      {group.people.map((person) => {
                        const balPaise = parsePaise(person.balance);
                        const isZero = balPaise === 0n;
                        const isSelected = selectedPersonId === person.id;

                        return (
                          <tr
                            key={person.id}
                            className={cn(
                              "h-table-row cursor-pointer transition-colors hover:bg-muted/50",
                              isSelected ? "bg-primary-soft/50" : "",
                            )}
                            onClick={() => selectPersonLedger(person)}
                          >
                            <td className="pr-4 font-medium text-foreground">
                              <button
                                type="button"
                                onClick={(event) => {
                                  event.stopPropagation();
                                  selectPersonLedger(person);
                                }}
                                className="text-left font-medium text-foreground underline-offset-4 hover:text-primary hover:underline"
                              >
                                {person.name}
                              </button>
                            </td>
                            <td
                              className={cn(
                                "pr-4 text-right font-medium tabular-nums",
                                balPaise < 0n ? "text-warning" : "text-foreground",
                              )}
                            >
                              {formatInr(person.balance)}
                            </td>
                            <td className="pr-4 text-secondary-foreground tabular-nums">
                              {formatDateOnly(person.balanceAsOf, "Opening")}
                            </td>
                            <td className="pr-4">
                              {person.archived ? (
                                <StatusBadge tone="neutral" label="Archived" />
                              ) : isZero ? (
                                <StatusBadge tone="ok" label="Settled · Ready to archive" />
                              ) : balPaise > 0n ? (
                                <StatusBadge tone="info" label="Owed" />
                              ) : (
                                <StatusBadge tone="warn" label="Overpaid" />
                              )}
                            </td>
                            <td className="text-right">
                              <div className="relative inline-flex items-center justify-end gap-1">
                                <Button
                                  type="button"
                                  variant={isSelected ? "default" : "outline"}
                                  size="sm"
                                  onClick={(event) => {
                                    event.stopPropagation();
                                    selectPersonLedger(person);
                                  }}
                                >
                                  <BookOpen className="h-icon-sm w-icon-sm" aria-hidden="true" />
                                  Ledger
                                </Button>
                                {!person.archived ? (
                                  <Button
                                    type="button"
                                    variant="ghost"
                                    size="sm"
                                    disabled={!isZero || archiveMutation.isPending}
                                    title={
                                      isZero
                                        ? `Archive ${person.name}`
                                        : "Balance must be ₹0.00 before archiving"
                                    }
                                    onClick={(event) => {
                                      event.stopPropagation();
                                      setActionError(null);
                                      setArchiveConfirmPerson(person);
                                    }}
                                  >
                                    Archive
                                  </Button>
                                ) : (
                                  <Button
                                    type="button"
                                    variant="ghost"
                                    size="sm"
                                    disabled={archiveMutation.isPending}
                                    onClick={(event) => {
                                      event.stopPropagation();
                                      archiveMutation.mutate({ id: person.id, archived: false });
                                    }}
                                  >
                                    Unarchive
                                  </Button>
                                )}
                                <Button
                                  type="button"
                                  variant="ghost"
                                  size="sm"
                                  onClick={(event) => {
                                    event.stopPropagation();
                                    startEditPerson(person);
                                  }}
                                >
                                  Edit
                                </Button>
                                {person.canDelete ? (
                                  <>
                                    <Button
                                      type="button"
                                      variant="ghost"
                                      size="sm"
                                      aria-label={`More actions for ${person.name}`}
                                      aria-expanded={openMenuPersonId === person.id}
                                      onClick={(event) => {
                                        event.stopPropagation();
                                        setOpenMenuPersonId((prev) =>
                                          prev === person.id ? null : person.id,
                                        );
                                      }}
                                    >
                                      <MoreHorizontal className="h-icon-sm w-icon-sm" aria-hidden="true" />
                                    </Button>
                                    {openMenuPersonId === person.id ? (
                                      <div
                                        role="menu"
                                        aria-label={`Menu for ${person.name}`}
                                        onClick={(event) => event.stopPropagation()}
                                        className="tt-glass-strong absolute right-0 top-full z-20 mt-1 min-w-36 rounded-md border border-border p-1 text-left"
                                      >
                                        <button
                                          type="button"
                                          role="menuitem"
                                          className="block w-full rounded px-3 py-2 text-left text-xs text-destructive hover:bg-destructive-soft"
                                          onClick={() => {
                                            setOpenMenuPersonId(null);
                                            setActionError(null);
                                            setDeleteConfirmPerson(person);
                                          }}
                                        >
                                          Delete
                                        </button>
                                      </div>
                                    ) : null}
                                  </>
                                ) : null}
                              </div>
                            </td>
                          </tr>
                        );
                      })}
                    </tbody>
                  </table>
                </div>
              )}
            </section>
          ))}
        </div>
      )}

      {/* Selected person's dedicated ledger */}
      {selectedPerson ? (
        <section
          aria-label={`Ledger for ${selectedPerson.name}`}
          className="rounded-xl border border-primary bg-card p-5"
        >
          <div className="flex flex-wrap items-start justify-between gap-4 border-b border-border pb-4">
            <div>
              <div className="flex flex-wrap items-center gap-2">
                <h2 className="text-base font-medium text-foreground">
                  {selectedPerson.name}&apos;s ledger
                </h2>
                {selectedPerson.loanGroup ? (
                  <StatusBadge tone="neutral" label={selectedPerson.loanGroup} />
                ) : null}
                {selectedPerson.archived ? (
                  <StatusBadge tone="neutral" label="Archived" />
                ) : parsePaise(selectedPerson.balance) === 0n ? (
                  <StatusBadge tone="ok" label="Settled" />
                ) : null}
              </div>
              <p className="mt-1 text-xs text-muted-foreground tabular-nums">
                Started {formatDateOnly(selectedPerson.openingDate)} with{" "}
                {formatInr(selectedPerson.openingBalance)} · Current balance:{" "}
                <strong className="font-medium text-foreground">
                  {formatInr(selectedPerson.balance)}
                </strong>
              </p>
            </div>

            <div className="flex flex-wrap items-center gap-2">
              {!selectedPerson.archived ? (
                <Button
                  type="button"
                  size="sm"
                  variant="outline"
                  onClick={() => {
                    setShowQuickEntryForm((prev) => !prev);
                    setQuickMode("repayment");
                    setQuickDate(todayIsoLocal());
                    setQuickAmount("");
                    setQuickDescription("");
                    setQuickOffsetAccountId(quickTransferOffsetAccounts[0]?.id ?? "");
                    setQuickOffsetCategoryId(quickExpenseCategories[0]?.id ?? "");
                    setActionError(null);
                  }}
                >
                  <Plus className="h-icon-sm w-icon-sm" aria-hidden="true" />
                  {showQuickEntryForm ? "Close entry form" : "Record cash / manual entry"}
                </Button>
              ) : null}

              <Button
                type="button"
                size="sm"
                variant="outline"
                onClick={() => {
                  openAccountInLedger(selectedPerson.id);
                  navigate("/ledger");
                }}
              >
                Open in full Ledger →
              </Button>
            </div>
          </div>

          {showQuickEntryForm ? (
            <form
              onSubmit={handleQuickEntrySubmit}
              className="mt-4 grid grid-cols-1 gap-3 rounded-lg border border-border bg-surface-raised p-4 sm:grid-cols-5"
            >
              <div className="flex flex-col gap-1">
                <label htmlFor="quick-mode" className="text-xs font-medium text-secondary-foreground">
                  Entry type
                </label>
                <select
                  id="quick-mode"
                  value={quickMode}
                  onChange={(event) => setQuickMode(event.target.value as QuickEntryMode)}
                  className="h-nav-row rounded-md border border-input bg-card px-2 text-xs text-foreground"
                >
                  <option value="repayment">Repayment received (cash/bank)</option>
                  <option value="loan_given">Loan given (cash/bank)</option>
                  <option value="write_off">Write off / forgive balance</option>
                </select>
              </div>

              <div className="flex flex-col gap-1">
                <label htmlFor="quick-date" className="text-xs font-medium text-secondary-foreground">
                  Date
                </label>
                <input
                  id="quick-date"
                  type="date"
                  value={quickDate}
                  onChange={(event) => setQuickDate(event.target.value)}
                  className="h-nav-row rounded-md border border-input bg-card px-2 text-xs text-foreground"
                />
              </div>

              {quickMode === "write_off" ? (
                <div className="flex flex-col gap-1">
                  <label htmlFor="quick-category" className="text-xs font-medium text-secondary-foreground">
                    Expense category
                  </label>
                  <select
                    id="quick-category"
                    value={quickOffsetCategoryId}
                    onChange={(event) =>
                      setQuickOffsetCategoryId(event.target.value ? Number(event.target.value) : "")
                    }
                    className="h-nav-row rounded-md border border-input bg-card px-2 text-xs text-foreground"
                  >
                    <option value="">Select category...</option>
                    {quickExpenseCategories.map((cat) => (
                      <option key={cat.id} value={cat.id}>
                        {cat.name}
                      </option>
                    ))}
                  </select>
                </div>
              ) : (
                <div className="flex flex-col gap-1">
                  <label htmlFor="quick-account" className="text-xs font-medium text-secondary-foreground">
                    {quickMode === "repayment" ? "Received into account" : "Paid from account"}
                  </label>
                  <select
                    id="quick-account"
                    value={quickOffsetAccountId}
                    onChange={(event) =>
                      setQuickOffsetAccountId(event.target.value ? Number(event.target.value) : "")
                    }
                    className="h-nav-row rounded-md border border-input bg-card px-2 text-xs text-foreground"
                  >
                    <option value="">Select account...</option>
                    {quickTransferOffsetAccounts.map((acc) => (
                      <option key={acc.id} value={acc.id}>
                        {acc.name}
                      </option>
                    ))}
                  </select>
                </div>
              )}

              <div className="flex flex-col gap-1">
                <label htmlFor="quick-amount" className="text-xs font-medium text-secondary-foreground">
                  Amount (₹)
                </label>
                <input
                  id="quick-amount"
                  type="text"
                  inputMode="decimal"
                  placeholder="0.00"
                  value={quickAmount}
                  onChange={(event) => setQuickAmount(event.target.value)}
                  className="h-nav-row rounded-md border border-input bg-card px-2 text-xs text-foreground tabular-nums"
                />
              </div>

              <div className="flex flex-col gap-1">
                <label htmlFor="quick-desc" className="text-xs font-medium text-secondary-foreground">
                  Note (optional)
                </label>
                <input
                  id="quick-desc"
                  type="text"
                  maxLength={200}
                  placeholder="Optional description"
                  value={quickDescription}
                  onChange={(event) => setQuickDescription(event.target.value)}
                  className="h-nav-row rounded-md border border-input bg-card px-2 text-xs text-foreground"
                />
              </div>

              <div className="sm:col-span-5 flex justify-end gap-2">
                <Button
                  type="button"
                  size="sm"
                  variant="ghost"
                  onClick={() => setShowQuickEntryForm(false)}
                >
                  Cancel
                </Button>
                <Button type="submit" size="sm" disabled={quickEntryMutation.isPending}>
                  {quickEntryMutation.isPending ? "Saving..." : "Post entry"}
                </Button>
              </div>
            </form>
          ) : null}

          {entriesQuery.isLoading ? (
            <p className="mt-4 text-sm text-muted-foreground">Loading ledger entries...</p>
          ) : entriesQuery.isError ? (
            <p className="mt-4 text-sm text-destructive" role="alert">
              {toDisplayErrorMessage(entriesQuery.error, "Could not load ledger entries.")}
            </p>
          ) : ledgerRows.length === 0 ? (
            <p className="mt-4 text-sm text-muted-foreground">
              No ledger entries for {selectedPerson.name} yet. Label a transaction in Lines as Transfer or Split to{" "}
              <strong>{selectedPerson.name}</strong>, or record a cash/manual entry above.
            </p>
          ) : (
            <div className="mt-4 flex flex-col gap-3">
              <div className="overflow-x-auto">
                <table className="w-full border-collapse text-left text-sm">
                  <thead>
                    <tr className="h-table-row-dense border-b border-border text-xs text-muted-foreground">
                      <th className="pr-4 font-medium">Date</th>
                      <th className="pr-4 font-medium">Description</th>
                      <th className="pr-4 font-medium">Account / Category</th>
                      <th className="pr-4 text-right font-medium">Change</th>
                      <th className="text-right font-medium">Running balance</th>
                    </tr>
                  </thead>
                  <tbody className="divide-y divide-border">
                    {ledgerRows.map((row) => (
                      <tr key={row.entry.id} className="h-table-row">
                        <td className="pr-4 text-secondary-foreground tabular-nums">
                          {formatDateOnly(row.entry.entryDate)}
                        </td>
                        <td className="pr-4 font-medium text-foreground">{row.entry.description}</td>
                        <td className="pr-4 text-secondary-foreground">{row.counterLabel}</td>
                        <td
                          className={cn(
                            "pr-4 text-right font-medium tabular-nums",
                            row.deltaPaise > 0n
                              ? "text-info"
                              : row.deltaPaise < 0n
                                ? "text-positive"
                                : "text-foreground",
                          )}
                        >
                          {row.deltaText}
                        </td>
                        <td className="text-right font-medium text-foreground tabular-nums">
                          {formatInr(row.balanceAfterText)}
                        </td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>

              {entriesQuery.data?.nextCursor ? (
                <div className="flex justify-center">
                  <Button
                    type="button"
                    size="sm"
                    variant="outline"
                    onClick={() => {
                      setLoadedExtraEntries(personEntries);
                      setLedgerCursor(entriesQuery.data?.nextCursor ?? undefined);
                    }}
                  >
                    Load older entries
                  </Button>
                </div>
              ) : null}
            </div>
          )}
        </section>
      ) : null}

      {archiveConfirmPerson ? (
        <div
          role="dialog"
          aria-modal="true"
          aria-labelledby="archive-person-title"
          className="fixed inset-0 z-50 flex items-center justify-center bg-backdrop p-4"
        >
          <div className="w-full max-w-unlock rounded-lg border border-border bg-card p-6">
            <h2 id="archive-person-title" className="text-base font-medium text-foreground">
              Archive {archiveConfirmPerson.name}?
            </h2>
            <p className="mt-2 text-sm text-secondary-foreground">
              Their balance is ₹0.00. They will be hidden from active loan parties and new label pickers, while keeping their past ledger intact. You can unarchive them anytime.
            </p>
            <div className="mt-5 flex justify-end gap-2">
              <Button
                type="button"
                variant="outline"
                disabled={archiveMutation.isPending}
                onClick={() => setArchiveConfirmPerson(null)}
              >
                Cancel
              </Button>
              <Button
                type="button"
                variant="destructive"
                disabled={archiveMutation.isPending}
                onClick={() =>
                  archiveMutation.mutate({ id: archiveConfirmPerson.id, archived: true })
                }
              >
                {archiveMutation.isPending ? "Archiving..." : "Archive"}
              </Button>
            </div>
          </div>
        </div>
      ) : null}

      {deleteConfirmPerson ? (
        <div
          role="dialog"
          aria-modal="true"
          aria-labelledby="delete-person-title"
          className="fixed inset-0 z-50 flex items-center justify-center bg-backdrop p-4"
        >
          <div className="w-full max-w-unlock rounded-lg border border-border bg-card p-6">
            <h2 id="delete-person-title" className="text-base font-medium text-foreground">
              Delete {deleteConfirmPerson.name}?
            </h2>
            <p className="mt-2 text-sm text-secondary-foreground">
              This permanently removes this unused loan party and any initial opening balance entry recorded for them. This cannot be undone.
            </p>
            <div className="mt-5 flex justify-end gap-2">
              <Button
                type="button"
                variant="outline"
                disabled={deleteMutation.isPending}
                onClick={() => setDeleteConfirmPerson(null)}
              >
                Cancel
              </Button>
              <Button
                type="button"
                variant="destructive"
                disabled={deleteMutation.isPending}
                onClick={() =>
                  deleteMutation.mutate({
                    id: deleteConfirmPerson.id,
                    name: deleteConfirmPerson.name,
                  })
                }
              >
                {deleteMutation.isPending ? "Deleting..." : "Delete person"}
              </Button>
            </div>
          </div>
        </div>
      ) : null}
    </div>
  );
}
