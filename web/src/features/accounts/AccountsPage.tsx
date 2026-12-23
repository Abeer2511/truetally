import { useMemo, useState } from "react";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { AlertCircle, CheckCircle2, MoreHorizontal, Plus } from "lucide-react";
import { Link, useNavigate } from "react-router";
import {
  ApiError,
  createAccount,
  deleteAccount,
  fetchAccounts,
  updateAccount,
  type Account,
  type AccountInput,
  type AccountPatch,
} from "@/api/client";
import { useLedgerFilters } from "@/app/LedgerFilterContext";
import { isDepositKind, isMoneyLentKind } from "@/lib/accountPickers";
import { formatDateOnly, shiftIsoDate } from "@/lib/dates";
import { toDisplayErrorMessage } from "@/lib/errors";
import {
  absMoneyString,
  formatInr,
  formatMoney,
  isNegativeMoney,
  negateMoneyString,
  normalizeMoneyInput,
  parsePaise,
  sumMoneyStrings,
} from "@/lib/money";
import { cn } from "@/lib/utils";
import { Button } from "@/ui/button";
import { StatusBadge } from "@/ui/status-badge";
import { PortfolioSections } from "./PortfolioSections";

type CreatableAccountKind = Exclude<Account["kind"], "clearing">;
type AccountInstitution = Account["institution"];

const ACCOUNT_KIND_DISPLAY: Record<string, string> = {
  savings: "Savings",
  credit_card: "Credit card",
  cash: "Cash",
  fd: "Fixed deposit",
  rd: "Recurring deposit",
  loan: "Loan",
  epf: "EPF",
  ppf: "PPF",
  investment: "Investment",
  us_broker: "US broker",
  money_lent: "Personal loan",
  clearing: "Clearing",
};

const INSTITUTION_DISPLAY: Record<string, string> = {
  sbi: "SBI",
  axis: "Axis",
  icici: "ICICI",
  cdsl: "CDSL",
  indmoney: "INDmoney",
  self: "Self",
  employer: "Employer",
  government: "Government",
};

function requiresMaskedIdentifier(kind: CreatableAccountKind): boolean {
  return (
    kind === "savings"
    || kind === "credit_card"
    || kind === "fd"
    || kind === "rd"
    || kind === "loan"
  );
}

function validateMaskedIdentifierInput(
  raw: string,
  required: boolean,
): { value: string; error: string | null } {
  const trimmed = raw.trim();
  if (required && !trimmed) {
    return {
      value: trimmed,
      error: "Last 4 digits are required for savings, credit card, FD, RD, and loan accounts.",
    };
  }
  if (trimmed && !/^\d{4}$/.test(trimmed)) {
    return {
      value: trimmed,
      error: required
        ? "Last 4 digits must be exactly 4 digits."
        : "Last 4 digits must be exactly 4 digits (or leave blank).",
    };
  }
  return { value: trimmed, error: null };
}

const RATE_PERCENT_PATTERN = /^\d{1,3}(?:\.\d{1,4})?$/;

function parseRateInput(raw: string): { value: string | null; valid: boolean } {
  const trimmed = raw.trim();
  if (!trimmed) {
    return { value: null, valid: true };
  }

  if (!RATE_PERCENT_PATTERN.test(trimmed)) {
    return { value: null, valid: false };
  }

  const parsed = Number(trimmed);
  if (!Number.isFinite(parsed) || parsed < 0 || parsed > 100) {
    return { value: null, valid: false };
  }

  return { value: trimmed, valid: true };
}

function getCardOwedFormDefaults(openingBalance: string): {
  owedAmount: string;
  isOverpaid: boolean;
} {
  const paise = parsePaise(openingBalance);
  if (paise > 0n) {
    return {
      owedAmount: absMoneyString(openingBalance),
      isOverpaid: true,
    };
  }
  return {
    owedAmount: absMoneyString(openingBalance),
    isOverpaid: false,
  };
}

function resolveCardOpeningBalance(rawAmount: string, isOverpaid: boolean): string | null {
  const positive = normalizeMoneyInput(rawAmount, { allowNegative: false });
  if (!positive) {
    return null;
  }
  if (parsePaise(positive) === 0n) {
    return "0.00";
  }
  return isOverpaid ? positive : negateMoneyString(positive);
}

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

