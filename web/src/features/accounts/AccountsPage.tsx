import { useMemo, useState } from "react";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { AlertCircle, CheckCircle2, Plus } from "lucide-react";
import { Link, useNavigate } from "react-router";
import {
  ApiError,
  createAccount,
  fetchAccounts,
  updateAccount,
  type Account,
  type AccountInput,
  type AccountPatch,
} from "@/api/client";
import { useLedgerFilters } from "@/app/LedgerFilterContext";
import { formatDateOnly } from "@/lib/dates";
import { toDisplayErrorMessage } from "@/lib/errors";
import { formatMoney, isNegativeMoney, isValidMoneyString } from "@/lib/money";
import { cn } from "@/lib/utils";
import { Button } from "@/ui/button";
import { StatusBadge } from "@/ui/status-badge";
import { PortfolioSections } from "./PortfolioSections";

function isDepositKind(kind: Account["kind"]): boolean {
  return kind === "fd" || kind === "rd";
}

type CreatableAccountKind = Exclude<Account["kind"], "clearing">;
type AccountInstitution = Account["institution"];

const ACCOUNT_KIND_OPTIONS: Array<{ value: CreatableAccountKind; label: string }> = [
  { value: "savings", label: "Savings" },
  { value: "credit_card", label: "Credit card" },
  { value: "loan", label: "Loan" },
  { value: "cash", label: "Cash" },
  { value: "epf", label: "EPF" },
  { value: "ppf", label: "PPF" },
  { value: "fd", label: "Fixed deposit (FD)" },
  { value: "rd", label: "Recurring deposit (RD)" },
  { value: "investment", label: "Investment" },
  { value: "us_broker", label: "US broker" },
  { value: "money_lent", label: "Money lent" },
];

const INSTITUTION_OPTIONS: Array<{ value: AccountInstitution; label: string }> = [
  { value: "sbi", label: "SBI" },
  { value: "axis", label: "Axis" },
  { value: "sbi_card", label: "SBI Card" },
  { value: "icici", label: "ICICI" },
  { value: "indmoney", label: "INDmoney" },
  { value: "cdsl", label: "CDSL" },
  { value: "epfo", label: "EPFO" },
  { value: "ppf_bank", label: "PPF Bank" },
  { value: "self", label: "Self / Cash" },
];

