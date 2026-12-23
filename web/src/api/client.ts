import createClient from "openapi-fetch";
import type { components, paths } from "./schema";
import { describeHttpStatus } from "@/lib/errors";

export type ApiProblem = components["schemas"]["Problem"];
export type SessionState = components["schemas"]["SessionState"];
export type Health = components["schemas"]["Health"];
export type HealthComponent = components["schemas"]["HealthComponent"];
export type DiagnosticBundle = components["schemas"]["DiagnosticBundle"];
export type BackupRun = components["schemas"]["BackupRun"];
export type BackupRunPatch = components["schemas"]["BackupRunPatch"];
export type Job = components["schemas"]["Job"];
export type JobRef = components["schemas"]["JobRef"];
export type Account = components["schemas"]["Account"];
export type AccountInput = components["schemas"]["AccountInput"];
export type AccountPatch = components["schemas"]["AccountPatch"];
export type Category = components["schemas"]["Category"];
export type DocumentItem = components["schemas"]["Document"];
export type UploadResult = components["schemas"]["UploadResult"];
export type ImportPreview = components["schemas"]["ImportPreview"];
export type PreviewLine = components["schemas"]["PreviewLine"];
export type ImportResult = components["schemas"]["ImportResult"];
export type ResetImportsRequest = components["schemas"]["ResetImportsRequest"];
export type ResetImportsResult = components["schemas"]["ResetImportsResult"];
export type LineItem = components["schemas"]["Line"];
export type LineRef = components["schemas"]["LineRef"];
export type LabelInput = components["schemas"]["LabelInput"];
export type SplitItem = components["schemas"]["Split"];
export type EntryItem = components["schemas"]["Entry"];
export type ManualEntryInput = components["schemas"]["ManualEntryInput"];
export type UnknownPayeeGroup = components["schemas"]["UnknownPayeeGroup"];
export type Counterparty = components["schemas"]["Counterparty"];
export type CounterpartyInput = components["schemas"]["CounterpartyInput"];
export type CounterpartyPatch = components["schemas"]["CounterpartyPatch"];
export type CounterpartyRule = components["schemas"]["CounterpartyRule"];
export type CounterpartyRuleInput = components["schemas"]["CounterpartyRuleInput"];
export type RulePreview = components["schemas"]["RulePreview"];
export type TransferLink = components["schemas"]["TransferLink"];
export type TransferState = components["schemas"]["TransferState"];
export type TransferKind = components["schemas"]["TransferKind"];
export type CoverageItem = components["schemas"]["Coverage"];
export type MonthState = components["schemas"]["MonthState"];
export type CloseChecklist = components["schemas"]["CloseChecklist"];
export type ImportSession = components["schemas"]["ImportSession"];
export type MonthlySpending = components["schemas"]["MonthlySpending"];
export type PeriodSpending = components["schemas"]["PeriodSpending"];
export type SpendingTrendPoint = components["schemas"]["SpendingTrendPoint"];
export type DocType = components["schemas"]["DocType"];
export type DocumentParseDiagnostics = components["schemas"]["DocumentParseDiagnostics"];
export type ExtractionReview = components["schemas"]["ExtractionReview"];
export type ExtractionReviewPageText = components["schemas"]["ExtractionReviewPageText"];
export type ExtractionReviewState = components["schemas"]["ExtractionReviewState"];
export type ExtractionReviewUpdateInput = components["schemas"]["ExtractionReviewUpdateInput"];
export type LlmUsage = components["schemas"]["LlmUsage"];
export type KbChatMessage = components["schemas"]["KbChatMessage"];
export type KbChatRequest = components["schemas"]["KbChatRequest"];
export type KbChatCitation = components["schemas"]["KbChatCitation"];
export type KbChatResponse = components["schemas"]["KbChatResponse"];
export type Settings = components["schemas"]["Settings"];
export type FixedDeposit = components["schemas"]["FixedDeposit"];
export type FixedDepositInput = components["schemas"]["FixedDepositInput"];
export type FixedDepositPatch = components["schemas"]["FixedDepositPatch"];
export type InsurancePolicy = components["schemas"]["InsurancePolicy"];
export type InsurancePolicyInput = components["schemas"]["InsurancePolicyInput"];
export type InsurancePolicyPatch = components["schemas"]["InsurancePolicyPatch"];
export type Loan = components["schemas"]["Loan"];
export type LoanInput = components["schemas"]["LoanInput"];
export type LoanPatch = components["schemas"]["LoanPatch"];
export type ValuationSnapshot = components["schemas"]["ValuationSnapshot"];
export type ManualValuationInput = components["schemas"]["ManualValuationInput"];
export type NetWorthAccountRow = components["schemas"]["NetWorthAccountRow"];
export type NetWorthSummary = components["schemas"]["NetWorthSummary"];
export type InvestmentHolding = components["schemas"]["InvestmentHolding"];
export type InvestmentSnapshotPoint = components["schemas"]["InvestmentSnapshotPoint"];
export type InvestmentCostAllocation = components["schemas"]["InstrumentCostAllocation"];
export type CostAllocationInput = components["schemas"]["CostAllocationInput"];
export type BulkCostAllocationItemInput = components["schemas"]["BulkCostAllocationItemInput"];
export type BulkCostAllocationInput = components["schemas"]["BulkCostAllocationInput"];
export type CostAllocationKind = components["schemas"]["CostAllocationKind"];
export type HoldingCostSource = components["schemas"]["HoldingCostSource"];
export type MarketCapTier = components["schemas"]["MarketCapTier"];
export type PortfolioPerformancePoint = components["schemas"]["PortfolioPerformancePoint"];
export type StockWalletSummary = components["schemas"]["StockWalletSummary"];
export type InvestmentsOverview = components["schemas"]["InvestmentsOverview"];
export type InstrumentTagsInput = components["schemas"]["InstrumentTagsInput"];
export type InvestmentDetail = components["schemas"]["InvestmentDetail"];
export type Sip = components["schemas"]["Sip"];
export type SipInput = components["schemas"]["SipInput"];
export type SipPatch = components["schemas"]["SipPatch"];
export type SipFrequency = components["schemas"]["SipFrequency"];
export type MatchedSipLine = components["schemas"]["MatchedSipLine"];

