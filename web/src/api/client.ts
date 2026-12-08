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
