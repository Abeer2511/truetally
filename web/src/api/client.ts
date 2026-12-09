import createClient from "openapi-fetch";
import type { components, paths } from "./schema";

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
export type ImportResult = components["schemas"]["ImportResult"];
export type LineItem = components["schemas"]["Line"];
export type LineRef = components["schemas"]["LineRef"];
export type LabelInput = components["schemas"]["LabelInput"];
export type SplitItem = components["schemas"]["Split"];
export type EntryItem = components["schemas"]["Entry"];
export type MonthlySpending = components["schemas"]["MonthlySpending"];
export type SpendingTrendPoint = components["schemas"]["SpendingTrendPoint"];

export type LinesPage = NonNullable<
  paths["/api/lines"]["get"]["responses"]["200"]["content"]["application/json"]
>;

export type LinesQuery = NonNullable<
  paths["/api/lines"]["get"]["parameters"]["query"]
>;

export type CommitImportInput = NonNullable<
  paths["/api/documents/{documentId}/commit"]["post"]["requestBody"]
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

function toApiError(response: Response, error: unknown): ApiError {
  if (isProblem(error)) {
    const message = error.detail ?? error.title;
    const apiError = new ApiError(response.status, message, error.code, error);
    if (apiError.isLocked) {
      notifySessionLocked();
    }
    return apiError;
  }

  const fallbackCode = response.status === 401 ? "locked" : "request_failed";
  const apiError = new ApiError(
    response.status,
    `Request failed with status ${response.status}.`,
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
    throw new ApiError(result.response.status, "Unexpected empty API response.", "empty_response");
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

export async function fetchCategories(): Promise<Category[]> {
  const result = await api.GET("/api/categories");
  return unwrap(result);
}

export async function fetchDocuments(status?: DocumentItem["status"]): Promise<DocumentItem[]> {
  const result = await api.GET("/api/documents", status ? { params: { query: { status } } } : undefined);
  return unwrap(result);
}

export async function uploadDocuments(files: File[]): Promise<UploadResult[]> {
  const formData = new FormData();
  for (const file of files) {
    formData.append("files", file);
  }

  const result = await api.POST("/api/documents", {
    body: { files: files as unknown as string[] },
    bodySerializer: () => formData,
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
): Promise<{ updated: number }> {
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

export async function fetchSpendingTrend(
  from: string,
  to: string,
): Promise<SpendingTrendPoint[]> {
  const result = await api.GET("/api/analytics/spending/trend", {
    params: { query: { from, to } },
  });
  return unwrap(result);
}