export type LinesPage = NonNullable<
  paths["/api/lines"]["get"]["responses"]["200"]["content"]["application/json"]
>;

export type LinesQuery = NonNullable<
  paths["/api/lines"]["get"]["parameters"]["query"]
>;

export type UnknownPayeesQuery = NonNullable<
  paths["/api/review/unknown-payees"]["get"]["parameters"]["query"]
>;

export type EntriesPage = NonNullable<
  paths["/api/entries"]["get"]["responses"]["200"]["content"]["application/json"]
>;

export type EntriesQuery = NonNullable<
  paths["/api/entries"]["get"]["parameters"]["query"]
>;

export type CreateTransferLinkInput = NonNullable<
  paths["/api/transfers"]["post"]["requestBody"]
>["content"]["application/json"];

export type CommitImportInput = NonNullable<
  paths["/api/documents/{documentId}/commit"]["post"]["requestBody"]
>["content"]["application/json"];

export type RetryDocumentInput = NonNullable<
  paths["/api/documents/{documentId}/retry"]["post"]["requestBody"]
>["content"]["application/json"];

function resolveBaseUrl(): string {
  if (typeof window !== "undefined" && window.location?.origin && window.location.origin !== "null") {
    return window.location.origin;
  }

  return "http://localhost";
}

export const api = createClient<paths>({
  baseUrl: resolveBaseUrl(),
  credentials: "same-origin",
  fetch: (input: Request, init?: RequestInit) => globalThis.fetch(input, init),
});

type LockedListener = () => void;
const lockedListeners = new Set<LockedListener>();

export function subscribeToSessionLocked(listener: LockedListener): () => void {
  lockedListeners.add(listener);
  return () => {
    lockedListeners.delete(listener);
  };
}

function notifySessionLocked(): void {
  for (const listener of lockedListeners) {
    listener();
  }
}

export class ApiError extends Error {
  readonly status: number;
  readonly code: string;
  readonly problem?: ApiProblem;

