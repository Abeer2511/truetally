import type { ReactNode, TdHTMLAttributes, ThHTMLAttributes, HTMLAttributes } from "react";
import { cn } from "@/lib/utils";

interface DataTableProps {
  className?: string;
  tableClassName?: string;
  ariaLabel?: string;
  children: ReactNode;
}

export function DataTable({
  className,
  tableClassName,
  ariaLabel,
  children,
}: DataTableProps) {
  return (
    <div
      data-slot="data-table-wrapper"
      className={cn("tt-rubberband-scroll overflow-x-auto", className)}
    >
      <table
        aria-label={ariaLabel}
        className={cn("w-full border-collapse text-left text-sm", tableClassName)}
      >
        {children}
      </table>
    </div>
  );
}

export function DataTableHead({
  className,
  children,
}: {
  className?: string;
  children: ReactNode;
}) {
  return <thead className={cn("bg-card", className)}>{children}</thead>;
}

interface DataTableHeaderCellProps extends ThHTMLAttributes<HTMLTableCellElement> {
  align?: "left" | "right";
}

export function DataTableHeaderCell({
  align = "left",
  className,
  children,
  ...props
}: DataTableHeaderCellProps) {
  return (
    <th
      className={cn(
        "h-table-row-dense border-b border-border-strong pr-4 text-xs font-medium text-muted-foreground whitespace-nowrap last:pr-0",
        align === "right" ? "text-right" : "text-left",
        className,
      )}
      {...props}
    >
      {children}
    </th>
  );
}

export function DataTableBody({
  className,
  children,
}: {
  className?: string;
  children: ReactNode;
}) {
  return <tbody className={cn("divide-y divide-rule", className)}>{children}</tbody>;
}

interface DataTableRowProps extends HTMLAttributes<HTMLTableRowElement> {
  dense?: boolean;
  selected?: boolean;
  dimmed?: boolean;
  interactive?: boolean;
}

export function DataTableRow({
  dense = false,
  selected = false,
  dimmed = false,
  interactive = false,
  className,
  children,
  ...props
}: DataTableRowProps) {
  return (
    <tr
      data-selected={selected ? "true" : undefined}
      data-dimmed={dimmed ? "true" : undefined}
      className={cn(
        "tt-transition-action",
        dense ? "h-table-row-dense" : "h-table-row",
        selected
          ? "bg-primary-soft"
          : interactive
            ? "hover:bg-surface-raised focus-within:bg-surface-raised"
            : "",
        dimmed && "tt-focus-dim",
        className,
      )}
      {...props}
    >
      {children}
    </tr>
  );
}

interface DataTableCellProps extends TdHTMLAttributes<HTMLTableCellElement> {
  align?: "left" | "right";
  numeric?: boolean;
}

export function DataTableCell({
  align = "left",
  numeric = false,
  className,
  children,
  ...props
}: DataTableCellProps) {
  return (
    <td
      className={cn(
        "pr-4 py-2 align-middle last:pr-0",
        align === "right" || numeric ? "text-right tabular-nums" : "text-left",
        className,
      )}
      {...props}
    >
      {children}
    </td>
  );
}

export function DataTableEmptyRow({
  colSpan,
  children,
}: {
  colSpan: number;
  children: ReactNode;
}) {
  return (
    <tr>
      <td colSpan={colSpan} className="py-6 text-center text-sm text-muted-foreground">
        {children}
      </td>
    </tr>
  );
}