function normalizeMoneyInput(raw: string): string | null {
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

export function AccountsPage() {
  const queryClient = useQueryClient();
  const navigate = useNavigate();
  const { openAccountInLedger } = useLedgerFilters();

  const [showAddForm, setShowAddForm] = useState(false);
  const [newName, setNewName] = useState("");
  const [newKind, setNewKind] = useState<CreatableAccountKind>("savings");
  const [newInstitution, setNewInstitution] = useState<AccountInstitution>("sbi");
  const [newMasked, setNewMasked] = useState("");
  const [newOpeningDate, setNewOpeningDate] = useState("2026-04-01");
  const [newMaturityDate, setNewMaturityDate] = useState("");
  const [newOpeningBalance, setNewOpeningBalance] = useState("0.00");
  const [newDueDay, setNewDueDay] = useState("");

  const [editingAccount, setEditingAccount] = useState<Account | null>(null);
  const [editName, setEditName] = useState("");
  const [editMasked, setEditMasked] = useState("");
  const [editOpeningBalance, setEditOpeningBalance] = useState("");
  const [editMaturityDate, setEditMaturityDate] = useState("");
  const [editDueDay, setEditDueDay] = useState("");

  const [showArchived, setShowArchived] = useState(false);
  const [archiveConfirmAccount, setArchiveConfirmAccount] = useState<Account | null>(null);

  const [feedback, setFeedback] = useState<string | null>(null);
  const [actionError, setActionError] = useState<string | null>(null);

  const accountsQuery = useQuery({
    queryKey: ["accounts", { includeArchived: showArchived }],
    queryFn: () => fetchAccounts(showArchived),
    retry: false,
  });

  const accounts = useMemo(
    () => (accountsQuery.data ?? []).filter((a) => a.kind !== "clearing"),
    [accountsQuery.data],
  );

  const createMutation = useMutation({
    mutationFn: createAccount,
    onMutate: () => {
      setActionError(null);
      setFeedback(null);
    },
    onSuccess: (created) => {
      setShowAddForm(false);
      setNewName("");
      setNewMasked("");
      setNewMaturityDate("");
      setNewOpeningBalance("0.00");
      setNewDueDay("");
      setFeedback(`Added account "${created.name}".`);
      void queryClient.invalidateQueries({ queryKey: ["accounts"] });
      void queryClient.invalidateQueries({ queryKey: ["import-preview"] });
    },
    onError: (err) => {
      setActionError(toDisplayErrorMessage(err, "Could not create account."));
    },
  });

  const updateMutation = useMutation({
    mutationFn: ({ id, patch }: { id: number; patch: AccountPatch }) => updateAccount(id, patch),
    onMutate: () => {
      setActionError(null);
      setFeedback(null);
    },
    onSuccess: (updated) => {
      setEditingAccount(null);
      setFeedback(`Updated account "${updated.name}".`);
      void queryClient.invalidateQueries({ queryKey: ["accounts"] });
      void queryClient.invalidateQueries({ queryKey: ["import-preview"] });
    },
    onError: (err) => {
      setActionError(toDisplayErrorMessage(err, "Could not update account."));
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
      setArchiveConfirmAccount(null);
      setEditingAccount((prev) =>
        prev?.id === updated.id ? (updated.archived ? null : updated) : prev,
      );
      setFeedback(
        updated.archived
          ? `Archived account "${updated.name}".`
          : `Unarchived account "${updated.name}".`,
      );
      void queryClient.invalidateQueries({ queryKey: ["accounts"] });
      void queryClient.invalidateQueries({ queryKey: ["import-preview"] });
    },
    onError: (err) => {
      setArchiveConfirmAccount(null);
      setActionError(toDisplayErrorMessage(err, "Could not update archive state."));
    },
  });

  function handleCreateSubmit(event: React.FormEvent) {
    event.preventDefault();
    setActionError(null);

    const trimmedName = newName.trim();
    if (!trimmedName) {
      setActionError("Account name is required.");
      return;
    }

    const normalizedBalance = normalizeMoneyInput(newOpeningBalance);
    if (!normalizedBalance) {
      setActionError("Opening balance must be a valid amount (e.g. 0.00 or 22592.51).");
      return;
    }

    const trimmedMasked = newMasked.trim();
    if (trimmedMasked && !/^\d{4}$/.test(trimmedMasked)) {
      setActionError("Last 4 digits must be exactly 4 digits (or leave blank).");
      return;
    }

    let dueDayNum: number | undefined;
    if (newKind === "credit_card" && newDueDay.trim()) {
      const parsed = Number(newDueDay.trim());
      if (!Number.isInteger(parsed) || parsed < 1 || parsed > 31) {
        setActionError("Statement due day must be between 1 and 31.");
        return;
      }
      dueDayNum = parsed;
    }

    if (isDepositKind(newKind)) {
      if (!newMaturityDate) {
        setActionError("Maturity date is required for FD and RD accounts.");
        return;
      }
      if (newMaturityDate <= newOpeningDate) {
        setActionError("Maturity date must be after the opening date.");
        return;
      }
    }

    const payload: AccountInput = {
      kind: newKind,
      name: trimmedName,
      institution: newInstitution,
      currency: newKind === "us_broker" ? "USD" : "INR",
      openingDate: newOpeningDate,
      openingBalance: normalizedBalance,
      ...(isDepositKind(newKind) ? { maturityDate: newMaturityDate } : {}),
      ...(trimmedMasked ? { maskedIdentifier: trimmedMasked } : {}),
      ...(dueDayNum !== undefined ? { statementDueDay: dueDayNum } : {}),
    };

    createMutation.mutate(payload);
  }

  function handleEditSubmit(event: React.FormEvent) {
    event.preventDefault();
    if (!editingAccount) {
      return;
    }

    setActionError(null);
    const trimmedName = editName.trim();
    if (!trimmedName) {
      setActionError("Account name is required.");
      return;
    }

    const normalizedBalance = normalizeMoneyInput(editOpeningBalance);
    if (!normalizedBalance) {
      setActionError("Opening balance must be a valid amount (e.g. 0.00 or 22592.51).");
      return;
    }

    const trimmedMasked = editMasked.trim();
    if (trimmedMasked && !/^\d{4}$/.test(trimmedMasked)) {
      setActionError("Last 4 digits must be exactly 4 digits (or leave blank).");
      return;
    }

    let dueDayVal: number | null | undefined;
    if (editingAccount.kind === "credit_card") {
      if (!editDueDay.trim()) {
        dueDayVal = null;
      } else {
        const parsed = Number(editDueDay.trim());
        if (!Number.isInteger(parsed) || parsed < 1 || parsed > 31) {
          setActionError("Statement due day must be between 1 and 31.");
          return;
        }
        dueDayVal = parsed;
      }
    }

    if (isDepositKind(editingAccount.kind)) {
      if (!editMaturityDate) {
        setActionError("Maturity date cannot be cleared.");
        return;
      }
      if (editMaturityDate <= editingAccount.openingDate) {
        setActionError("Maturity date must be after the opening date.");
        return;
      }
    }

    const patch: AccountPatch = {
      name: trimmedName,
      openingBalance: normalizedBalance,
      ...(isDepositKind(editingAccount.kind) ? { maturityDate: editMaturityDate } : {}),
      ...(trimmedMasked ? { maskedIdentifier: trimmedMasked } : {}),
      ...(editingAccount.kind === "credit_card" ? { statementDueDay: dueDayVal } : {}),
    };

    updateMutation.mutate({ id: editingAccount.id, patch });
  }

  return (
    <div className="tt-reveal flex flex-col gap-6">
      <header className="flex flex-wrap items-start justify-between gap-4">
        <div>
          <h1 className="text-title font-medium text-foreground">Accounts</h1>
          <p className="mt-1 text-sm text-secondary-foreground">
            Configured ledger accounts and balances. Add the last 4 digits so statement imports match automatically.
          </p>
        </div>

        <Button
          type="button"
          onClick={() => {
            setShowAddForm((prev) => !prev);
            setEditingAccount(null);
            setActionError(null);
          }}
        >
          <Plus className="h-icon-sm w-icon-sm" aria-hidden="true" />
          {showAddForm ? "Close form" : "Add account"}
        </Button>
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

      {showAddForm ? (
        <section aria-label="Add account" className="rounded-lg border border-primary bg-card p-5">
          <h2 className="text-base font-medium text-foreground">New account</h2>
          <form onSubmit={handleCreateSubmit} className="mt-4 flex flex-col gap-4">
            <div className="grid grid-cols-1 gap-3 sm:grid-cols-3">
              <div className="flex flex-col gap-1">
                <label htmlFor="acc-name" className="text-xs font-medium text-secondary-foreground">
                  Account name
                </label>
                <input
                  id="acc-name"
                  type="text"
                  maxLength={100}
                  placeholder="e.g. SBI Savings"
                  value={newName}
                  onChange={(event) => setNewName(event.target.value)}
                  className="h-nav-row rounded-md border border-input bg-card px-3 text-sm text-foreground"
                />
              </div>

              <div className="flex flex-col gap-1">
                <label htmlFor="acc-kind" className="text-xs font-medium text-secondary-foreground">
                  Kind
                </label>
                <select
                  id="acc-kind"
                  value={newKind}
                  onChange={(event) => {
                    const kind = event.target.value as CreatableAccountKind;
                    setNewKind(kind);
                    if (kind === "cash") {
                      setNewInstitution("self");
                    }
                    if (!isDepositKind(kind)) {
                      setNewMaturityDate("");
                    }
                  }}
                  className="h-nav-row rounded-md border border-input bg-card px-3 text-sm text-foreground"
                >
                  {ACCOUNT_KIND_OPTIONS.map((opt) => (
                    <option key={opt.value} value={opt.value}>
                      {opt.label}
                    </option>
                  ))}
                </select>
              </div>

              <div className="flex flex-col gap-1">
                <label htmlFor="acc-institution" className="text-xs font-medium text-secondary-foreground">
                  Institution
                </label>
                <select
                  id="acc-institution"
                  value={newInstitution}
                  onChange={(event) => setNewInstitution(event.target.value as AccountInstitution)}
                  className="h-nav-row rounded-md border border-input bg-card px-3 text-sm text-foreground"
                >
                  {INSTITUTION_OPTIONS.map((opt) => (
                    <option key={opt.value} value={opt.value}>
                      {opt.label}
                    </option>
                  ))}
                </select>
              </div>
            </div>

            <div className="grid grid-cols-1 gap-3 sm:grid-cols-4">
              <div className="flex flex-col gap-1">
                <label htmlFor="acc-masked" className="text-xs font-medium text-secondary-foreground">
                  Last 4 digits (optional)
                </label>
                <input
                  id="acc-masked"
                  type="text"
                  maxLength={4}
                  placeholder="e.g. 5951"
                  value={newMasked}
                  onChange={(event) => setNewMasked(event.target.value)}
                  className="h-nav-row rounded-md border border-input bg-card px-3 text-sm text-foreground tabular-nums"
                />
              </div>

              <div className="flex flex-col gap-1">
                <label htmlFor="acc-opening-date" className="text-xs font-medium text-secondary-foreground">
                  Opening date
                </label>
                <input
                  id="acc-opening-date"
                  type="date"
                  value={newOpeningDate}
                  onChange={(event) => setNewOpeningDate(event.target.value)}
                  className="h-nav-row rounded-md border border-input bg-card px-3 text-sm text-foreground"
                />
                {isDepositKind(newKind) ? (
                  <div className="mt-2 flex flex-col gap-1">
                    <label htmlFor="acc-maturity-date" className="text-xs font-medium text-secondary-foreground">
                      Maturity date
                    </label>
                    <input
                      id="acc-maturity-date"
                      type="date"
                      required
                      value={newMaturityDate}
                      onChange={(event) => setNewMaturityDate(event.target.value)}
                      className="h-nav-row rounded-md border border-input bg-card px-3 text-sm text-foreground"
                    />
                    <p className="text-xs text-muted-foreground">
                      The day the deposit pays out. A renewed deposit is a new account.
                    </p>
                  </div>
                ) : null}
              </div>

              <div className="flex flex-col gap-1">
                <label htmlFor="acc-opening-balance" className="text-xs font-medium text-secondary-foreground">
                  Opening balance ({newKind === "loan" || newKind === "credit_card" ? "negative if owed" : "INR"})
                </label>
                <input
                  id="acc-opening-balance"
                  type="text"
                  inputMode="decimal"
                  value={newOpeningBalance}
                  onChange={(event) => setNewOpeningBalance(event.target.value)}
                  className="h-nav-row rounded-md border border-input bg-card px-3 text-sm text-foreground tabular-nums"
                />
              </div>

              {newKind === "credit_card" ? (
                <div className="flex flex-col gap-1">
                  <label htmlFor="acc-due-day" className="text-xs font-medium text-secondary-foreground">
                    Statement due day (1–31)
                  </label>
                  <input
                    id="acc-due-day"
                    type="number"
                    min={1}
                    max={31}
                    value={newDueDay}
                    onChange={(event) => setNewDueDay(event.target.value)}
                    className="h-nav-row rounded-md border border-input bg-card px-3 text-sm text-foreground tabular-nums"
                  />
                </div>
              ) : null}
            </div>

            <div className="flex gap-2">
              <Button type="submit" disabled={createMutation.isPending}>
                {createMutation.isPending ? "Saving..." : "Save account"}
              </Button>
              <Button
                type="button"
                variant="outline"
                onClick={() => setShowAddForm(false)}
              >
                Cancel
              </Button>
            </div>
          </form>
        </section>
      ) : null}

      {editingAccount ? (
        <section aria-label="Edit account" className="rounded-lg border border-primary bg-card p-5">
          <h2 className="text-base font-medium text-foreground">
            Edit {editingAccount.name}
          </h2>
          <form onSubmit={handleEditSubmit} className="mt-4 flex flex-col gap-4">
            <div className="grid grid-cols-1 gap-3 sm:grid-cols-4">
              <div className="flex flex-col gap-1">
                <label htmlFor="edit-acc-name" className="text-xs font-medium text-secondary-foreground">
                  Account name
                </label>
                <input
                  id="edit-acc-name"
                  type="text"
                  maxLength={100}
                  value={editName}
                  onChange={(event) => setEditName(event.target.value)}
                  className="h-nav-row rounded-md border border-input bg-card px-3 text-sm text-foreground"
                />
              </div>

              <div className="flex flex-col gap-1">
                <label htmlFor="edit-acc-masked" className="text-xs font-medium text-secondary-foreground">
                  Last 4 digits
                </label>
                <input
                  id="edit-acc-masked"
                  type="text"
                  maxLength={4}
                  value={editMasked}
                  onChange={(event) => setEditMasked(event.target.value)}
                  className="h-nav-row rounded-md border border-input bg-card px-3 text-sm text-foreground tabular-nums"
                />
              </div>

              <div className="flex flex-col gap-1">
                <label htmlFor="edit-acc-opening" className="text-xs font-medium text-secondary-foreground">
                  Opening balance
                </label>
                <input
                  id="edit-acc-opening"
                  type="text"
                  inputMode="decimal"
                  value={editOpeningBalance}
                  onChange={(event) => setEditOpeningBalance(event.target.value)}
                  className="h-nav-row rounded-md border border-input bg-card px-3 text-sm text-foreground tabular-nums"
                />
              </div>

              {isDepositKind(editingAccount.kind) ? (
                <div className="flex flex-col gap-1">
                  <label htmlFor="edit-acc-maturity" className="text-xs font-medium text-secondary-foreground">
                    Maturity date
                  </label>
                  <input
                    id="edit-acc-maturity"
                    type="date"
                    required
                    value={editMaturityDate}
                    onChange={(event) => setEditMaturityDate(event.target.value)}
                    className="h-nav-row rounded-md border border-input bg-card px-3 text-sm text-foreground"
                  />
                </div>
              ) : null}

              {editingAccount.kind === "credit_card" ? (
                <div className="flex flex-col gap-1">
                  <label htmlFor="edit-acc-due" className="text-xs font-medium text-secondary-foreground">
                    Statement due day
                  </label>
                  <input
                    id="edit-acc-due"
                    type="number"
                    min={1}
                    max={31}
                    value={editDueDay}
                    onChange={(event) => setEditDueDay(event.target.value)}
                    className="h-nav-row rounded-md border border-input bg-card px-3 text-sm text-foreground tabular-nums"
                  />
                </div>
              ) : null}
            </div>

            <div className="flex flex-wrap items-center justify-between gap-4 border-t border-border pt-3">
              <label
                htmlFor="edit-acc-archived"
                className="inline-flex cursor-pointer items-center gap-2 text-sm text-foreground"
              >
                <input
                  id="edit-acc-archived"
                  type="checkbox"
                  role="switch"
                  aria-checked={editingAccount.archived}
                  checked={editingAccount.archived}
                  disabled={archiveMutation.isPending}
                  onChange={(event) => {
                    if (event.target.checked) {
                      setActionError(null);
                      setArchiveConfirmAccount(editingAccount);
                    } else {
                      archiveMutation.mutate({ id: editingAccount.id, archived: false });
                    }
                  }}
                  className="h-4 w-4 rounded border border-input"
                />
                <span>Archived</span>
              </label>

              <div className="flex gap-2">
                <Button type="submit" disabled={updateMutation.isPending}>
                  {updateMutation.isPending ? "Saving..." : "Update account"}
                </Button>
                <Button
                  type="button"
                  variant="outline"
                  onClick={() => setEditingAccount(null)}
                >
                  Cancel
                </Button>
              </div>
            </div>
          </form>
        </section>
      ) : null}

      <section className="rounded-lg border border-border bg-card p-5">
        <div className="mb-3 flex items-center justify-end">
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
          <p className="text-sm text-muted-foreground">Loading accounts...</p>
        ) : accountsQuery.isError ? (
          <div className="text-sm text-destructive" role="alert">
            <p>
              {toDisplayErrorMessage(accountsQuery.error, "Could not load accounts.")}
            </p>
            {accountsQuery.error instanceof ApiError && accountsQuery.error.isSchemaBehind ? (
              <p className="mt-2">
                <Link to="/health" className="text-primary underline">
                  Open Health for migration instructions
                </Link>
              </p>
            ) : null}
          </div>
        ) : accounts.length === 0 ? (
          <p className="text-sm text-muted-foreground">
            No personal accounts yet. Click <strong>Add account</strong> above before committing imported statements.
          </p>
        ) : (
          <div className="overflow-x-auto">
            <table className="w-full border-collapse text-left text-sm">
              <thead>
                <tr className="h-table-row-dense border-b border-border text-xs text-muted-foreground">
                  <th className="pr-4 font-medium">Name</th>
                  <th className="pr-4 font-medium">Kind</th>
                  <th className="pr-4 font-medium">Institution</th>
                  <th className="pr-4 text-right font-medium">Balance</th>
                  <th className="pr-4 font-medium">As of</th>
                  <th className="pr-4 font-medium">Covered to</th>
                  <th className="text-right font-medium">Actions</th>
                </tr>
              </thead>
              <tbody className="divide-y divide-border">
                {accounts.map((account) => (
                  <tr
                    key={account.id}
                    className="h-table-row cursor-pointer transition-colors hover:bg-muted/50"
                    onClick={() => {
                      openAccountInLedger(account.id);
                      navigate("/ledger");
                    }}
                  >
                    <td className="pr-4 font-medium text-foreground">
                      <div className="flex flex-wrap items-center gap-2">
                        <Link
                          to="/ledger"
                          onClick={(event) => {
                            event.stopPropagation();
                            openAccountInLedger(account.id);
                          }}
                          className="text-foreground underline-offset-4 hover:text-primary hover:underline"
                        >
                          {account.name}
                        </Link>
                        {account.maskedIdentifier ? (
                          <span className="text-xs font-normal text-muted-foreground tabular-nums">
                            ••{account.maskedIdentifier}
                          </span>
                        ) : null}
                        {account.readyToArchive ? (
                          <button
                            type="button"
                            onClick={(event) => {
                              event.stopPropagation();
                              setActionError(null);
                              setArchiveConfirmAccount(account);
                            }}
                            className="cursor-pointer rounded-sm focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-ring"
                          >
                            <StatusBadge tone="ok" label="Ready to archive" />
                          </button>
                        ) : account.matured ? (
                          <span className="inline-flex flex-wrap items-center gap-2">
                            <StatusBadge tone="warn" label="Matured, balance left" />
                            <span className="text-xs font-normal text-muted-foreground">
                              Label the maturity credit first
                            </span>
                          </span>
                        ) : null}
                        {account.archived ? (
                          <StatusBadge tone="neutral" label="Archived" />
                        ) : null}
                      </div>
                      {isDepositKind(account.kind) && account.maturityDate ? (
                        <div className="mt-1 text-xs font-normal text-muted-foreground tabular-nums">
                          Matures {formatDateOnly(account.maturityDate)}
                        </div>
                      ) : null}
                    </td>
                    <td className="pr-4 text-secondary-foreground">{account.kind}</td>
                    <td className="pr-4 text-secondary-foreground">{account.institution}</td>
                    <td
                      className={cn(
                        "pr-4 text-right font-medium tabular-nums",
                        isNegativeMoney(account.balance) ? "text-destructive" : "text-foreground",
                      )}
                    >
                      {formatMoney(account.balance, account.currency)}
                    </td>
                    <td className="pr-4 text-secondary-foreground tabular-nums">
                      {formatDateOnly(account.balanceAsOf)}
                    </td>
                    <td className="pr-4 text-secondary-foreground tabular-nums">
                      {formatDateOnly(account.coveredTo)}
                    </td>
                    <td className="text-right">
                      <Button
                        type="button"
                        variant="ghost"
                        size="sm"
                        onClick={(event) => {
                          event.stopPropagation();
                          setShowAddForm(false);
                          setEditingAccount(account);
                          setEditName(account.name);
                          setEditMasked(account.maskedIdentifier ?? "");
                          setEditOpeningBalance(account.openingBalance);
                          setEditMaturityDate(account.maturityDate ?? "");
                          setEditDueDay(
                            account.statementDueDay !== null ? String(account.statementDueDay) : "",
                          );
                          setActionError(null);
                        }}
                      >
                        Edit
                      </Button>
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
      </section>

      <PortfolioSections accounts={accounts} />

      {archiveConfirmAccount ? (
        <div
          role="dialog"
          aria-modal="true"
          aria-labelledby="archive-dialog-title"
          className="fixed inset-0 z-50 flex items-center justify-center bg-backdrop p-4"
        >
          <div className="w-full max-w-unlock rounded-lg border border-border bg-card p-6">
            <h2 id="archive-dialog-title" className="text-base font-medium text-foreground">
              Archive {archiveConfirmAccount.name}?
            </h2>
            <p className="mt-2 text-sm text-secondary-foreground">
              It will be hidden from your account list and can&apos;t be chosen for new labels. Its past transactions stay. You can turn this off later.
            </p>
            <div className="mt-5 flex justify-end gap-2">
              <Button
                type="button"
                variant="outline"
                disabled={archiveMutation.isPending}
                onClick={() => setArchiveConfirmAccount(null)}
              >
                Cancel
              </Button>
              <Button
                type="button"
                variant="destructive"
                disabled={archiveMutation.isPending}
                onClick={() =>
                  archiveMutation.mutate({ id: archiveConfirmAccount.id, archived: true })
                }
              >
                {archiveMutation.isPending ? "Archiving..." : "Archive"}
              </Button>
            </div>
          </div>
        </div>
      ) : null}
    </div>
  );
}