  constructor(status: number, message: string, code: string, problem?: ApiProblem) {
    super(message);
    this.name = "ApiError";
    this.status = status;
    this.code = code;
    this.problem = problem;
  }

  get isLocked(): boolean {
    return this.status === 401 && this.code === "locked";
  }

  get isSchemaBehind(): boolean {
    return this.status === 503 && this.code === "schema_behind";
  }
}

function isProblem(value: unknown): value is ApiProblem {
  return (
    typeof value === "object"
    && value !== null
    && "code" in value
    && typeof (value as { code: unknown }).code === "string"
    && "title" in value
    && typeof (value as { title: unknown }).title === "string"
  );
}

const GENERIC_TITLES = new Set([
  "Validation failed",
  "Conflict",
  "Bad Request",
  "Internal Server Error",
  "Not Found",
]);

function toApiError(response: Response, error: unknown): ApiError {
  if (isProblem(error)) {
    const detail = error.detail?.trim();
    const title = error.title.trim();
    const message = detail
      ? detail
      : GENERIC_TITLES.has(title)
        ? describeHttpStatus(response.status)
        : title;
    const apiError = new ApiError(response.status, message, error.code, error);
    if (apiError.isLocked) {
      notifySessionLocked();
    }
    return apiError;
  }

  const fallbackCode = response.status === 401 ? "locked" : "request_failed";
  const apiError = new ApiError(
    response.status,
    describeHttpStatus(response.status),
    fallbackCode,
  );
  if (apiError.isLocked) {
    notifySessionLocked();
  }
  return apiError;
}

function unwrap<T>(result: { data?: T; error?: unknown; response: Response }): T {
  if (result.error !== undefined || !result.response.ok) {
    throw toApiError(result.response, result.error);
  }

  if (result.data === undefined) {
    throw new ApiError(
      result.response.status,
      "TrueTally returned an empty response. Please try again.",
      "empty_response",
    );
  }

  return result.data;
}

function unwrapEmpty(result: { error?: unknown; response: Response }): void {
  if (result.error !== undefined || !result.response.ok) {
    throw toApiError(result.response, result.error);
  }
}

export async function fetchSession(): Promise<SessionState> {
  const result = await api.GET("/api/session");
  return unwrap(result);
}

export async function unlockSession(passphrase: string): Promise<void> {
  const result = await api.POST("/api/session/unlock", {
    body: { passphrase },
  });
  unwrapEmpty(result);
}

export async function lockSession(): Promise<void> {
  const result = await api.POST("/api/session/lock");
  unwrapEmpty(result);
}

export async function fetchHealth(): Promise<Health> {
  const result = await api.GET("/api/health");
  return unwrap(result);
}

export async function fetchBackups(): Promise<BackupRun[]> {
  const result = await api.GET("/api/backups");
  return unwrap(result);
}

export async function startBackup(): Promise<JobRef> {
  const result = await api.POST("/api/backups");
  return unwrap(result);
}

export async function updateBackupExternalCopy(
  backupId: number,
  copiedToExternal: boolean,
): Promise<BackupRun> {
  const result = await api.PATCH("/api/backups/{backupId}", {
    params: { path: { backupId } },
    body: { copiedToExternal },
  });
  return unwrap(result);
}

export async function fetchDiagnosticBundle(): Promise<DiagnosticBundle> {
  const result = await api.GET("/api/diagnostics/bundle");
  return unwrap(result);
}

export async function fetchJobs(status?: Job["status"]): Promise<Job[]> {
  const result = await api.GET("/api/jobs", status ? { params: { query: { status } } } : undefined);
  return unwrap(result);
}

export async function fetchJob(jobId: number): Promise<Job> {
  const result = await api.GET("/api/jobs/{jobId}", {
    params: { path: { jobId } },
  });
  return unwrap(result);
}

export async function retryJob(jobId: number): Promise<JobRef> {
  const result = await api.POST("/api/jobs/{jobId}/retry", {
    params: { path: { jobId } },
  });
  return unwrap(result);
}

