import type { ReactNode } from "react";
import { AlertCircle, AlertTriangle } from "lucide-react";
import { cn } from "@/lib/utils";
import { Button } from "./button";

interface EmptyStateProps {
  title: string;
  description?: ReactNode;
  illustration?: ReactNode;
  action?: ReactNode;
  className?: string;
}

export function EmptyState({
  title,
  description,
  illustration,
  action,
  className,
}: EmptyStateProps) {
  return (
    <div
      data-slot="empty-state"
      className={cn(
        "flex flex-col items-start gap-2 rounded-lg border border-border bg-card p-5",
        illustration ? "sm:flex-row sm:items-center sm:gap-5" : "",
        className,
      )}
    >
      {illustration ? <div className="shrink-0">{illustration}</div> : null}
      <div className="min-w-0 flex-1">
        <p className="text-sm font-medium text-foreground">{title}</p>
        {description ? (
          <p className="mt-1 text-sm text-secondary-foreground">{description}</p>
        ) : null}
        {action ? <div className="mt-3">{action}</div> : null}
      </div>
    </div>
  );
}

interface ErrorStateProps {
  title?: string;
  message: ReactNode;
  onRetry?: () => void;
  retryLabel?: string;
  className?: string;
}

export function ErrorState({
  title = "Could not load this view",
  message,
  onRetry,
  retryLabel = "Retry",
  className,
}: ErrorStateProps) {
  return (
    <div
      data-slot="error-state"
      role="alert"
      className={cn(
        "flex flex-wrap items-start justify-between gap-3 rounded-lg border border-destructive bg-destructive-soft p-5 text-sm text-destructive",
        className,
      )}
    >
      <div className="flex min-w-0 flex-1 items-start gap-2">
        <AlertCircle className="mt-1 size-icon-sm shrink-0" strokeWidth={1.5} aria-hidden="true" />
        <div className="min-w-0 flex-1">
          <p className="font-medium">{title}</p>
          <p className="mt-1">{message}</p>
        </div>
      </div>
      {onRetry ? (
        <Button type="button" variant="outline" size="sm" onClick={onRetry}>
          {retryLabel}
        </Button>
      ) : null}
    </div>
  );
}

interface PartialStateProps {
  label: string;
  message: ReactNode;
  action?: ReactNode;
  className?: string;
}

export function PartialState({ label, message, action, className }: PartialStateProps) {
  return (
    <div
      data-slot="partial-state"
      className={cn(
        "flex flex-wrap items-start justify-between gap-3 rounded-lg border border-warning bg-warning-soft p-4 text-sm text-warning",
        className,
      )}
    >
      <div className="flex min-w-0 flex-1 items-start gap-2">
        <AlertTriangle className="mt-1 size-icon-sm shrink-0" strokeWidth={1.5} aria-hidden="true" />
        <div className="min-w-0 flex-1">
          <p className="font-medium">{label}</p>
          <p className="mt-1 text-xs">{message}</p>
        </div>
      </div>
      {action ? <div className="shrink-0">{action}</div> : null}
    </div>
  );
}

interface LoadingStateProps {
  label: string;
  className?: string;
}

/**
 * Plain calm loading notice with zero shimmer or looping pulse (docs/design-system.md).
 */
export function LoadingState({ label, className }: LoadingStateProps) {
  return (
    <div
      data-slot="loading-state"
      role="status"
      aria-live="polite"
      className={cn(
        "tt-paper flex flex-col gap-3 rounded-lg border border-border p-5 text-sm text-muted-foreground",
        className,
      )}
    >
      <span>{label}</span>
      <span className="flex flex-col gap-2" aria-hidden="true">
        <span className="tt-skeleton-bar w-full" />
        <span className="tt-skeleton-bar w-2/3" />
        <span className="tt-skeleton-bar w-1/3" />
      </span>
    </div>
  );
}
