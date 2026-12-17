import { useState } from "react";
import { FileText, Info } from "lucide-react";

export function LineSourceInfo({
  sourceDocumentId,
  sourceFilename,
  onOpenPreview,
}: {
  sourceDocumentId: number | null | undefined;
  sourceFilename: string | null | undefined;
  onOpenPreview: () => void;
}) {
  const [open, setOpen] = useState(false);

  if (sourceDocumentId === null || sourceDocumentId === undefined || !sourceFilename) {
    return null;
  }

  return (
    <div
      className="relative inline-flex items-center"
      onMouseEnter={() => setOpen(true)}
      onMouseLeave={() => setOpen(false)}
      onBlur={(event) => {
        if (!event.currentTarget.contains(event.relatedTarget)) {
          setOpen(false);
        }
      }}
    >
      <button
        type="button"
        aria-label={`Source document info for ${sourceFilename}`}
        aria-expanded={open}
        onFocus={() => setOpen(true)}
        onClick={() => setOpen((prev) => !prev)}
        className="inline-flex size-nav-row items-center justify-center rounded-md text-muted-foreground hover:bg-surface-raised hover:text-foreground"
      >
        <Info className="size-icon-sm" aria-hidden="true" />
      </button>

      {open ? (
        <div
          role="tooltip"
          className="absolute right-full top-1/2 z-40 -translate-y-1/2 pr-2"
        >
          <button
            type="button"
            title={`Open import preview for ${sourceFilename}`}
            onClick={() => {
              setOpen(false);
              onOpenPreview();
            }}
            className="flex items-center gap-2 whitespace-nowrap rounded-md border border-border bg-card px-3 py-1 text-xs font-medium text-primary hover:bg-primary-soft"
          >
            <FileText className="size-icon-sm shrink-0" aria-hidden="true" />
            <span>{sourceFilename}</span>
          </button>
        </div>
      ) : null}
    </div>
  );
}