export async function fetchAccounts(includeArchived = false): Promise<Account[]> {
  const result = await api.GET("/api/accounts", {
    params: { query: { includeArchived } },
  });
  return unwrap(result);
}

export async function createAccount(body: AccountInput): Promise<Account> {
  const result = await api.POST("/api/accounts", { body });
  return unwrap(result);
}

export async function updateAccount(accountId: number, body: AccountPatch): Promise<Account> {
  const result = await api.PATCH("/api/accounts/{accountId}", {
    params: { path: { accountId } },
    body,
  });
  return unwrap(result);
}

export async function deleteAccount(accountId: number): Promise<void> {
  const result = await api.DELETE("/api/accounts/{accountId}", {
    params: { path: { accountId } },
  });
  unwrapEmpty(result);
}

export async function fetchCategories(): Promise<Category[]> {
  const result = await api.GET("/api/categories");
  return unwrap(result);
}

export async function fetchDocuments(status?: DocumentItem["status"]): Promise<DocumentItem[]> {
  const result = await api.GET("/api/documents", status ? { params: { query: { status } } } : undefined);
  return unwrap(result);
}

export async function uploadDocuments(
  files: File[],
  options?: { docType?: DocType; accountId?: number },
): Promise<UploadResult[]> {
  const formData = new FormData();
  for (const file of files) {
    formData.append("files", file);
  }
  if (options?.docType) {
    formData.append("docType", options.docType);
  }
  if (options?.accountId !== undefined) {
    formData.append("accountId", String(options.accountId));
  }

  const result = await api.POST("/api/documents", {
    body: {
      files: files as unknown as string[],
      ...(options?.docType ? { docType: options.docType } : {}),
      ...(options?.accountId !== undefined ? { accountId: options.accountId } : {}),
    },
    bodySerializer: () => formData,
  });
  return unwrap(result);
}

export async function retryDocument(
  documentId: number,
  body?: RetryDocumentInput,
): Promise<JobRef> {
  const result = await api.POST("/api/documents/{documentId}/retry", {
    params: { path: { documentId } },
    ...(body ? { body } : {}),
  });
  return unwrap(result);
}

export async function fetchImportPreview(
  documentId: number,
  sectionIndex?: number,
): Promise<ImportPreview> {
  const result = await api.GET("/api/documents/{documentId}/preview", {
    params: {
      path: { documentId },
      query: sectionIndex === undefined ? undefined : { sectionIndex },
    },
  });
  return unwrap(result);
}

export async function fetchDocumentParseDiagnostics(
  documentId: number,
): Promise<DocumentParseDiagnostics> {
  const result = await api.GET("/api/documents/{documentId}/diagnostics", {
    params: { path: { documentId } },
  });
  return unwrap(result);
}

export async function commitImport(
  documentId: number,
  body?: CommitImportInput,
): Promise<ImportResult> {
  const result = await api.POST("/api/documents/{documentId}/commit", {
    params: { path: { documentId } },
    body,
  });
  return unwrap(result);
}

export async function undoImport(documentId: number): Promise<ImportResult> {
  const result = await api.POST("/api/documents/{documentId}/undo", {
    params: { path: { documentId } },
  });
  return unwrap(result);
}

export async function resetImports(body: ResetImportsRequest): Promise<ResetImportsResult> {
  const result = await api.POST("/api/imports/reset", { body });
  return unwrap(result);
}

export async function fetchLines(query?: LinesQuery): Promise<LinesPage> {
  const result = await api.GET("/api/lines", query ? { params: { query } } : undefined);
  return unwrap(result);
}

export async function setLineLabel(
  accountId: number,
  lineKey: string,
  body: LabelInput,
): Promise<LineItem> {
  const result = await api.PUT("/api/lines/{accountId}/{lineKey}/label", {
    params: { path: { accountId, lineKey } },
    body,
  });
  return unwrap(result);
}

export async function clearLineLabel(
  accountId: number,
  lineKey: string,
): Promise<LineItem> {
  const result = await api.DELETE("/api/lines/{accountId}/{lineKey}/label", {
    params: { path: { accountId, lineKey } },
  });
  return unwrap(result);
}

