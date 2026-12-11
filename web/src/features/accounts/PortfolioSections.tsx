import { useState } from "react";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { AlertCircle, Plus, Trash2 } from "lucide-react";
import {
  createFixedDeposit,
  createInsurancePolicy,
  createLoan,
  createManualValuation,
  deleteFixedDeposit,
  deleteInsurancePolicy,
  deleteLoan,
  fetchFixedDeposits,
  fetchInsurancePolicies,
  fetchLoans,
  fetchValuations,
  type Account,
  type FixedDeposit,
  type InsurancePolicy,
  type Loan,
} from "@/api/client";
import { formatDateOnly } from "@/lib/dates";
import { toDisplayErrorMessage } from "@/lib/errors";
import { formatMoney, isNegativeMoney, isValidMoneyString } from "@/lib/money";
import { Button } from "@/ui/button";

function normalizeMoney(raw: string): string | null {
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

export function PortfolioSections({ accounts }: { accounts: Account[] }) {
  const queryClient = useQueryClient();
  const [sectionError, setSectionError] = useState<string | null>(null);

  const fdsQuery = useQuery({ queryKey: ["fixed-deposits"], queryFn: fetchFixedDeposits });
  const policiesQuery = useQuery({ queryKey: ["insurance-policies"], queryFn: fetchInsurancePolicies });
  const loansQuery = useQuery({ queryKey: ["loans"], queryFn: fetchLoans });
  const valuationsQuery = useQuery({ queryKey: ["valuations"], queryFn: () => fetchValuations() });

  const accountNameById = new Map(accounts.map((a) => [a.id, a.name]));
  const loanAccounts = accounts.filter((a) => a.kind === "loan" || a.kind === "money_lent");

  // FD state
  const [showFdForm, setShowFdForm] = useState(false);
  const [fdAccountId, setFdAccountId] = useState<string>("");
  const [fdKind, setFdKind] = useState<FixedDeposit["kind"]>("fd");
  const [fdPrincipal, setFdPrincipal] = useState("");
  const [fdRate, setFdRate] = useState("7.00");
  const [fdCompounding, setFdCompounding] = useState<FixedDeposit["compounding"]>("quarterly");
  const [fdStart, setFdStart] = useState("2026-04-01");
  const [fdMaturity, setFdMaturity] = useState("2027-04-01");
  const [fdMaturityAmount, setFdMaturityAmount] = useState("");

  // Insurance state
  const [showPolicyForm, setShowPolicyForm] = useState(false);
  const [polName, setPolName] = useState("");
  const [polInsurer, setPolInsurer] = useState("");
  const [polKind, setPolKind] = useState<InsurancePolicy["kind"]>("term");
  const [polSumAssured, setPolSumAssured] = useState("");
  const [polPremium, setPolPremium] = useState("");
  const [polFreq, setPolFreq] = useState<InsurancePolicy["frequency"]>("yearly");
  const [polRenewal, setPolRenewal] = useState("");

  // Loan state
  const [showLoanForm, setShowLoanForm] = useState(false);
  const [loanAcctId, setLoanAcctId] = useState<string>("");
  const [loanPrincipal, setLoanPrincipal] = useState("");
  const [loanRate, setLoanRate] = useState("8.50");
  const [loanStart, setLoanStart] = useState("2026-04-01");
  const [loanEmi, setLoanEmi] = useState("");
  const [loanTenure, setLoanTenure] = useState("");
  const [loanPurpose, setLoanPurpose] = useState("");

  // Manual valuation state
  const [showValForm, setShowValForm] = useState(false);
  const [valAcctId, setValAcctId] = useState<string>("");
  const [valAsOf, setValAsOf] = useState("2026-12-01");
  const [valAmount, setValAmount] = useState("");
  const [valCost, setValCost] = useState("");
  const [valInstrument, setValInstrument] = useState("");

  const addFdMutation = useMutation({
    mutationFn: createFixedDeposit,
    onSuccess: () => {
      setSectionError(null);
      setShowFdForm(false);
      setFdPrincipal("");
      setFdMaturityAmount("");
      void queryClient.invalidateQueries({ queryKey: ["fixed-deposits"] });
    },
    onError: (err) => setSectionError(toDisplayErrorMessage(err, "Could not save deposit.")),
  });

  const delFdMutation = useMutation({
    mutationFn: deleteFixedDeposit,
    onSuccess: () => void queryClient.invalidateQueries({ queryKey: ["fixed-deposits"] }),
    onError: (err) => setSectionError(toDisplayErrorMessage(err, "Could not remove deposit.")),
  });

  const addPolicyMutation = useMutation({
    mutationFn: createInsurancePolicy,
    onSuccess: () => {
      setSectionError(null);
      setShowPolicyForm(false);
      setPolName("");
      setPolInsurer("");
      setPolSumAssured("");
      setPolPremium("");
      setPolRenewal("");
      void queryClient.invalidateQueries({ queryKey: ["insurance-policies"] });
    },
    onError: (err) => setSectionError(toDisplayErrorMessage(err, "Could not save insurance policy.")),
  });

  const delPolicyMutation = useMutation({
    mutationFn: deleteInsurancePolicy,
    onSuccess: () => void queryClient.invalidateQueries({ queryKey: ["insurance-policies"] }),
    onError: (err) => setSectionError(toDisplayErrorMessage(err, "Could not remove insurance policy.")),
  });

  const addLoanMutation = useMutation({
    mutationFn: createLoan,
    onSuccess: () => {
      setSectionError(null);
      setShowLoanForm(false);
      setLoanPrincipal("");
      setLoanEmi("");
      setLoanTenure("");
      setLoanPurpose("");
      void queryClient.invalidateQueries({ queryKey: ["loans"] });
    },
    onError: (err) => setSectionError(toDisplayErrorMessage(err, "Could not save loan record.")),
  });

  const delLoanMutation = useMutation({
    mutationFn: deleteLoan,
    onSuccess: () => void queryClient.invalidateQueries({ queryKey: ["loans"] }),
    onError: (err) => setSectionError(toDisplayErrorMessage(err, "Could not remove loan record.")),
  });

  const addValMutation = useMutation({
    mutationFn: createManualValuation,
    onSuccess: () => {
      setSectionError(null);
      setShowValForm(false);
      setValAmount("");
      setValCost("");
      setValInstrument("");
      void queryClient.invalidateQueries({ queryKey: ["valuations"] });
    },
    onError: (err) => setSectionError(toDisplayErrorMessage(err, "Could not save valuation snapshot.")),
  });

  return (
    <div className="flex flex-col gap-6">
      {sectionError ? (
        <div
          role="alert"
          className="flex items-start gap-2 rounded-lg border border-destructive bg-destructive-soft p-3 text-sm text-destructive"
        >
          <AlertCircle className="mt-0.5 h-icon-sm w-icon-sm shrink-0" aria-hidden="true" />
          <p>{sectionError}</p>
        </div>
      ) : null}

      {/* Fixed & recurring deposits */}
      <section className="rounded-lg border border-border bg-card p-5">
        <div className="flex items-center justify-between gap-3">
          <h2 className="text-base font-medium text-foreground">Fixed &amp; recurring deposits</h2>
          <Button type="button" variant="outline" size="sm" onClick={() => setShowFdForm((v) => !v)}>
            <Plus className="h-icon-sm w-icon-sm" aria-hidden="true" />
            Add FD / RD
          </Button>
        </div>

        {showFdForm ? (
          <form
            className="mt-4 grid grid-cols-1 gap-3 rounded-md border border-border bg-background p-4 sm:grid-cols-4"
            onSubmit={(event) => {
              event.preventDefault();
              const acctId = Number(fdAccountId);
              const normalizedPrincipal = normalizeMoney(fdPrincipal);
              const normalizedMat = fdMaturityAmount.trim() ? normalizeMoney(fdMaturityAmount) : null;
              if (!acctId || !normalizedPrincipal) {
                setSectionError("Select an account and enter a valid deposit amount.");
                return;
              }
              addFdMutation.mutate({
                accountId: acctId,
                kind: fdKind,
                principalOrInstalment: normalizedPrincipal,
                annualRatePercent: fdRate.trim(),
                compounding: fdCompounding,
                startDate: fdStart,
                maturityDate: fdMaturity,
                maturityAmount: normalizedMat,
              });
            }}
          >
            <div className="flex flex-col gap-1">
              <label htmlFor="fd-account" className="text-xs font-medium text-secondary-foreground">Account</label>
              <select
                id="fd-account"
                value={fdAccountId}
                onChange={(e) => setFdAccountId(e.target.value)}
                className="h-nav-row rounded-md border border-input bg-card px-2 text-sm text-foreground"
              >
                <option value="">Select account...</option>
                {accounts.map((a) => (
                  <option key={a.id} value={a.id}>{a.name}</option>
                ))}
              </select>
            </div>
            <div className="flex flex-col gap-1">
              <label htmlFor="fd-kind" className="text-xs font-medium text-secondary-foreground">Deposit type</label>
              <select
                id="fd-kind"
                value={fdKind}
                onChange={(e) => setFdKind(e.target.value as FixedDeposit["kind"])}
                className="h-nav-row rounded-md border border-input bg-card px-2 text-sm text-foreground"
              >
                <option value="fd">FD</option>
                <option value="rd">RD</option>
              </select>
            </div>
            <div className="flex flex-col gap-1">
              <label htmlFor="fd-principal" className="text-xs font-medium text-secondary-foreground">Principal / instalment</label>
              <input
                id="fd-principal"
                type="text"
                value={fdPrincipal}
                onChange={(e) => setFdPrincipal(e.target.value)}
                className="h-nav-row rounded-md border border-input bg-card px-2 text-sm text-foreground tabular-nums"
              />
            </div>
            <div className="flex flex-col gap-1">
              <label htmlFor="fd-rate" className="text-xs font-medium text-secondary-foreground">Rate (% p.a.)</label>
              <input
                id="fd-rate"
                type="text"
                value={fdRate}
                onChange={(e) => setFdRate(e.target.value)}
                className="h-nav-row rounded-md border border-input bg-card px-2 text-sm text-foreground tabular-nums"
              />
            </div>
            <div className="flex flex-col gap-1">
              <label htmlFor="fd-compounding" className="text-xs font-medium text-secondary-foreground">Compounding</label>
              <select
                id="fd-compounding"
                value={fdCompounding}
                onChange={(e) => setFdCompounding(e.target.value as FixedDeposit["compounding"])}
                className="h-nav-row rounded-md border border-input bg-card px-2 text-sm text-foreground"
              >
                <option value="quarterly">Quarterly</option>
                <option value="monthly">Monthly</option>
                <option value="half_yearly">Half-yearly</option>
                <option value="yearly">Yearly</option>
                <option value="at_maturity">At maturity</option>
              </select>
            </div>
            <div className="flex flex-col gap-1">
              <label htmlFor="fd-start" className="text-xs font-medium text-secondary-foreground">Start date</label>
              <input
                id="fd-start"
                type="date"
                value={fdStart}
                onChange={(e) => setFdStart(e.target.value)}
                className="h-nav-row rounded-md border border-input bg-card px-2 text-sm text-foreground"
              />
            </div>
            <div className="flex flex-col gap-1">
              <label htmlFor="fd-maturity" className="text-xs font-medium text-secondary-foreground">Maturity date</label>
              <input
                id="fd-maturity"
                type="date"
                value={fdMaturity}
                onChange={(e) => setFdMaturity(e.target.value)}
                className="h-nav-row rounded-md border border-input bg-card px-2 text-sm text-foreground"
              />
            </div>
            <div className="flex flex-col gap-1">
              <label htmlFor="fd-mat-amt" className="text-xs font-medium text-secondary-foreground">Maturity value (optional)</label>
              <input
                id="fd-mat-amt"
                type="text"
                value={fdMaturityAmount}
                onChange={(e) => setFdMaturityAmount(e.target.value)}
                className="h-nav-row rounded-md border border-input bg-card px-2 text-sm text-foreground tabular-nums"
              />
            </div>
            <div className="sm:col-span-4 flex justify-end gap-2">
              <Button type="button" variant="ghost" size="sm" onClick={() => setShowFdForm(false)}>Cancel</Button>
              <Button type="submit" size="sm" disabled={addFdMutation.isPending}>Save deposit</Button>
            </div>
          </form>
        ) : null}

        {(fdsQuery.data ?? []).length === 0 ? (
          <p className="mt-3 text-xs text-muted-foreground">No fixed or recurring deposits recorded yet.</p>
        ) : (
          <div className="mt-3 overflow-x-auto">
            <table className="w-full border-collapse text-left text-sm">
              <thead>
                <tr className="h-table-row-dense border-b border-border text-xs text-muted-foreground">
                  <th className="pr-4 font-medium">Account</th>
                  <th className="pr-4 font-medium">Type</th>
                  <th className="pr-4 text-right font-medium">Amount</th>
                  <th className="pr-4 text-right font-medium">Rate</th>
                  <th className="pr-4 font-medium">Matures</th>
                  <th className="text-right font-medium">Action</th>
                </tr>
              </thead>
              <tbody className="divide-y divide-border">
                {(fdsQuery.data ?? []).map((fd) => (
                  <tr key={fd.id} className="h-table-row">
                    <td className="pr-4 font-medium text-foreground">{accountNameById.get(fd.accountId) ?? `#${fd.accountId}`}</td>
                    <td className="pr-4 uppercase text-secondary-foreground">{fd.kind}</td>
                    <td className="pr-4 text-right tabular-nums text-foreground">{formatMoney(fd.principalOrInstalment)}</td>
                    <td className="pr-4 text-right tabular-nums text-secondary-foreground">{fd.annualRatePercent}%</td>
                    <td className="pr-4 tabular-nums text-secondary-foreground">{formatDateOnly(fd.maturityDate)}</td>
                    <td className="text-right">
                      <Button
                        type="button"
                        variant="ghost"
                        size="sm"
                        aria-label={`Remove deposit ${fd.id}`}
                        onClick={() => delFdMutation.mutate(fd.id)}
                      >
                        <Trash2 className="h-icon-sm w-icon-sm" aria-hidden="true" />
                      </Button>
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
      </section>

      {/* Insurance policies */}
      <section className="rounded-lg border border-border bg-card p-5">
        <div className="flex items-center justify-between gap-3">
          <h2 className="text-base font-medium text-foreground">Insurance policies</h2>
          <Button type="button" variant="outline" size="sm" onClick={() => setShowPolicyForm((v) => !v)}>
            <Plus className="h-icon-sm w-icon-sm" aria-hidden="true" />
            Add policy
          </Button>
        </div>

        {showPolicyForm ? (
          <form
            className="mt-4 grid grid-cols-1 gap-3 rounded-md border border-border bg-background p-4 sm:grid-cols-4"
            onSubmit={(event) => {
              event.preventDefault();
              const normalizedSa = normalizeMoney(polSumAssured);
              const normalizedPrem = normalizeMoney(polPremium);
              if (!polName.trim() || !polInsurer.trim() || !normalizedSa || !normalizedPrem) {
                setSectionError("Enter policy name, insurer, sum assured, and premium.");
                return;
              }
              addPolicyMutation.mutate({
                name: polName.trim(),
                insurer: polInsurer.trim(),
                kind: polKind,
                sumAssured: normalizedSa,
                premium: normalizedPrem,
                frequency: polFreq,
                renewalDate: polRenewal || null,
              });
            }}
          >
            <div className="flex flex-col gap-1">
              <label htmlFor="pol-name" className="text-xs font-medium text-secondary-foreground">Policy name</label>
              <input id="pol-name" type="text" value={polName} onChange={(e) => setPolName(e.target.value)} className="h-nav-row rounded-md border border-input bg-card px-2 text-sm text-foreground" />
            </div>
            <div className="flex flex-col gap-1">
              <label htmlFor="pol-insurer" className="text-xs font-medium text-secondary-foreground">Insurer</label>
              <input id="pol-insurer" type="text" value={polInsurer} onChange={(e) => setPolInsurer(e.target.value)} className="h-nav-row rounded-md border border-input bg-card px-2 text-sm text-foreground" />
            </div>
            <div className="flex flex-col gap-1">
              <label htmlFor="pol-kind" className="text-xs font-medium text-secondary-foreground">Type</label>
              <select id="pol-kind" value={polKind} onChange={(e) => setPolKind(e.target.value as InsurancePolicy["kind"])} className="h-nav-row rounded-md border border-input bg-card px-2 text-sm text-foreground">
                <option value="term">Term</option>
                <option value="health">Health</option>
                <option value="vehicle">Vehicle</option>
                <option value="other">Other</option>
              </select>
            </div>
            <div className="flex flex-col gap-1">
              <label htmlFor="pol-sum" className="text-xs font-medium text-secondary-foreground">Sum assured</label>
              <input id="pol-sum" type="text" value={polSumAssured} onChange={(e) => setPolSumAssured(e.target.value)} className="h-nav-row rounded-md border border-input bg-card px-2 text-sm text-foreground tabular-nums" />
            </div>
            <div className="flex flex-col gap-1">
              <label htmlFor="pol-prem" className="text-xs font-medium text-secondary-foreground">Premium</label>
              <input id="pol-prem" type="text" value={polPremium} onChange={(e) => setPolPremium(e.target.value)} className="h-nav-row rounded-md border border-input bg-card px-2 text-sm text-foreground tabular-nums" />
            </div>
            <div className="flex flex-col gap-1">
              <label htmlFor="pol-freq" className="text-xs font-medium text-secondary-foreground">Frequency</label>
              <select id="pol-freq" value={polFreq} onChange={(e) => setPolFreq(e.target.value as InsurancePolicy["frequency"])} className="h-nav-row rounded-md border border-input bg-card px-2 text-sm text-foreground">
                <option value="yearly">Yearly</option>
                <option value="monthly">Monthly</option>
                <option value="quarterly">Quarterly</option>
                <option value="half_yearly">Half-yearly</option>
                <option value="single">Single</option>
              </select>
            </div>
            <div className="flex flex-col gap-1">
              <label htmlFor="pol-renewal" className="text-xs font-medium text-secondary-foreground">Renewal date (optional)</label>
              <input id="pol-renewal" type="date" value={polRenewal} onChange={(e) => setPolRenewal(e.target.value)} className="h-nav-row rounded-md border border-input bg-card px-2 text-sm text-foreground" />
            </div>
            <div className="sm:col-span-4 flex justify-end gap-2">
              <Button type="button" variant="ghost" size="sm" onClick={() => setShowPolicyForm(false)}>Cancel</Button>
              <Button type="submit" size="sm" disabled={addPolicyMutation.isPending}>Save policy</Button>
            </div>
          </form>
        ) : null}

        {(policiesQuery.data ?? []).length === 0 ? (
          <p className="mt-3 text-xs text-muted-foreground">No insurance policies recorded yet.</p>
        ) : (
          <div className="mt-3 overflow-x-auto">
            <table className="w-full border-collapse text-left text-sm">
              <thead>
                <tr className="h-table-row-dense border-b border-border text-xs text-muted-foreground">
                  <th className="pr-4 font-medium">Policy</th>
                  <th className="pr-4 font-medium">Insurer</th>
                  <th className="pr-4 text-right font-medium">Cover</th>
                  <th className="pr-4 text-right font-medium">Premium</th>
                  <th className="pr-4 font-medium">Renewal</th>
                  <th className="text-right font-medium">Action</th>
                </tr>
              </thead>
              <tbody className="divide-y divide-border">
                {(policiesQuery.data ?? []).map((p) => (
                  <tr key={p.id} className="h-table-row">
                    <td className="pr-4 font-medium text-foreground">{p.name}</td>
                    <td className="pr-4 text-secondary-foreground">{p.insurer}</td>
                    <td className="pr-4 text-right tabular-nums text-foreground">{formatMoney(p.sumAssured)}</td>
                    <td className="pr-4 text-right tabular-nums text-secondary-foreground">{formatMoney(p.premium)} ({p.frequency})</td>
                    <td className="pr-4 tabular-nums text-secondary-foreground">{p.renewalDate ? formatDateOnly(p.renewalDate) : "—"}</td>
                    <td className="text-right">
                      <Button
                        type="button"
                        variant="ghost"
                        size="sm"
                        aria-label={`Remove policy ${p.id}`}
                        onClick={() => delPolicyMutation.mutate(p.id)}
                      >
                        <Trash2 className="h-icon-sm w-icon-sm" aria-hidden="true" />
                      </Button>
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
      </section>

      {/* Loans & manual valuations */}
      <section className="rounded-lg border border-border bg-card p-5">
        <div className="flex items-center justify-between gap-3">
          <h2 className="text-base font-medium text-foreground">Loan details</h2>
          <Button type="button" variant="outline" size="sm" onClick={() => setShowLoanForm((v) => !v)}>
            <Plus className="h-icon-sm w-icon-sm" aria-hidden="true" />
            Add loan record
          </Button>
        </div>

        {showLoanForm ? (
          <form
            className="mt-4 grid grid-cols-1 gap-3 rounded-md border border-border bg-background p-4 sm:grid-cols-4"
            onSubmit={(event) => {
              event.preventDefault();
              const acctId = Number(loanAcctId);
              const normalizedPrincipal = normalizeMoney(loanPrincipal);
              const normalizedEmi = loanEmi.trim() ? normalizeMoney(loanEmi) : null;
              if (!acctId || !normalizedPrincipal) {
                setSectionError("Select a Loan/Money lent account and enter a valid principal.");
                return;
              }
              addLoanMutation.mutate({
                accountId: acctId,
                principal: normalizedPrincipal,
                annualRatePercent: loanRate.trim(),
                startDate: loanStart,
                emi: normalizedEmi,
                tenureMonths: loanTenure.trim() ? Number(loanTenure) : null,
                purpose: loanPurpose.trim() || null,
              });
            }}
          >
            <div className="flex flex-col gap-1">
              <label htmlFor="loan-account" className="text-xs font-medium text-secondary-foreground">Loan account</label>
              <select id="loan-account" value={loanAcctId} onChange={(e) => setLoanAcctId(e.target.value)} className="h-nav-row rounded-md border border-input bg-card px-2 text-sm text-foreground">
                <option value="">Select loan account...</option>
                {loanAccounts.map((a) => (
                  <option key={a.id} value={a.id}>{a.name}</option>
                ))}
              </select>
            </div>
            <div className="flex flex-col gap-1">
              <label htmlFor="loan-principal" className="text-xs font-medium text-secondary-foreground">Principal</label>
              <input id="loan-principal" type="text" value={loanPrincipal} onChange={(e) => setLoanPrincipal(e.target.value)} className="h-nav-row rounded-md border border-input bg-card px-2 text-sm text-foreground tabular-nums" />
            </div>
            <div className="flex flex-col gap-1">
              <label htmlFor="loan-rate" className="text-xs font-medium text-secondary-foreground">Rate (% p.a.)</label>
              <input id="loan-rate" type="text" value={loanRate} onChange={(e) => setLoanRate(e.target.value)} className="h-nav-row rounded-md border border-input bg-card px-2 text-sm text-foreground tabular-nums" />
            </div>
            <div className="flex flex-col gap-1">
              <label htmlFor="loan-start" className="text-xs font-medium text-secondary-foreground">Start date</label>
              <input id="loan-start" type="date" value={loanStart} onChange={(e) => setLoanStart(e.target.value)} className="h-nav-row rounded-md border border-input bg-card px-2 text-sm text-foreground" />
            </div>
            <div className="flex flex-col gap-1">
              <label htmlFor="loan-emi" className="text-xs font-medium text-secondary-foreground">EMI (optional)</label>
              <input id="loan-emi" type="text" value={loanEmi} onChange={(e) => setLoanEmi(e.target.value)} className="h-nav-row rounded-md border border-input bg-card px-2 text-sm text-foreground tabular-nums" />
            </div>
            <div className="flex flex-col gap-1">
              <label htmlFor="loan-tenure" className="text-xs font-medium text-secondary-foreground">Tenure (months)</label>
              <input id="loan-tenure" type="number" min={1} max={600} value={loanTenure} onChange={(e) => setLoanTenure(e.target.value)} className="h-nav-row rounded-md border border-input bg-card px-2 text-sm text-foreground tabular-nums" />
            </div>
            <div className="flex flex-col gap-1 sm:col-span-2">
              <label htmlFor="loan-purpose" className="text-xs font-medium text-secondary-foreground">Purpose (optional)</label>
              <input id="loan-purpose" type="text" value={loanPurpose} onChange={(e) => setLoanPurpose(e.target.value)} className="h-nav-row rounded-md border border-input bg-card px-2 text-sm text-foreground" />
            </div>
            <div className="sm:col-span-4 flex justify-end gap-2">
              <Button type="button" variant="ghost" size="sm" onClick={() => setShowLoanForm(false)}>Cancel</Button>
              <Button type="submit" size="sm" disabled={addLoanMutation.isPending}>Save loan</Button>
            </div>
          </form>
        ) : null}

        {(loansQuery.data ?? []).length === 0 ? (
          <p className="mt-3 text-xs text-muted-foreground">No loan metadata recorded yet.</p>
        ) : (
          <div className="mt-3 overflow-x-auto">
            <table className="w-full border-collapse text-left text-sm">
              <thead>
                <tr className="h-table-row-dense border-b border-border text-xs text-muted-foreground">
                  <th className="pr-4 font-medium">Account</th>
                  <th className="pr-4 text-right font-medium">Principal</th>
                  <th className="pr-4 text-right font-medium">Rate</th>
                  <th className="pr-4 text-right font-medium">EMI</th>
                  <th className="pr-4 font-medium">Purpose</th>
                  <th className="text-right font-medium">Action</th>
                </tr>
              </thead>
              <tbody className="divide-y divide-border">
                {(loansQuery.data ?? []).map((loan: Loan) => (
                  <tr key={loan.id} className="h-table-row">
                    <td className="pr-4 font-medium text-foreground">{accountNameById.get(loan.accountId) ?? `#${loan.accountId}`}</td>
                    <td className="pr-4 text-right tabular-nums text-foreground">{formatMoney(loan.principal)}</td>
                    <td className="pr-4 text-right tabular-nums text-secondary-foreground">{loan.annualRatePercent}%</td>
                    <td className="pr-4 text-right tabular-nums text-secondary-foreground">{loan.emi ? formatMoney(loan.emi) : "—"}</td>
                    <td className="pr-4 text-secondary-foreground">{loan.purpose ?? "—"}</td>
                    <td className="text-right">
                      <Button
                        type="button"
                        variant="ghost"
                        size="sm"
                        aria-label={`Remove loan ${loan.id}`}
                        onClick={() => delLoanMutation.mutate(loan.id)}
                      >
                        <Trash2 className="h-icon-sm w-icon-sm" aria-hidden="true" />
                      </Button>
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
      </section>

      {/* Manual valuation snapshots */}
      <section className="rounded-lg border border-border bg-card p-5">
        <div className="flex items-center justify-between gap-3">
          <h2 className="text-base font-medium text-foreground">Manual valuations</h2>
          <Button type="button" variant="outline" size="sm" onClick={() => setShowValForm((v) => !v)}>
            <Plus className="h-icon-sm w-icon-sm" aria-hidden="true" />
            Record valuation
          </Button>
        </div>

        {showValForm ? (
          <form
            className="mt-4 grid grid-cols-1 gap-3 rounded-md border border-border bg-background p-4 sm:grid-cols-4"
            onSubmit={(event) => {
              event.preventDefault();
              const acctId = Number(valAcctId);
              const normalizedValue = normalizeMoney(valAmount);
              const normalizedCost = valCost.trim() ? normalizeMoney(valCost) : null;
              if (!acctId || !normalizedValue) {
                setSectionError("Select an account and enter a valid valuation amount.");
                return;
              }
              addValMutation.mutate({
                accountId: acctId,
                asOf: valAsOf,
                valueInr: normalizedValue,
                costInr: normalizedCost,
                instrumentName: valInstrument.trim() || null,
              });
            }}
          >
            <div className="flex flex-col gap-1">
              <label htmlFor="val-account" className="text-xs font-medium text-secondary-foreground">Account</label>
              <select id="val-account" value={valAcctId} onChange={(e) => setValAcctId(e.target.value)} className="h-nav-row rounded-md border border-input bg-card px-2 text-sm text-foreground">
                <option value="">Select account...</option>
                {accounts.map((a) => (
                  <option key={a.id} value={a.id}>{a.name}</option>
                ))}
              </select>
            </div>
            <div className="flex flex-col gap-1">
              <label htmlFor="val-date" className="text-xs font-medium text-secondary-foreground">As-of date</label>
              <input id="val-date" type="date" value={valAsOf} onChange={(e) => setValAsOf(e.target.value)} className="h-nav-row rounded-md border border-input bg-card px-2 text-sm text-foreground" />
            </div>
            <div className="flex flex-col gap-1">
              <label htmlFor="val-amount" className="text-xs font-medium text-secondary-foreground">Current value (INR)</label>
              <input id="val-amount" type="text" value={valAmount} onChange={(e) => setValAmount(e.target.value)} className="h-nav-row rounded-md border border-input bg-card px-2 text-sm text-foreground tabular-nums" />
            </div>
            <div className="flex flex-col gap-1">
              <label htmlFor="val-cost" className="text-xs font-medium text-secondary-foreground">Cost basis (optional)</label>
              <input id="val-cost" type="text" value={valCost} onChange={(e) => setValCost(e.target.value)} className="h-nav-row rounded-md border border-input bg-card px-2 text-sm text-foreground tabular-nums" />
            </div>
            <div className="flex flex-col gap-1 sm:col-span-2">
              <label htmlFor="val-inst" className="text-xs font-medium text-secondary-foreground">Instrument name (optional)</label>
              <input id="val-inst" type="text" value={valInstrument} onChange={(e) => setValInstrument(e.target.value)} className="h-nav-row rounded-md border border-input bg-card px-2 text-sm text-foreground" />
            </div>
            <div className="sm:col-span-4 flex justify-end gap-2">
              <Button type="button" variant="ghost" size="sm" onClick={() => setShowValForm(false)}>Cancel</Button>
              <Button type="submit" size="sm" disabled={addValMutation.isPending}>Save valuation</Button>
            </div>
          </form>
        ) : null}

        {(valuationsQuery.data ?? []).length === 0 ? (
          <p className="mt-3 text-xs text-muted-foreground">No valuation snapshots recorded yet.</p>
        ) : (
          <div className="mt-3 overflow-x-auto">
            <table className="w-full border-collapse text-left text-sm">
              <thead>
                <tr className="h-table-row-dense border-b border-border text-xs text-muted-foreground">
                  <th className="pr-4 font-medium">Account</th>
                  <th className="pr-4 font-medium">Instrument</th>
                  <th className="pr-4 font-medium">As of</th>
                  <th className="pr-4 text-right font-medium">Value (INR)</th>
                  <th className="pr-4 text-right font-medium">Unrealised gain</th>
                  <th className="font-medium">Source</th>
                </tr>
              </thead>
              <tbody className="divide-y divide-border">
                {(valuationsQuery.data ?? []).map((v) => (
                  <tr key={v.id} className="h-table-row">
                    <td className="pr-4 font-medium text-foreground">{accountNameById.get(v.accountId) ?? `#${v.accountId}`}</td>
                    <td className="pr-4 text-secondary-foreground">{v.instrumentName ?? "Whole account"}</td>
                    <td className="pr-4 tabular-nums text-secondary-foreground">{formatDateOnly(v.asOf)}</td>
                    <td className="pr-4 text-right font-medium tabular-nums text-foreground">{formatMoney(v.valueInr)}</td>
                    <td className={`pr-4 text-right tabular-nums ${v.unrealisedGainInr && isNegativeMoney(v.unrealisedGainInr) ? "text-destructive" : "text-positive"}`}>
                      {v.unrealisedGainInr ? formatMoney(v.unrealisedGainInr) : "—"}
                    </td>
                    <td className="text-secondary-foreground">{v.origin}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
      </section>
    </div>
  );
}
