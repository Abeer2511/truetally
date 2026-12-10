import { ArrowDown, ArrowUp, ArrowUpDown } from "lucide-react";
import { cn } from "@/lib/utils";

export type SortDirection = "asc" | "desc";

export function SortableHeader({
  label,
  active,
  direction,
  align = "left",
  onToggle,
}: {
  label: string;
  active: boolean;
  direction: SortDirection;
  align?: "left" | "right";
  onToggle: () => void;
}) {
  return (
    <button
      type="button"
      onClick={onToggle}
      aria-label={`Sort by ${label}`}
      className={cn(
        "tt-transition-action inline-flex items-center gap-1 font-medium outline-none hover:text-foreground focus-visible:text-foreground focus-visible:underline",
        align === "right" ? "ml-auto justify-end" : "",
        active ? "text-foreground" : "text-muted-foreground",
      )}
    >
      <span>{label}</span>
      {active ? (
        direction === "asc" ? (
          <ArrowUp className="size-icon-sm" strokeWidth={1.75} aria-hidden="true" />
        ) : (
          <ArrowDown className="size-icon-sm" strokeWidth={1.75} aria-hidden="true" />
        )
      ) : (
        <ArrowUpDown className="size-icon-sm opacity-60" strokeWidth={1.5} aria-hidden="true" />
      )}
    </button>
  );
}