export async function bulkLabelLines(
  lines: LineRef[],
  label: LabelInput,
): Promise<{ updated: number; items?: LineItem[] }> {
  const result = await api.POST("/api/labels/bulk", {
    body: { lines, label },
  });
  return unwrap(result);
}

export async function fetchMonthlySpending(month: string): Promise<MonthlySpending> {
  const result = await api.GET("/api/analytics/spending", {
    params: { query: { month } },
  });
  return unwrap(result);
}

export async function fetchAggregateSpending(months: string[]): Promise<PeriodSpending> {
  const result = await api.GET("/api/analytics/spending/aggregate", {
    params: { query: { months: months.join(",") } },
  });
  return unwrap(result);
}

export async function fetchSpendingTrend(
  from: string,
  to: string,
): Promise<SpendingTrendPoint[]> {
  const result = await api.GET("/api/analytics/spending/trend", {
    params: { query: { from, to } },
  });
  return unwrap(result);
}

export async function fetchUnknownPayees(
  query?: UnknownPayeesQuery,
): Promise<UnknownPayeeGroup[]> {
  const result = await api.GET("/api/review/unknown-payees", query ? { params: { query } } : undefined);
  return unwrap(result);
}

export async function fetchCounterparties(): Promise<Counterparty[]> {
  const result = await api.GET("/api/counterparties");
  return unwrap(result);
}

export async function createCounterparty(body: CounterpartyInput): Promise<Counterparty> {
  const result = await api.POST("/api/counterparties", { body });
  return unwrap(result);
}

export async function updateCounterparty(
  counterpartyId: number,
  body: CounterpartyPatch,
): Promise<Counterparty> {
  const result = await api.PATCH("/api/counterparties/{counterpartyId}", {
    params: { path: { counterpartyId } },
    body,
  });
  return unwrap(result);
}

export async function fetchCounterpartyRules(counterpartyId?: number): Promise<CounterpartyRule[]> {
  const result = await api.GET(
    "/api/counterparty-rules",
    counterpartyId === undefined ? undefined : { params: { query: { counterpartyId } } },
  );
  return unwrap(result);
}

export async function previewCounterpartyRule(body: CounterpartyRuleInput): Promise<RulePreview> {
  const result = await api.POST("/api/counterparty-rules/preview", { body });
  return unwrap(result);
}

export async function createCounterpartyRule(body: CounterpartyRuleInput): Promise<CounterpartyRule> {
  const result = await api.POST("/api/counterparty-rules", { body });
  return unwrap(result);
}

export async function updateCounterpartyRule(
  ruleId: number,
  body: CounterpartyRuleInput,
): Promise<CounterpartyRule> {
  const result = await api.PATCH("/api/counterparty-rules/{ruleId}", {
    params: { path: { ruleId } },
    body,
  });
  return unwrap(result);
}

export async function retireCounterpartyRule(ruleId: number): Promise<void> {
  const result = await api.DELETE("/api/counterparty-rules/{ruleId}", {
    params: { path: { ruleId } },
  });
  unwrapEmpty(result);
}

export async function fetchTransfers(state?: TransferState): Promise<TransferLink[]> {
  const result = await api.GET(
    "/api/transfers",
    state === undefined ? undefined : { params: { query: { state } } },
  );
  return unwrap(result);
}

export async function createTransferLink(body: CreateTransferLinkInput): Promise<TransferLink> {
  const result = await api.POST("/api/transfers", { body });
  return unwrap(result);
}

export async function confirmTransfer(transferId: number): Promise<TransferLink> {
  const result = await api.POST("/api/transfers/{transferId}/confirm", {
    params: { path: { transferId } },
  });
  return unwrap(result);
}

export async function rejectTransfer(transferId: number): Promise<TransferLink> {
  const result = await api.POST("/api/transfers/{transferId}/reject", {
    params: { path: { transferId } },
  });
  return unwrap(result);
}

export async function fetchCoverage(): Promise<CoverageItem[]> {
  const result = await api.GET("/api/coverage");
  return unwrap(result);
}

export async function fetchMonths(): Promise<MonthState[]> {
  const result = await api.GET("/api/months");
  return unwrap(result);
}

