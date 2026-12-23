import type { ReactNode } from "react";
import { cn } from "@/lib/utils";

interface WidgetCardProps {
  id?: string;
  title?: ReactNode;
  subtitle?: ReactNode;
  status?: ReactNode;
  action?: ReactNode;
  noPadding?: boolean;
  dimmed?: boolean;
  as?: "section" | "article" | "div";
  ariaLabel?: string;
  ariaLabelledBy?: string;
  className?: string;
  children: ReactNode;
}

export function WidgetCard({
  id,
  title,
  subtitle,
  status,
  action,
  noPadding = false,
  dimmed = false,
  as: Component = "section",
  ariaLabel,
  ariaLabelledBy,
  className,
  children,
}: WidgetCardProps) {
  const hasHeader = title !== undefined || subtitle !== undefined || status !== undefined || action !== undefined;

  return (
    <Component
      id={id}
      data-slot="widget-card"
      aria-label={ariaLabel}
      aria-labelledby={ariaLabelledBy}
      className={cn(
        "tt-transition-action tt-glass-card rounded-lg border border-border",
        dimmed && "tt-focus-dim",
        className,
      )}
    >
      {hasHeader ? (
        <div
          className={cn(
            "flex flex-wrap items-start justify-between gap-3",
            noPadding ? "border-b border-border px-5 py-4" : "px-5 pt-5",
          )}
        >
          <div className="min-w-0 flex-1">
            {title !== undefined ? (
              <div className="flex flex-wrap items-center gap-2">
                {typeof title === "string" ? (
                  <h2 className="text-base font-medium text-foreground">{title}</h2>
                ) : (
                  title
                )}
                {status}
              </div>
            ) : (
              status
            )}
            {subtitle !== undefined ? (
              <p className="mt-1 text-xs text-muted-foreground">{subtitle}</p>
            ) : null}
          </div>
          {action !== undefined ? <div className="min-w-0 max-w-full">{action}</div> : null}
        </div>
      ) : null}
      <div className={cn(noPadding ? "" : hasHeader ? "p-5 pt-4" : "p-5")}>{children}</div>
    </Component>
  );
}
