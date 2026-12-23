import { useEffect, useMemo, useState } from "react";
import { WrapText } from "lucide-react";
import type { ExtractionReviewPageText } from "@/api/client";
import { cn } from "@/lib/utils";
import { Button } from "./button";
import { CopyButton } from "./copy-button";

export interface SourcePagesViewerProps {
  pages: ExtractionReviewPageText[];
  title?: string;
  emptyMessage?: string;
  className?: string;
}

function formatPagesForCopy(pages: ExtractionReviewPageText[]): string {
  return pages
    .map((page) => `=== PAGE ${page.pageNumber} ===\n${page.lines.join("\n")}`)
    .join("\n\n");
}

export function SourcePagesViewer({
  pages,
  title = "Source pages sent for parsing",
  emptyMessage = "No extracted page text stored for this file.",
  className,
}: SourcePagesViewerProps) {
  const [selectedPage, setSelectedPage] = useState<number | "all">(
    () => pages[0]?.pageNumber ?? "all",
  );
  const [wrapLines, setWrapLines] = useState(true);

  useEffect(() => {
    if (pages.length === 0) {
      setSelectedPage("all");
      return;
    }
    setSelectedPage((prev) => {
      if (prev === "all") {
        return pages.length === 1 ? pages[0].pageNumber : "all";
      }
      return pages.some((p) => p.pageNumber === prev) ? prev : pages[0].pageNumber;
    });
  }, [pages]);

  const visiblePages = useMemo(() => {
    if (selectedPage === "all" || pages.length <= 1) {
      return pages;
    }
    const found = pages.find((p) => p.pageNumber === selectedPage);
    return found ? [found] : pages;
  }, [pages, selectedPage]);

  const copyPayload = useMemo(() => formatPagesForCopy(visiblePages), [visiblePages]);

  return (
    <div
      className={cn(
        "flex min-w-0 max-w-full flex-col gap-2 overflow-hidden rounded-lg border border-border bg-card p-3",
        className,
      )}
    >
      <div className="flex flex-wrap items-center justify-between gap-2">
        <div className="flex min-w-0 items-center gap-2">
          <h3 className="text-xs font-medium text-secondary-foreground">{title}</h3>
          {pages.length > 0 ? (
            <span className="text-xs tabular-nums text-muted-foreground">
              ({pages.length} {pages.length === 1 ? "page" : "pages"})
            </span>
          ) : null}
        </div>

        <div className="flex flex-wrap items-center gap-2">
          {pages.length > 0 ? (
            <>
              <Button
                type="button"
                size="xs"
                variant="outline"
                aria-pressed={!wrapLines}
                onClick={() => setWrapLines((prev) => !prev)}
                title="Toggle wrapped lines vs horizontal column scrolling"
              >
                <WrapText className="size-icon-sm" strokeWidth={1.5} aria-hidden="true" />
                <span>{wrapLines ? "Wrap" : "Columns"}</span>
              </Button>
              <CopyButton
                value={copyPayload}
                label={selectedPage === "all" && pages.length > 1 ? "Copy all pages" : "Copy page"}
                ariaLabel={
                  selectedPage === "all" && pages.length > 1
                    ? "Copy all extracted page text"
                    : "Copy visible page text"
                }
              />
            </>
          ) : null}
        </div>
      </div>

      {pages.length > 1 ? (
        <div
          className="flex flex-wrap items-center gap-1"
          role="group"
          aria-label="Filter source pages"
        >
          {pages.map((page) => {
            const active = selectedPage === page.pageNumber;
            return (
              <button
                key={page.pageNumber}
                type="button"
                aria-pressed={active}
                onClick={() => setSelectedPage(page.pageNumber)}
                className={cn(
                  "tt-transition-action rounded-sm border px-2 py-1 text-xs font-medium tabular-nums",
                  active
                    ? "border-primary bg-primary-soft text-foreground"
                    : "border-border bg-surface-raised text-secondary-foreground hover:text-foreground",
                )}
              >
                Page {page.pageNumber}
              </button>
            );
          })}
          <button
            type="button"
            aria-pressed={selectedPage === "all"}
            onClick={() => setSelectedPage("all")}
            className={cn(
              "tt-transition-action rounded-sm border px-2 py-1 text-xs font-medium",
              selectedPage === "all"
                ? "border-primary bg-primary-soft text-foreground"
                : "border-border bg-surface-raised text-secondary-foreground hover:text-foreground",
            )}
          >
            All
          </button>
        </div>
      ) : null}

      <div
        className="tt-rubberband-scroll min-w-0 max-w-full max-h-scroll-md overflow-y-auto overflow-x-auto rounded-md border border-border bg-surface-raised p-3 text-xs text-foreground"
        tabIndex={0}
        aria-label="Extracted source document text"
      >
        {visiblePages.length === 0 ? (
          <p className="text-muted-foreground">{emptyMessage}</p>
        ) : (
          <div className="flex min-w-0 flex-col gap-3">
            {visiblePages.map((page) => (
              <div key={page.pageNumber} className="min-w-0">
                <p className="text-xs font-medium text-muted-foreground tabular-nums">
                  Page {page.pageNumber} · {page.lines.length}{" "}
                  {page.lines.length === 1 ? "line" : "lines"}
                </p>
                <pre
                  className={cn(
                    "mt-1 font-mono text-xs leading-relaxed text-foreground",
                    wrapLines
                      ? "max-w-full whitespace-pre-wrap break-all [overflow-wrap:anywhere]"
                      : "whitespace-pre",
                  )}
                >
                  {page.lines.join("\n")}
                </pre>
              </div>
            ))}
          </div>
        )}
      </div>
    </div>
  );
}
