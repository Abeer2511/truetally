import { useId } from "react";
import { LayoutGroup, motion, useReducedMotion } from "motion/react";
import { cn } from "@/lib/utils";
import { TT_DURATION_DISCLOSURE_S, TT_EASE } from "./motion-tokens";

export interface SegmentedTabOption<T extends string> {
  id: T;
  label: string;
  count?: number | null;
}

export interface SegmentedTabsProps<T extends string> {
  options: ReadonlyArray<SegmentedTabOption<T>>;
  value: T;
  onChange: (value: T) => void;
  ariaLabel: string;
  role?: "tablist" | "group";
  variant?: "surface" | "ink";
  size?: "sm" | "md";
  className?: string;
}

export function SegmentedTabs<T extends string>({
  options,
  value,
  onChange,
  ariaLabel,
  role = "group",
  variant = "surface",
  size = "sm",
  className,
}: SegmentedTabsProps<T>) {
  const layoutGroupId = useId();
  const reducedMotion = useReducedMotion();

  const containerClasses =
    variant === "ink"
      ? "border-ink-card-border bg-ink-card-raised"
      : "border-border bg-surface-raised";

  return (
    <LayoutGroup id={layoutGroupId}>
      <div
        role={role}
        aria-label={ariaLabel}
        className={cn(
          "inline-flex max-w-full flex-wrap items-center gap-1 rounded-lg border p-1",
          containerClasses,
          className,
        )}
      >
        {options.map((opt) => {
          const isActive = opt.id === value;
          const activeColor =
            variant === "ink"
              ? "text-foreground"
              : "text-foreground";
          const inactiveColor =
            variant === "ink"
              ? "text-ink-card-muted hover:text-ink-card-foreground"
              : "text-secondary-foreground hover:text-foreground";

          return (
            <button
              key={opt.id}
              type="button"
              role={role === "tablist" ? "tab" : undefined}
              aria-selected={role === "tablist" ? isActive : undefined}
              aria-pressed={role === "group" ? isActive : undefined}
              onClick={() => onChange(opt.id)}
              className={cn(
                "relative inline-flex shrink-0 items-center gap-1 rounded-md font-medium whitespace-nowrap outline-none focus-visible:ring-2 focus-visible:ring-primary/30",
                size === "md" ? "px-3 py-1 text-sm" : "px-2 py-1 text-xs",
                isActive ? activeColor : inactiveColor,
              )}
            >
              {isActive ? (
                <motion.span
                  layoutId="tt-segmented-pill"
                  aria-hidden="true"
                  transition={
                    reducedMotion
                      ? { duration: 0 }
                      : { duration: TT_DURATION_DISCLOSURE_S, ease: TT_EASE }
                  }
                  className="absolute inset-0 rounded-md bg-card"
                />
              ) : null}
              <span className="relative z-10">{opt.label}</span>
              {opt.count !== null && opt.count !== undefined ? (
                <span className="relative z-10 tabular-nums text-xs text-muted-foreground">
                  ({opt.count})
                </span>
              ) : null}
            </button>
          );
        })}
      </div>
    </LayoutGroup>
  );
}