export function AccountsPage() {
  const queryClient = useQueryClient();
  const navigate = useNavigate();
  const { openAccountInLedger } = useLedgerFilters();

  const [showAddForm, setShowAddForm] = useState(false);
  const [newName, setNewName] = useState("");
  const [newLoanGroup, setNewLoanGroup] = useState("");
  const [newKind, setNewKind] = useState<CreatableAccountKind>("savings");
  const [newInstitution, setNewInstitution] = useState<AccountInstitution>("sbi");
  const [newMasked, setNewMasked] = useState("");
  const [newOpeningDate, setNewOpeningDate] = useState("2026-04-01");
  const [newFirstStatementStart, setNewFirstStatementStart] = useState("2026-04-01");
  const [newMaturityDate, setNewMaturityDate] = useState("");
  const [newOpeningBalance, setNewOpeningBalance] = useState("0.00");
  const [newCardOwed, setNewCardOwed] = useState("0.00");
  const [newCardOverpaid, setNewCardOverpaid] = useState(false);
  const [newDueDay, setNewDueDay] = useState("");
  const [newAnnualRatePercent, setNewAnnualRatePercent] = useState("");
  const [newPrincipalOrInstalment, setNewPrincipalOrInstalment] = useState("");
  const [newMaturityAmount, setNewMaturityAmount] = useState("");

  const [editingAccount, setEditingAccount] = useState<Account | null>(null);
  const [editKind, setEditKind] = useState<CreatableAccountKind>("savings");
  const [editInstitution, setEditInstitution] = useState<AccountInstitution>("sbi");
  const [editCurrency, setEditCurrency] = useState("INR");
  const [editName, setEditName] = useState("");
  const [editLoanGroup, setEditLoanGroup] = useState("");
  const [editMasked, setEditMasked] = useState("");
  const [editOpeningDate, setEditOpeningDate] = useState("");
  const [editFirstStatementStart, setEditFirstStatementStart] = useState("");
  const [editOpeningBalance, setEditOpeningBalance] = useState("");
  const [editCardOwed, setEditCardOwed] = useState("0.00");
  const [editCardOverpaid, setEditCardOverpaid] = useState(false);
  const [editMaturityDate, setEditMaturityDate] = useState("");
  const [editDueDay, setEditDueDay] = useState("");
  const [editAnnualRatePercent, setEditAnnualRatePercent] = useState("");
  const [editPrincipalOrInstalment, setEditPrincipalOrInstalment] = useState("");
  const [editMaturityAmount, setEditMaturityAmount] = useState("");

  const [showArchived, setShowArchived] = useState(false);
  const [openMenuAccountId, setOpenMenuAccountId] = useState<number | null>(null);
  const [archiveConfirmAccount, setArchiveConfirmAccount] = useState<Account | null>(null);
  const [deleteConfirmAccount, setDeleteConfirmAccount] = useState<Account | null>(null);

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

  const nonDepositAccounts = useMemo(
    () => accounts.filter((a) => !isDepositKind(a.kind) && !isMoneyLentKind(a.kind)),
    [accounts],
  );

  const depositAccounts = useMemo(
    () => accounts.filter((a) => isDepositKind(a.kind)),
    [accounts],
  );

  const loanPartyAccounts = useMemo(
    () => accounts.filter((a) => isMoneyLentKind(a.kind)),
    [accounts],
  );

  const activeLoanParties = useMemo(
    () => loanPartyAccounts.filter((a) => !a.archived),
    [loanPartyAccounts],
  );

  const totalLoanBalance = useMemo(
    () => sumMoneyStrings(activeLoanParties.map((a) => a.balance)),
    [activeLoanParties],
  );

  function resetAddFormFields() {
    setNewName("");
    setNewLoanGroup("");
    setNewMasked("");
    setNewMaturityDate("");
    setNewOpeningBalance("0.00");
    setNewCardOwed("0.00");
    setNewCardOverpaid(false);
    setNewFirstStatementStart("2026-04-01");
    setNewDueDay("");
    setNewAnnualRatePercent("");
    setNewPrincipalOrInstalment("");
    setNewMaturityAmount("");
  }

  function startEditAccount(account: Account) {
    setOpenMenuAccountId(null);
    setShowAddForm(false);
    setEditingAccount(account);
    setEditKind(account.kind as CreatableAccountKind);
    setEditInstitution(account.institution);
    setEditCurrency(account.currency);
    setEditName(account.name);
    setEditLoanGroup(account.loanGroup ?? "");
    setEditMasked(account.maskedIdentifier ?? "");
    setEditOpeningDate(account.openingDate);
    setEditFirstStatementStart(shiftIsoDate(account.openingDate, 1) ?? account.openingDate);
    setEditOpeningBalance(account.openingBalance);
    const cardDefaults = getCardOwedFormDefaults(account.openingBalance);
    setEditCardOwed(cardDefaults.owedAmount);
    setEditCardOverpaid(cardDefaults.isOverpaid);
    setEditMaturityDate(account.maturityDate ?? "");
    setEditDueDay(account.statementDueDay !== null ? String(account.statementDueDay) : "");
    setEditAnnualRatePercent(account.annualRatePercent ?? "");
    setEditPrincipalOrInstalment(account.principalOrInstalment ?? "");
    setEditMaturityAmount(account.maturityAmount ?? "");
    setActionError(null);
  }

  function startRolloverDeposit(account: Account) {
    if (!isDepositKind(account.kind)) {
      return;
    }

    setOpenMenuAccountId(null);
    setEditingAccount(null);
    setActionError(null);
    setFeedback(null);
    setNewKind(account.kind as CreatableAccountKind);
    setNewInstitution(account.institution);
    setNewName(`${account.name} (renewed)`);
    setNewMasked("");
    setNewOpeningDate(account.maturityDate ?? new Date().toISOString().slice(0, 10));
    setNewMaturityDate("");
    setNewOpeningBalance("0.00");
    setNewAnnualRatePercent(account.annualRatePercent ?? "");
    setNewPrincipalOrInstalment(
      account.kind === "fd"
        ? (account.maturityAmount ?? account.principalOrInstalment ?? "")
        : (account.principalOrInstalment ?? ""),
    );
    setNewMaturityAmount("");
    setShowAddForm(true);
  }

  const createMutation = useMutation({
    mutationFn: createAccount,
    onMutate: () => {
      setActionError(null);
      setFeedback(null);
    },
    onSuccess: (created) => {
      setShowAddForm(false);
      resetAddFormFields();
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
      setDeleteConfirmAccount(null);
      setEditingAccount((prev) => (prev?.id === id ? null : prev));
      setFeedback(`Deleted account "${name}".`);
      void queryClient.invalidateQueries({ queryKey: ["accounts"] });
      void queryClient.invalidateQueries({ queryKey: ["import-preview"] });
    },
    onError: (err) => {
      setDeleteConfirmAccount(null);
      setActionError(toDisplayErrorMessage(err, "Could not delete account."));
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

    let resolvedOpeningDate = newOpeningDate;
    let normalizedBalance: string | null;
    if (newKind === "credit_card") {
      const dayBefore = shiftIsoDate(newFirstStatementStart, -1);
      if (!dayBefore) {
        setActionError("First statement start date is required for credit cards.");
        return;
      }
      resolvedOpeningDate = dayBefore;
      normalizedBalance = resolveCardOpeningBalance(newCardOwed, newCardOverpaid);
      if (!normalizedBalance) {
        setActionError("Amount owed must be a non-negative amount (e.g. 0.00 or 22592.51).");
        return;
      }
    } else {
      normalizedBalance = normalizeMoneyInput(newOpeningBalance);
      if (!normalizedBalance) {
        setActionError("Opening balance must be a valid amount (e.g. 0.00 or 22592.51).");
        return;
      }
    }

    const maskedCheck = validateMaskedIdentifierInput(newMasked, requiresMaskedIdentifier(newKind));
    if (maskedCheck.error) {
      setActionError(maskedCheck.error);
      return;
    }
    const trimmedMasked = maskedCheck.value;

    let dueDayNum: number | undefined;
    if (newKind === "credit_card" && newDueDay.trim()) {
      const parsed = Number(newDueDay.trim());
      if (!Number.isInteger(parsed) || parsed < 1 || parsed > 31) {
        setActionError("Statement due day must be between 1 and 31.");
        return;
      }
      dueDayNum = parsed;
    }

    let parsedRate: string | null = null;
    let parsedPrincipalOrInstalment: string | null = null;
    let parsedMaturityAmount: string | null = null;

    if (isDepositKind(newKind)) {
      if (!newMaturityDate) {
        setActionError("Maturity date is required for FD and RD accounts.");
        return;
      }
      if (newMaturityDate <= resolvedOpeningDate) {
        setActionError("Maturity date must be after the opening date.");
        return;
      }

      const rateCheck = parseRateInput(newAnnualRatePercent);
      if (!rateCheck.valid) {
        setActionError("Annual interest rate must be between 0 and 100 (up to 4 decimal places).");
        return;
      }
      parsedRate = rateCheck.value;

      if (newPrincipalOrInstalment.trim()) {
        const poi = normalizeMoneyInput(newPrincipalOrInstalment, { allowNegative: false });
        if (!poi || parsePaise(poi) <= 0n) {
          setActionError("Principal or monthly instalment must be greater than 0.00.");
          return;
        }
        parsedPrincipalOrInstalment = poi;
      }

      if (newMaturityAmount.trim()) {
        const matAmt = normalizeMoneyInput(newMaturityAmount, { allowNegative: false });
        if (!matAmt || parsePaise(matAmt) <= 0n) {
          setActionError("Maturity amount must be greater than 0.00.");
          return;
        }
        parsedMaturityAmount = matAmt;
      }
    }

    const payload: AccountInput = {
      kind: newKind,
      name: trimmedName,
      ...(isMoneyLentKind(newKind) && newLoanGroup.trim() ? { loanGroup: newLoanGroup.trim() } : {}),
      institution: newInstitution,
      currency: newKind === "us_broker" ? "USD" : "INR",
      openingDate: resolvedOpeningDate,
      openingBalance: normalizedBalance,
      ...(isDepositKind(newKind)
        ? {
            maturityDate: newMaturityDate,
            ...(parsedRate !== null ? { annualRatePercent: parsedRate } : {}),
            ...(parsedPrincipalOrInstalment !== null
              ? { principalOrInstalment: parsedPrincipalOrInstalment }
              : {}),
            ...(parsedMaturityAmount !== null ? { maturityAmount: parsedMaturityAmount } : {}),
          }
        : {}),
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

    const canEditSetup = editingAccount.canDelete ?? false;
    let resolvedOpeningDate = editOpeningDate;
    let normalizedBalance: string | null;
    if (editKind === "credit_card") {
      const dayBefore = shiftIsoDate(editFirstStatementStart, -1);
      if (!dayBefore) {
        setActionError("First statement start date is required for credit cards.");
        return;
      }
      resolvedOpeningDate = dayBefore;
      normalizedBalance = resolveCardOpeningBalance(editCardOwed, editCardOverpaid);
      if (!normalizedBalance) {
        setActionError("Amount owed must be a non-negative amount (e.g. 0.00 or 22592.51).");
        return;
      }
    } else {
      if (!resolvedOpeningDate) {
        setActionError("Opening date is required.");
        return;
      }
      normalizedBalance = normalizeMoneyInput(editOpeningBalance);
      if (!normalizedBalance) {
        setActionError("Opening balance must be a valid amount (e.g. 0.00 or 22592.51).");
        return;
      }
    }

    const maskedMustBePresent =
      requiresMaskedIdentifier(editKind)
      && (Boolean(editingAccount.maskedIdentifier) || editKind !== editingAccount.kind);
    const maskedCheck = validateMaskedIdentifierInput(editMasked, maskedMustBePresent);
    if (maskedCheck.error) {
      setActionError(maskedCheck.error);
      return;
    }
    const trimmedMasked = maskedCheck.value;

    let dueDayVal: number | null | undefined;
    if (editKind === "credit_card") {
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

    let depositPatch: Partial<AccountPatch> = {};
    if (isDepositKind(editKind)) {
      if (!editMaturityDate) {
        setActionError("Maturity date cannot be cleared.");
        return;
      }
      if (editMaturityDate <= resolvedOpeningDate) {
        setActionError("Maturity date must be after the opening date.");
        return;
      }

      const rateCheck = parseRateInput(editAnnualRatePercent);
      if (!rateCheck.valid) {
        setActionError("Annual interest rate must be between 0 and 100 (up to 4 decimal places).");
        return;
      }

      let poiVal: string | null = null;
      if (editPrincipalOrInstalment.trim()) {
        const poi = normalizeMoneyInput(editPrincipalOrInstalment, { allowNegative: false });
        if (!poi || parsePaise(poi) <= 0n) {
          setActionError("Principal or monthly instalment must be greater than 0.00.");
          return;
        }
        poiVal = poi;
      }

      let matAmtVal: string | null = null;
      if (editMaturityAmount.trim()) {
        const matAmt = normalizeMoneyInput(editMaturityAmount, { allowNegative: false });
        if (!matAmt || parsePaise(matAmt) <= 0n) {
          setActionError("Maturity amount must be greater than 0.00.");
          return;
        }
        matAmtVal = matAmt;
      }

      depositPatch = {
        maturityDate: editMaturityDate,
        annualRatePercent: rateCheck.value,
        principalOrInstalment: poiVal,
        maturityAmount: matAmtVal,
      };
    }

    const maskedPatch =
      trimmedMasked.length > 0
        ? { maskedIdentifier: trimmedMasked }
        : editingAccount.maskedIdentifier
          ? { maskedIdentifier: "" }
          : {};

    const setupPatch: Partial<AccountPatch> = canEditSetup
      ? {
          ...(editKind !== editingAccount.kind ? { kind: editKind } : {}),
          ...(editInstitution !== editingAccount.institution
            ? { institution: editInstitution }
            : {}),
          ...(editCurrency !== editingAccount.currency ? { currency: editCurrency } : {}),
        }
      : {};

    const patch: AccountPatch = {
      name: trimmedName,
      ...(isMoneyLentKind(editKind) ? { loanGroup: editLoanGroup.trim() || null } : {}),
      openingDate: resolvedOpeningDate,
      openingBalance: normalizedBalance,
      ...setupPatch,
      ...maskedPatch,
      ...depositPatch,
      ...(editKind === "credit_card" ? { statementDueDay: dueDayVal } : {}),
    };

    updateMutation.mutate({ id: editingAccount.id, patch });
  }

  const cardComputedOpeningDate =
    newKind === "credit_card" ? shiftIsoDate(newFirstStatementStart, -1) : null;
  const cardComputedOpeningBalance =
    newKind === "credit_card" ? resolveCardOpeningBalance(newCardOwed, newCardOverpaid) : null;
  const editCardComputedOpeningDate =
    editKind === "credit_card" ? shiftIsoDate(editFirstStatementStart, -1) : null;
  const editCardComputedOpeningBalance =
    editKind === "credit_card" ? resolveCardOpeningBalance(editCardOwed, editCardOverpaid) : null;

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
                    if (kind === "cash" || kind === "money_lent") {
                      setNewInstitution("self");
                    }
                    if (!isMoneyLentKind(kind)) {
                      setNewLoanGroup("");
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
                  {requiresMaskedIdentifier(newKind) ? "Last 4 digits" : "Last 4 digits (optional)"}
                </label>
                <input
                  id="acc-masked"
                  type="text"
                  maxLength={4}
                  required={requiresMaskedIdentifier(newKind)}
                  placeholder="e.g. 5951"
                  value={newMasked}
                  onChange={(event) => setNewMasked(event.target.value)}
                  className="h-nav-row rounded-md border border-input bg-card px-3 text-sm text-foreground tabular-nums"
                />
              </div>

              {newKind === "credit_card" ? (
                <>
                  <div className="flex flex-col gap-1">
                    <label htmlFor="acc-first-statement-date" className="text-xs font-medium text-secondary-foreground">
                      First statement starts on
                    </label>
                    <input
                      id="acc-first-statement-date"
                      type="date"
                      value={newFirstStatementStart}
                      onChange={(event) => setNewFirstStatementStart(event.target.value)}
                      className="h-nav-row rounded-md border border-input bg-card px-3 text-sm text-foreground"
                    />
                    {cardComputedOpeningDate ? (
                      <p className="text-xs text-muted-foreground tabular-nums">
                        Opening date stored: {formatDateOnly(cardComputedOpeningDate)}
                      </p>
                    ) : null}
                  </div>

                  <div className="flex flex-col gap-1">
                    <label htmlFor="acc-card-owed" className="text-xs font-medium text-secondary-foreground">
                      {newCardOverpaid ? "Credit balance (₹)" : "You owe (₹)"}
                    </label>
                    <input
                      id="acc-card-owed"
                      type="text"
                      inputMode="decimal"
                      value={newCardOwed}
                      onChange={(event) => setNewCardOwed(event.target.value)}
                      className="h-nav-row rounded-md border border-input bg-card px-3 text-sm text-foreground tabular-nums"
                    />
                    <label className="mt-1 inline-flex cursor-pointer items-center gap-1.5 text-xs text-secondary-foreground">
                      <input
                        id="acc-card-overpaid"
                        type="checkbox"
                        checked={newCardOverpaid}
                        onChange={(event) => setNewCardOverpaid(event.target.checked)}
                        className="h-3.5 w-3.5 rounded border border-input"
                      />
                      <span>Overpaid / credit balance instead</span>
                    </label>
                    {cardComputedOpeningBalance ? (
                      <p className="text-xs text-muted-foreground tabular-nums">
                        Stored opening balance: {formatMoney(cardComputedOpeningBalance)}
                      </p>
                    ) : null}
                  </div>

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
                </>
              ) : (
                <>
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
                    {isMoneyLentKind(newKind) ? (
              <div className="grid grid-cols-1 gap-3 border-t border-border pt-3 sm:grid-cols-2">
                <div className="flex flex-col gap-1">
                  <label htmlFor="acc-loan-group" className="text-xs font-medium text-secondary-foreground">
                    Loan group (optional)
                  </label>
                  <input
                    id="acc-loan-group"
                    type="text"
                    maxLength={60}
                    placeholder="e.g. Friend loan or Family loan"
                    value={newLoanGroup}
                    onChange={(event) => setNewLoanGroup(event.target.value)}
                    className="h-nav-row rounded-md border border-input bg-card px-3 text-sm text-foreground"
                  />
                </div>
                <p className="self-end pb-1 text-xs text-muted-foreground">
                  Tip: you can manage grouped loan people and view each person&apos;s ledger on{" "}
                  <Link to="/loans" className="font-medium text-primary underline">
                    Loan parties
                  </Link>
                  .
                </p>
              </div>
            ) : null}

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
                      Opening balance ({newKind === "loan" ? "negative if owed" : "INR"})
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
                </>
              )}
            </div>

            {isMoneyLentKind(newKind) ? (
              <div className="grid grid-cols-1 gap-3 border-t border-border pt-3 sm:grid-cols-2">
                <div className="flex flex-col gap-1">
                  <label htmlFor="acc-loan-group" className="text-xs font-medium text-secondary-foreground">
                    Loan group (optional)
                  </label>
                  <input
                    id="acc-loan-group"
                    type="text"
                    maxLength={60}
                    placeholder="e.g. Friend loan or Family loan"
                    value={newLoanGroup}
                    onChange={(event) => setNewLoanGroup(event.target.value)}
                    className="h-nav-row rounded-md border border-input bg-card px-3 text-sm text-foreground"
                  />
                </div>
                <p className="self-end pb-1 text-xs text-muted-foreground">
                  Tip: you can manage grouped loan people and view each person&apos;s ledger on{" "}
                  <Link to="/loans" className="font-medium text-primary underline">
                    Loan parties
                  </Link>
                  .
                </p>
              </div>
            ) : null}

            {isDepositKind(newKind) ? (
              <div className="grid grid-cols-1 gap-3 border-t border-border pt-3 sm:grid-cols-3">
                <div className="flex flex-col gap-1">
                  <label htmlFor="acc-rate" className="text-xs font-medium text-secondary-foreground">
                    Annual interest rate % (optional)
                  </label>
                  <input
                    id="acc-rate"
                    type="text"
                    inputMode="decimal"
                    placeholder="e.g. 7.10"
                    value={newAnnualRatePercent}
                    onChange={(event) => setNewAnnualRatePercent(event.target.value)}
                    className="h-nav-row rounded-md border border-input bg-card px-3 text-sm text-foreground tabular-nums"
                  />
                </div>
                <div className="flex flex-col gap-1">
                  <label htmlFor="acc-principal" className="text-xs font-medium text-secondary-foreground">
                    {newKind === "rd" ? "Monthly instalment (₹, optional)" : "Principal (₹, optional)"}
                  </label>
                  <input
                    id="acc-principal"
                    type="text"
                    inputMode="decimal"
                    placeholder="e.g. 50000.00"
                    value={newPrincipalOrInstalment}
                    onChange={(event) => setNewPrincipalOrInstalment(event.target.value)}
                    className="h-nav-row rounded-md border border-input bg-card px-3 text-sm text-foreground tabular-nums"
                  />
                </div>
                <div className="flex flex-col gap-1">
                  <label htmlFor="acc-maturity-amount" className="text-xs font-medium text-secondary-foreground">
                    Expected maturity amount (₹, optional)
                  </label>
                  <input
                    id="acc-maturity-amount"
                    type="text"
                    inputMode="decimal"
                    placeholder="e.g. 53645.00"
                    value={newMaturityAmount}
                    onChange={(event) => setNewMaturityAmount(event.target.value)}
                    className="h-nav-row rounded-md border border-input bg-card px-3 text-sm text-foreground tabular-nums"
                  />
                </div>
              </div>
            ) : null}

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
          <div className="flex flex-wrap items-center justify-between gap-2">
            <div>
              <h2 className="text-base font-medium text-foreground">
                Edit {editingAccount.name}
              </h2>
              <p className="mt-1 text-xs text-muted-foreground">
                {editingAccount.canDelete
                  ? "No statements or transactions yet — you can fix any opening detail or delete this account."
                  : "Statements or transactions exist — type, bank, and currency are locked, and opening date must stay on or before your first activity."}
              </p>
            </div>
          </div>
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
                <label htmlFor="edit-acc-kind" className="text-xs font-medium text-secondary-foreground">
                  Kind
                </label>
                <select
                  id="edit-acc-kind"
                  value={editKind}
                  disabled={!editingAccount.canDelete}
                  onChange={(event) => {
                    const nextKind = event.target.value as CreatableAccountKind;
                    if (nextKind === "credit_card" && editKind !== "credit_card") {
                      setEditFirstStatementStart(shiftIsoDate(editOpeningDate, 1) ?? editOpeningDate);
                      setEditCardOwed(normalizeMoneyInput(editOpeningBalance, { allowNegative: false }) ?? absMoneyString(editOpeningBalance));
                      setEditCardOverpaid(false);
                    } else if (nextKind !== "credit_card" && editKind === "credit_card") {
                      setEditOpeningDate(shiftIsoDate(editFirstStatementStart, -1) ?? editOpeningDate);
                    }
                    setEditKind(nextKind);
                    if (nextKind === "cash") {
                      setEditInstitution("self");
                    }
                    setEditCurrency(nextKind === "us_broker" ? "USD" : "INR");
                    if (!isDepositKind(nextKind)) {
                      setEditMaturityDate("");
                    }
                  }}
                  className="h-nav-row rounded-md border border-input bg-card px-3 text-sm text-foreground disabled:opacity-60"
                >
                  {ACCOUNT_KIND_OPTIONS.map((opt) => (
                    <option key={opt.value} value={opt.value}>
                      {opt.label}
                    </option>
                  ))}
                </select>
              </div>

              <div className="flex flex-col gap-1">
                <label htmlFor="edit-acc-institution" className="text-xs font-medium text-secondary-foreground">
                  Institution
                </label>
                <select
                  id="edit-acc-institution"
                  value={editInstitution}
                  disabled={!editingAccount.canDelete}
                  onChange={(event) => setEditInstitution(event.target.value as AccountInstitution)}
                  className="h-nav-row rounded-md border border-input bg-card px-3 text-sm text-foreground disabled:opacity-60"
                >
                  {INSTITUTION_OPTIONS.map((opt) => (
                    <option key={opt.value} value={opt.value}>
                      {opt.label}
                    </option>
                  ))}
                </select>
              </div>

              <div className="flex flex-col gap-1">
                <label htmlFor="edit-acc-currency" className="text-xs font-medium text-secondary-foreground">
                  Currency
                </label>
                <select
                  id="edit-acc-currency"
                  value={editCurrency}
                  disabled={!editingAccount.canDelete}
                  onChange={(event) => setEditCurrency(event.target.value)}
                  className="h-nav-row rounded-md border border-input bg-card px-3 text-sm text-foreground disabled:opacity-60"
                >
                  <option value="INR">INR</option>
                  <option value="USD">USD</option>
                  {editCurrency !== "INR" && editCurrency !== "USD" ? (
                    <option value={editCurrency}>{editCurrency}</option>
                  ) : null}
                </select>
              </div>
            </div>

            <div className="grid grid-cols-1 gap-3 sm:grid-cols-4">
              <div className="flex flex-col gap-1">
                <label htmlFor="edit-acc-masked" className="text-xs font-medium text-secondary-foreground">
                  {requiresMaskedIdentifier(editKind) ? "Last 4 digits" : "Last 4 digits (optional)"}
                </label>
                <input
                  id="edit-acc-masked"
                  type="text"
                  maxLength={4}
                  required={
                    requiresMaskedIdentifier(editKind)
                    && (Boolean(editingAccount.maskedIdentifier) || editKind !== editingAccount.kind)
                  }
                  value={editMasked}
                  onChange={(event) => setEditMasked(event.target.value)}
                  className="h-nav-row rounded-md border border-input bg-card px-3 text-sm text-foreground tabular-nums"
                />
              </div>

              {editKind === "credit_card" ? (
                <>
                  <div className="flex flex-col gap-1">
                    <label htmlFor="edit-acc-first-statement-date" className="text-xs font-medium text-secondary-foreground">
                      First statement starts on
                    </label>
                    <input
                      id="edit-acc-first-statement-date"
                      type="date"
                      value={editFirstStatementStart}
                      onChange={(event) => setEditFirstStatementStart(event.target.value)}
                      className="h-nav-row rounded-md border border-input bg-card px-3 text-sm text-foreground"
                    />
                    {editCardComputedOpeningDate ? (
                      <p className="text-xs text-muted-foreground tabular-nums">
                        Opening date stored: {formatDateOnly(editCardComputedOpeningDate)}
                      </p>
                    ) : null}
                  </div>

                  <div className="flex flex-col gap-1">
                    <label htmlFor="edit-acc-card-owed" className="text-xs font-medium text-secondary-foreground">
                      {editCardOverpaid ? "Opening credit balance (₹)" : "Amount owed before first statement (₹)"}
                    </label>
                    <input
                      id="edit-acc-card-owed"
                      type="text"
                      inputMode="decimal"
                      value={editCardOwed}
                      onChange={(event) => setEditCardOwed(event.target.value)}
                      className="h-nav-row rounded-md border border-input bg-card px-3 text-sm text-foreground tabular-nums"
                    />
                    <label className="mt-1 inline-flex cursor-pointer items-center gap-1.5 text-xs text-secondary-foreground">
                      <input
                        type="checkbox"
                        checked={editCardOverpaid}
                        onChange={(event) => setEditCardOverpaid(event.target.checked)}
                        className="h-3.5 w-3.5 rounded border border-input"
                      />
                      <span>Overpaid / credit balance instead</span>
                    </label>
                    {editCardComputedOpeningBalance ? (
                      <p className="text-xs text-muted-foreground tabular-nums">
                        Stored opening balance: {formatMoney(editCardComputedOpeningBalance)}
                      </p>
                    ) : null}
                  </div>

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
                </>
              ) : (
                <>
                  <div className="flex flex-col gap-1">
                    <label htmlFor="edit-acc-opening-date" className="text-xs font-medium text-secondary-foreground">
                      Opening date
                    </label>
                    <input
                      id="edit-acc-opening-date"
                      type="date"
                      value={editOpeningDate}
                      onChange={(event) => setEditOpeningDate(event.target.value)}
                      className="h-nav-row rounded-md border border-input bg-card px-3 text-sm text-foreground"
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

                  {isMoneyLentKind(editKind) ? (
              <div className="grid grid-cols-1 gap-3 border-t border-border pt-3 sm:grid-cols-2">
                <div className="flex flex-col gap-1">
                  <label htmlFor="edit-acc-loan-group" className="text-xs font-medium text-secondary-foreground">
                    Loan group (optional)
                  </label>
                  <input
                    id="edit-acc-loan-group"
                    type="text"
                    maxLength={60}
                    placeholder="e.g. Friend loan or Family loan"
                    value={editLoanGroup}
                    onChange={(event) => setEditLoanGroup(event.target.value)}
                    className="h-nav-row rounded-md border border-input bg-card px-3 text-sm text-foreground"
                  />
                </div>
              </div>
            ) : null}

            {isDepositKind(editKind) ? (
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
                </>
              )}
            </div>

            {isMoneyLentKind(editKind) ? (
              <div className="grid grid-cols-1 gap-3 border-t border-border pt-3 sm:grid-cols-2">
                <div className="flex flex-col gap-1">
                  <label htmlFor="edit-acc-loan-group" className="text-xs font-medium text-secondary-foreground">
                    Loan group (optional)
                  </label>
                  <input
                    id="edit-acc-loan-group"
                    type="text"
                    maxLength={60}
                    placeholder="e.g. Friend loan or Family loan"
                    value={editLoanGroup}
                    onChange={(event) => setEditLoanGroup(event.target.value)}
                    className="h-nav-row rounded-md border border-input bg-card px-3 text-sm text-foreground"
                  />
                </div>
              </div>
            ) : null}

            {isDepositKind(editKind) ? (
              <div className="grid grid-cols-1 gap-3 border-t border-border pt-3 sm:grid-cols-3">
                <div className="flex flex-col gap-1">
                  <label htmlFor="edit-acc-rate" className="text-xs font-medium text-secondary-foreground">
                    Annual interest rate % (optional)
                  </label>
                  <input
                    id="edit-acc-rate"
                    type="text"
                    inputMode="decimal"
                    value={editAnnualRatePercent}
                    onChange={(event) => setEditAnnualRatePercent(event.target.value)}
                    className="h-nav-row rounded-md border border-input bg-card px-3 text-sm text-foreground tabular-nums"
                  />
                </div>
                <div className="flex flex-col gap-1">
                  <label htmlFor="edit-acc-principal" className="text-xs font-medium text-secondary-foreground">
                    {editKind === "rd" ? "Monthly instalment (₹, optional)" : "Principal (₹, optional)"}
                  </label>
                  <input
                    id="edit-acc-principal"
                    type="text"
                    inputMode="decimal"
                    value={editPrincipalOrInstalment}
                    onChange={(event) => setEditPrincipalOrInstalment(event.target.value)}
                    className="h-nav-row rounded-md border border-input bg-card px-3 text-sm text-foreground tabular-nums"
                  />
                </div>
                <div className="flex flex-col gap-1">
                  <label htmlFor="edit-acc-maturity-amount" className="text-xs font-medium text-secondary-foreground">
                    Expected maturity amount (₹, optional)
                  </label>
                  <input
                    id="edit-acc-maturity-amount"
                    type="text"
                    inputMode="decimal"
                    value={editMaturityAmount}
                    onChange={(event) => setEditMaturityAmount(event.target.value)}
                    className="h-nav-row rounded-md border border-input bg-card px-3 text-sm text-foreground tabular-nums"
                  />
                </div>
              </div>
            ) : null}

            <div className="flex flex-wrap items-center justify-between gap-4 border-t border-border pt-3">
              <div className="flex flex-wrap items-center gap-4">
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

                {editingAccount.canDelete ? (
                  <Button
                    type="button"
                    variant="outline"
                    size="sm"
                    disabled={deleteMutation.isPending}
                    onClick={() => {
                      setActionError(null);
                      setDeleteConfirmAccount(editingAccount);
                    }}
                    className="text-destructive"
                  >
                    Delete account
                  </Button>
                ) : null}
              </div>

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
          <div className="space-y-6">
            {nonDepositAccounts.length > 0 ? (
              <div className="overflow-x-auto">
                <table className="w-full border-collapse text-left text-sm">
                  <thead>
                    <tr className="h-table-row-dense border-b border-border text-xs text-muted-foreground">
                      <th className="pr-4 font-medium">Name</th>
                      <th className="pr-4 font-medium">Kind</th>
                      <th className="pr-4 font-medium">Institution</th>
                      <th className="pr-6 text-right font-medium">Balance</th>
                      <th className="pr-4 font-medium">As of</th>
                      <th className="pr-4 font-medium">Covered to</th>
                      <th className="pr-4 font-medium">Status</th>
                      <th className="text-right font-medium">Actions</th>
                    </tr>
                  </thead>
                  <tbody className="divide-y divide-border">
                    {nonDepositAccounts.map((account) => (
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
                          </div>
                        </td>
                        <td className="pr-4 text-secondary-foreground">
                          {ACCOUNT_KIND_DISPLAY[account.kind] ?? account.kind}
                        </td>
                        <td className="pr-4 text-secondary-foreground">
                          {INSTITUTION_DISPLAY[account.institution.toLowerCase()] ?? account.institution}
                        </td>
                        <td
                          className={cn(
                            "pr-6 text-right font-medium whitespace-nowrap tabular-nums",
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
                        <td className="pr-4">
                          {account.archived ? (
                            <StatusBadge tone="neutral" label="Archived" />
                          ) : (
                            <span className="text-xs text-muted-foreground">Active</span>
                          )}
                        </td>
                        <td className="text-right">
                          <div className="relative inline-flex items-center justify-end gap-1">
                            <Button
                              type="button"
                              variant="ghost"
                              size="sm"
                              onClick={(event) => {
                                event.stopPropagation();
                                startEditAccount(account);
                              }}
                            >
                              Edit
                            </Button>
                            <Button
                              type="button"
                              variant="ghost"
                              size="sm"
                              aria-label={`Actions for ${account.name}`}
                              aria-expanded={openMenuAccountId === account.id}
                              onClick={(event) => {
                                event.stopPropagation();
                                setOpenMenuAccountId((prev) =>
                                  prev === account.id ? null : account.id,
                                );
                              }}
                            >
                              <MoreHorizontal className="h-icon-sm w-icon-sm" aria-hidden="true" />
                            </Button>
                            {openMenuAccountId === account.id ? (
                              <div
                                role="menu"
                                aria-label={`Account menu for ${account.name}`}
                                onClick={(event) => event.stopPropagation()}
                                className="tt-glass-strong absolute right-0 top-full z-20 mt-1 min-w-36 rounded-md border border-border p-1 text-left"
                              >
                                <button
                                  type="button"
                                  role="menuitem"
                                  className="block w-full rounded px-3 py-2 text-left text-xs text-foreground hover:bg-surface-raised"
                                  onClick={() => {
                                    setOpenMenuAccountId(null);
                                    if (account.archived) {
                                      archiveMutation.mutate({ id: account.id, archived: false });
                                    } else {
                                      setActionError(null);
                                      setArchiveConfirmAccount(account);
                                    }
                                  }}
                                >
                                  {account.archived ? "Unarchive" : "Archive"}
                                </button>
                                {account.canDelete ? (
                                  <button
                                    type="button"
                                    role="menuitem"
                                    className="block w-full rounded px-3 py-2 text-left text-xs text-destructive hover:bg-destructive-soft"
                                    onClick={() => {
                                      setOpenMenuAccountId(null);
                                      setActionError(null);
                                      setDeleteConfirmAccount(account);
                                    }}
                                  >
                                    Delete
                                  </button>
                                ) : null}
                              </div>
                            ) : null}
                          </div>
                        </td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
            ) : null}

            {depositAccounts.length > 0 ? (
              <div className="space-y-3 border-t border-border pt-5">
                <div>
                  <h2 className="text-base font-medium text-foreground">Deposits</h2>
                  <p className="text-xs text-muted-foreground">
                    Fixed deposits (FD) and recurring deposits (RD) tracked with maturity dates.
                  </p>
                </div>
                <div className="overflow-x-auto">
                  <table className="w-full border-collapse text-left text-sm">
                    <thead>
                      <tr className="h-table-row-dense border-b border-border text-xs text-muted-foreground">
                        <th className="pr-4 font-medium">Name</th>
                        <th className="pr-4 font-medium">Kind</th>
                        <th className="pr-4 font-medium">Institution</th>
                        <th className="pr-4 font-medium">Terms &amp; maturity</th>
                        <th className="pr-6 text-right font-medium">Balance</th>
                        <th className="pr-4 font-medium">Status</th>
                        <th className="text-right font-medium">Actions</th>
                      </tr>
                    </thead>
                    <tbody className="divide-y divide-border">
                      {depositAccounts.map((account) => (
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
                            </div>
                          </td>
                          <td className="pr-4 text-secondary-foreground">
                            {ACCOUNT_KIND_DISPLAY[account.kind] ?? account.kind}
                          </td>
                          <td className="pr-4 text-secondary-foreground">
                            {INSTITUTION_DISPLAY[account.institution.toLowerCase()] ?? account.institution}
                          </td>
                          <td className="pr-4 text-xs text-secondary-foreground tabular-nums">
                            {account.maturityDate ? (
                              <div>Matures {formatDateOnly(account.maturityDate)}</div>
                            ) : null}
                            {account.annualRatePercent || account.principalOrInstalment || account.maturityAmount ? (
                              <div className="text-muted-foreground">
                                {[
                                  account.annualRatePercent ? `${account.annualRatePercent}% p.a.` : null,
                                  account.principalOrInstalment
                                    ? `${account.kind === "rd" ? "Instalment" : "Principal"} ${formatMoney(account.principalOrInstalment, account.currency)}`
                                    : null,
                                  account.maturityAmount
                                    ? `Maturity ${formatMoney(account.maturityAmount, account.currency)}`
                                    : null,
                                ]
                                  .filter(Boolean)
                                  .join(" · ")}
                              </div>
                            ) : null}
                          </td>
                          <td
                            className={cn(
                              "pr-6 text-right font-medium whitespace-nowrap tabular-nums",
                              isNegativeMoney(account.balance) ? "text-destructive" : "text-foreground",
                            )}
                          >
                            {formatMoney(account.balance, account.currency)}
                          </td>
                          <td className="pr-4">
                            <div className="flex flex-wrap items-center gap-2">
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
                              ) : !account.archived ? (
                                <span className="text-xs text-muted-foreground">Active</span>
                              ) : null}
                              {account.archived ? (
                                <StatusBadge tone="neutral" label="Archived" />
                              ) : null}
                            </div>
                          </td>
                          <td className="text-right">
                            <div className="relative inline-flex items-center justify-end gap-1">
                              <Button
                                type="button"
                                variant="ghost"
                                size="sm"
                                onClick={(event) => {
                                  event.stopPropagation();
                                  startEditAccount(account);
                                }}
                              >
                                Edit
                              </Button>
                              <Button
                                type="button"
                                variant="ghost"
                                size="sm"
                                aria-label={`Actions for ${account.name}`}
                                aria-expanded={openMenuAccountId === account.id}
                                onClick={(event) => {
                                  event.stopPropagation();
                                  setOpenMenuAccountId((prev) =>
                                    prev === account.id ? null : account.id,
                                  );
                                }}
                              >
                                <MoreHorizontal className="h-icon-sm w-icon-sm" aria-hidden="true" />
                              </Button>
                              {openMenuAccountId === account.id ? (
                                <div
                                  role="menu"
                                  aria-label={`Account menu for ${account.name}`}
                                  onClick={(event) => event.stopPropagation()}
                                  className="tt-glass-strong absolute right-0 top-full z-20 mt-1 min-w-36 rounded-md border border-border p-1 text-left"
                                >
                                  {!account.archived ? (
                                    <button
                                      type="button"
                                      role="menuitem"
                                      className="block w-full rounded px-3 py-2 text-left text-xs text-foreground hover:bg-surface-raised"
                                      onClick={() => startRolloverDeposit(account)}
                                    >
                                      Roll over
                                    </button>
                                  ) : null}
                                  <button
                                    type="button"
                                    role="menuitem"
                                    className="block w-full rounded px-3 py-2 text-left text-xs text-foreground hover:bg-surface-raised"
                                    onClick={() => {
                                      setOpenMenuAccountId(null);
                                      if (account.archived) {
                                        archiveMutation.mutate({ id: account.id, archived: false });
                                      } else {
                                        setActionError(null);
                                        setArchiveConfirmAccount(account);
                                      }
                                    }}
                                  >
                                    {account.archived ? "Unarchive" : "Archive"}
                                  </button>
                                  {account.canDelete ? (
                                    <button
                                      type="button"
                                      role="menuitem"
                                      className="block w-full rounded px-3 py-2 text-left text-xs text-destructive hover:bg-destructive-soft"
                                      onClick={() => {
                                        setOpenMenuAccountId(null);
                                        setActionError(null);
                                        setDeleteConfirmAccount(account);
                                      }}
                                    >
                                      Delete
                                    </button>
                                  ) : null}
                                </div>
                              ) : null}
                            </div>
                          </td>
                        </tr>
                      ))}
                    </tbody>
                  </table>
                </div>
              </div>
            ) : null}

            {loanPartyAccounts.length > 0 ? (
              <div className="flex flex-wrap items-center justify-between gap-3 border-t border-border pt-5">
                <div>
                  <h2 className="text-base font-medium text-foreground">Loan parties</h2>
                  <p className="text-xs text-muted-foreground tabular-nums">
                    {activeLoanParties.length} active {activeLoanParties.length === 1 ? "person" : "people"} · Total lent{" "}
                    <span className="font-medium text-foreground">{formatInr(totalLoanBalance)}</span>
                  </p>
                </div>
                <Link
                  to="/loans"
                  className="text-sm font-medium text-primary underline-offset-4 hover:underline"
                >
                  Manage loan parties →
                </Link>
              </div>
            ) : null}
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

      {deleteConfirmAccount ? (
        <div
          role="dialog"
          aria-modal="true"
          aria-labelledby="delete-dialog-title"
          className="fixed inset-0 z-50 flex items-center justify-center bg-backdrop p-4"
        >
          <div className="w-full max-w-unlock rounded-lg border border-border bg-card p-6">
            <h2 id="delete-dialog-title" className="text-base font-medium text-foreground">
              Delete {deleteConfirmAccount.name}?
            </h2>
            <p className="mt-2 text-sm text-secondary-foreground">
              This permanently removes this unused account and any initial opening balance entry recorded for it. This cannot be undone.
            </p>
            <div className="mt-5 flex justify-end gap-2">
              <Button
                type="button"
                variant="outline"
                disabled={deleteMutation.isPending}
                onClick={() => setDeleteConfirmAccount(null)}
              >
                Cancel
              </Button>
              <Button
                type="button"
                variant="destructive"
                disabled={deleteMutation.isPending}
                onClick={() =>
                  deleteMutation.mutate({
                    id: deleteConfirmAccount.id,
                    name: deleteConfirmAccount.name,
                  })
                }
              >
                {deleteMutation.isPending ? "Deleting..." : "Delete account"}
              </Button>
            </div>
          </div>
        </div>
      ) : null}
    </div>
  );
}