export async function fetchCloseChecklist(yearMonth: string): Promise<CloseChecklist> {
  const result = await api.GET("/api/months/{yearMonth}/checklist", {
    params: { path: { yearMonth } },
  });
  return unwrap(result);
}

export async function closeMonth(yearMonth: string): Promise<MonthState> {
  const result = await api.POST("/api/months/{yearMonth}/close", {
    params: { path: { yearMonth } },
  });
  return unwrap(result);
}

export async function addCoverageExemption(
  yearMonth: string,
  body: { accountId: number; reason?: string },
): Promise<void> {
  const result = await api.POST("/api/months/{yearMonth}/exemptions", {
    params: { path: { yearMonth } },
    body,
  });
  unwrapEmpty(result);
}

export async function fetchImportSessions(): Promise<ImportSession[]> {
  const result = await api.GET("/api/import-sessions");
  return unwrap(result);
}

export async function startImportSession(targetMonth?: string): Promise<ImportSession> {
  const result = await api.POST("/api/import-sessions", {
    body: targetMonth ? { targetMonth } : {},
  });
  return unwrap(result);
}

export async function endImportSession(sessionId: number): Promise<ImportSession> {
  const result = await api.POST("/api/import-sessions/{sessionId}/end", {
    params: { path: { sessionId } },
  });
  return unwrap(result);
}

export async function fetchEntries(query?: EntriesQuery): Promise<EntriesPage> {
  const result = await api.GET("/api/entries", query ? { params: { query } } : undefined);
  return unwrap(result);
}

export async function fetchEntry(entryId: number): Promise<EntryItem> {
  const result = await api.GET("/api/entries/{entryId}", {
    params: { path: { entryId } },
  });
  return unwrap(result);
}

export async function createManualEntry(body: ManualEntryInput): Promise<EntryItem> {
  const result = await api.POST("/api/entries", { body });
  return unwrap(result);
}

export async function fetchExtractionReviews(state?: ExtractionReviewState): Promise<ExtractionReview[]> {
  const result = await api.GET("/api/extraction-reviews", state ? { params: { query: { state } } } : undefined);
  return unwrap(result);
}

export async function updateExtractionReview(
  reviewId: number,
  body: ExtractionReviewUpdateInput,
): Promise<ExtractionReview> {
  const result = await api.PUT("/api/extraction-reviews/{reviewId}", {
    params: { path: { reviewId } },
    body,
  });
  return unwrap(result);
}

export async function discardExtractionReview(reviewId: number): Promise<ExtractionReview> {
  const result = await api.POST("/api/extraction-reviews/{reviewId}/discard", {
    params: { path: { reviewId } },
  });
  return unwrap(result);
}

export async function fetchLlmUsage(month?: string): Promise<LlmUsage> {
  const result = await api.GET("/api/llm/usage", month ? { params: { query: { month } } } : undefined);
  return unwrap(result);
}

export async function fetchSettings(): Promise<Settings> {
  const result = await api.GET("/api/settings");
  return unwrap(result);
}

export async function updateSettings(body: Settings): Promise<Settings> {
  const result = await api.PATCH("/api/settings", { body });
  return unwrap(result);
}

export async function fetchFixedDeposits(): Promise<FixedDeposit[]> {
  const result = await api.GET("/api/fixed-deposits");
  return unwrap(result);
}

export async function createFixedDeposit(body: FixedDepositInput): Promise<FixedDeposit> {
  const result = await api.POST("/api/fixed-deposits", { body });
  return unwrap(result);
}

export async function deleteFixedDeposit(fixedDepositId: number): Promise<void> {
  const result = await api.DELETE("/api/fixed-deposits/{fixedDepositId}", {
    params: { path: { fixedDepositId } },
  });
  unwrapEmpty(result);
}

export async function fetchInsurancePolicies(): Promise<InsurancePolicy[]> {
  const result = await api.GET("/api/insurance-policies");
  return unwrap(result);
}

export async function createInsurancePolicy(body: InsurancePolicyInput): Promise<InsurancePolicy> {
  const result = await api.POST("/api/insurance-policies", { body });
  return unwrap(result);
}

