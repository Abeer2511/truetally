import {
  ChevronLeft,
  ChevronRight,
  ChevronsLeft,
  ChevronsRight,
} from "lucide-react";
import { Button } from "./button";

interface TablePaginationProps {
  page: number;
  totalPages: number;
  isFetching?: boolean;
  onPageChange: (nextPage: number) => void;
  ariaLabel?: string;
}

export function buildVisiblePages(
  currentPage: number,
  totalPages: number,
): Array<number | "ellipsis-left" | "ellipsis-right"> {
  if (totalPages <= 7) {
    return Array.from({ length: totalPages }, (_, idx) => idx + 1);
  }
  const pages: Array<number | "ellipsis-left" | "ellipsis-right"> = [1];
  const windowStart = Math.max(2, currentPage - 1);
  const windowEnd = Math.min(totalPages - 1, currentPage + 1);
  if (windowStart > 2) {
    pages.push("ellipsis-left");
  }
  for (let p = windowStart; p <= windowEnd; p += 1) {
    pages.push(p);
  }
  if (windowEnd < totalPages - 1) {
    pages.push("ellipsis-right");
  }
  pages.push(totalPages);
  return pages;
}

export function TablePagination({
  page,
  totalPages,
  isFetching = false,
  onPageChange,
  ariaLabel = "Table pagination",
}: TablePaginationProps) {
  const visiblePages = buildVisiblePages(page, totalPages);

  return (
    <nav
      aria-label={ariaLabel}
      className="flex flex-wrap items-center justify-between gap-2 border-t border-border bg-surface-raised px-4 py-2 text-xs"
    >
      <span className="text-muted-foreground tabular-nums">
        Page {page} of {totalPages}
      </span>
      <div className="flex flex-wrap items-center gap-1">
        <Button
          type="button"
          variant="outline"
          size="xs"
          aria-label="First page"
          disabled={page <= 1 || isFetching}
          onClick={() => onPageChange(1)}
        >
          <ChevronsLeft className="size-icon-sm" aria-hidden="true" />
        </Button>
        <Button
          type="button"
          variant="outline"
          size="xs"
          aria-label="Previous page"
          disabled={page <= 1 || isFetching}
          onClick={() => onPageChange(Math.max(1, page - 1))}
        >
          <ChevronLeft className="size-icon-sm" aria-hidden="true" />
          <span>Prev</span>
        </Button>
        {visiblePages.map((item) =>
          typeof item === "number" ? (
            <Button
              key={item}
              type="button"
              variant={item === page ? "default" : "outline"}
              size="xs"
              aria-label={`Page ${item}`}
              aria-current={item === page ? "page" : undefined}
              disabled={isFetching}
              onClick={() => onPageChange(item)}
              className="tabular-nums"
            >
              {item}
            </Button>
          ) : (
            <span key={item} className="px-1 text-muted-foreground" aria-hidden="true">
              ...
            </span>
          ),
        )}
        <Button
          type="button"
          variant="outline"
          size="xs"
          aria-label="Next page"
          disabled={page >= totalPages || isFetching}
          onClick={() => onPageChange(Math.min(totalPages, page + 1))}
        >
          <span>Next</span>
          <ChevronRight className="size-icon-sm" aria-hidden="true" />
        </Button>
        <Button
          type="button"
          variant="outline"
          size="xs"
          aria-label="Last page"
          disabled={page >= totalPages || isFetching}
          onClick={() => onPageChange(totalPages)}
        >
          <ChevronsRight className="size-icon-sm" aria-hidden="true" />
        </Button>
      </div>
    </nav>
  );
}
