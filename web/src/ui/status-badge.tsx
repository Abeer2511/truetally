import { AlertCircle, AlertTriangle, CheckCircle2, Info } from "lucide-react";
import { cn } from "@/lib/utils";

export type StatusTone = "ok" | "warn" | "down" | "info" | "neutral";

interface StatusBadgeProps {
  tone: StatusTone;
  label: string;
  showIcon?: boolean;
  className?: string;
}

const TONE_CLASSES: Record<StatusTone, string> = {
  ok: "bg-positive-soft text-positive",
  warn: "bg-warning-soft text-warning",
  down: "bg-destructive-soft text-destructive",
  info: "bg-info-soft text-info",
  neutral: "bg-surface-raised text-secondary-foreground",
};

function StatusIcon({ tone }: { tone: StatusTone }) {
  switch (tone) {
    case "ok":
      return <CheckCircle2 className="size-icon-sm shrink-0" strokeWidth={1.5} aria-hidden="true" />;
    case "warn":
      return <AlertTriangle className="size-icon-sm shrink-0" strokeWidth={1.5} aria-hidden="true" />;
    case "down":
      return <AlertCircle className="size-icon-sm shrink-0" strokeWidth={1.5} aria-hidden="true" />;
    default:
      return <Info className="size-icon-sm shrink-0" strokeWidth={1.5} aria-hidden="true" />;
  }
}

export function StatusBadge({ tone, label, showIcon, className }: StatusBadgeProps) {
  const renderIcon = showIcon ?? (tone === "ok" || tone === "warn" || tone === "down");

  return (
    <span
      className={cn(
        "inline-flex w-fit items-center gap-1 rounded-sm px-2 py-1 text-xs font-medium whitespace-nowrap",
        TONE_CLASSES[tone],
        className,
      )}
    >
      {renderIcon ? <StatusIcon tone={tone} /> : null}
      <span>{label}</span>
    </span>
  );
}