export async function deleteInsurancePolicy(policyId: number): Promise<void> {
  const result = await api.DELETE("/api/insurance-policies/{policyId}", {
    params: { path: { policyId } },
  });
  unwrapEmpty(result);
}

export async function fetchLoans(): Promise<Loan[]> {
  const result = await api.GET("/api/loans");
  return unwrap(result);
}

export async function createLoan(body: LoanInput): Promise<Loan> {
  const result = await api.POST("/api/loans", { body });
  return unwrap(result);
}

export async function deleteLoan(loanId: number): Promise<void> {
  const result = await api.DELETE("/api/loans/{loanId}", {
    params: { path: { loanId } },
  });
  unwrapEmpty(result);
}

export async function fetchValuations(accountId?: number): Promise<ValuationSnapshot[]> {
  const result = await api.GET("/api/valuations", accountId ? { params: { query: { accountId } } } : undefined);
  return unwrap(result);
}

export async function createManualValuation(body: ManualValuationInput): Promise<ValuationSnapshot> {
  const result = await api.POST("/api/valuations", { body });
  return unwrap(result);
}

export async function fetchNetWorth(asOf?: string): Promise<NetWorthSummary> {
  const result = await api.GET(
    "/api/net-worth",
    asOf ? { params: { query: { asOf } } } : undefined,
  );
  return unwrap(result);
}

export async function fetchInvestments(): Promise<InvestmentHolding[]> {
  const result = await api.GET("/api/investments");
  return unwrap(result);
}

export async function fetchInvestmentsOverview(): Promise<InvestmentsOverview> {
  const result = await api.GET("/api/investments/overview");
  return unwrap(result);
}

export async function setStockWalletAccount(accountId: number | null): Promise<StockWalletSummary> {
  const result = await api.PUT("/api/investments/wallet", {
    body: { accountId },
  });
  return unwrap(result);
}

export async function createCostAllocation(body: CostAllocationInput): Promise<InvestmentCostAllocation> {
  const result = await api.POST("/api/investments/cost-allocations", { body });
  return unwrap(result);
}

export async function bulkAllocateStockCost(body: BulkCostAllocationInput): Promise<InvestmentsOverview> {
  const result = await api.POST("/api/investments/cost-allocations/bulk", { body });
  return unwrap(result);
}

export async function deleteCostAllocation(allocationId: number): Promise<void> {
  const result = await api.DELETE("/api/investments/cost-allocations/{allocationId}", {
    params: { path: { allocationId } },
  });
  unwrapEmpty(result);
}

export async function updateInstrumentTags(
  instrumentId: number,
  body: InstrumentTagsInput,
): Promise<InvestmentHolding> {
  const result = await api.PATCH("/api/investments/{instrumentId}/tags", {
    params: { path: { instrumentId } },
    body,
  });
  return unwrap(result);
}

export async function fetchInvestmentDetail(instrumentId: number): Promise<InvestmentDetail> {
  const result = await api.GET("/api/investments/{instrumentId}", {
    params: { path: { instrumentId } },
  });
  return unwrap(result);
}

export async function fetchSips(instrumentId?: number): Promise<Sip[]> {
  const result = await api.GET("/api/sips", instrumentId ? { params: { query: { instrumentId } } } : undefined);
  return unwrap(result);
}

export async function createSip(body: SipInput): Promise<Sip> {
  const result = await api.POST("/api/sips", { body });
  return unwrap(result);
}

export async function updateSip(sipId: number, body: SipPatch): Promise<Sip> {
  const result = await api.PATCH("/api/sips/{sipId}", {
    params: { path: { sipId } },
    body,
  });
  return unwrap(result);
}

export async function deleteSip(sipId: number): Promise<void> {
  const result = await api.DELETE("/api/sips/{sipId}", {
    params: { path: { sipId } },
  });
  unwrapEmpty(result);
}

export async function askKbChat(body: KbChatRequest): Promise<KbChatResponse> {
  const result = await api.POST("/api/kb/chat", { body });
  return unwrap(result);
}
