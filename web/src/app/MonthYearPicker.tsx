import { useEffect, useRef, useState } from "react";
import { Calendar, ChevronDown, ChevronLeft, ChevronRight } from "lucide-react";
import {
  formatYearMonthLabel,
  getCurrentYearMonth,
  shiftYearMonth,
} from "@/lib/dates";
import { cn } from "@/lib/utils";
import { Button } from "@/ui/button";

const MONTH_LABELS = [
  "Jan",
  "Feb",
  "Mar",
  "Apr",
  "May",
  "Jun",
  "Jul",
  "Aug",
  "Sep",
  "Oct",
  "Nov",
  "Dec",
] as const;

interface MonthYearPickerProps {
  value: string;
  onChange: (yearMonth: string) => void;
}

function parseYearMonth(value: string): { year: number; month: number } {
  const match = /^(\d{4})-(0[1-9]|1[0-2])$/.exec(value);
  if (!match) {
    const fallback = getCurrentYearMonth();
    const [y, m] = fallback.split("-");
    return { year: Number(y), month: Number(m) };
  }

  return { year: Number(match[1]), month: Number(match[2]) };
}

export function MonthYearPicker({ value, onChange }: MonthYearPickerProps) {
  const { year: selectedYear, month: selectedMonth } = parseYearMonth(value);
  const currentYm = getCurrentYearMonth();

  const [open, setOpen] = useState(false);
  const [displayYear, setDisplayYear] = useState(selectedYear);

  const containerRef = useRef<HTMLDivElement | null>(null);
  const triggerRef = useRef<HTMLButtonElement | null>(null);

  useEffect(() => {
    setDisplayYear(selectedYear);
  }, [selectedYear]);

  useEffect(() => {
    if (!open) {
      return;
    }

    function handlePointerDown(event: MouseEvent) {
      if (containerRef.current && !containerRef.current.contains(event.target as Node)) {
        setOpen(false);
      }
    }

    function handleKeyDown(event: KeyboardEvent) {
      if (event.key === "Escape") {
        setOpen(false);
        triggerRef.current?.focus();
      }
    }

    document.addEventListener("mousedown", handlePointerDown);
    window.addEventListener("keydown", handleKeyDown);
    return () => {
      document.removeEventListener("mousedown", handlePointerDown);
      window.removeEventListener("keydown", handleKeyDown);
    };
  }, [open]);

  function selectMonth(monthNumber: number) {
    const formattedMonth = String(monthNumber).padStart(2, "0");
    onChange(`${displayYear}-${formattedMonth}`);
    setOpen(false);
    triggerRef.current?.focus();
  }

  return (
    <div ref={containerRef} className="relative flex items-center gap-1" role="group" aria-label="Month picker">
      <Button
        type="button"
        variant="outline"
        size="icon"
        aria-label="Previous month"
        onClick={() => onChange(shiftYearMonth(value, -1))}
      >
        <ChevronLeft className="size-icon-sm" strokeWidth={1.5} aria-hidden="true" />
      </Button>

      <Button
        ref={triggerRef}
        type="button"
        variant="outline"
        aria-label="Selected month"
        aria-expanded={open}
        aria-haspopup="dialog"
        onClick={() => {
          setDisplayYear(selectedYear);
          setOpen((prev) => !prev);
        }}
        className="min-w-0 gap-2 px-3 font-medium"
      >
        <Calendar className="size-icon-sm text-muted-foreground" strokeWidth={1.5} aria-hidden="true" />
        <span className="tabular-nums">{formatYearMonthLabel(value)}</span>
        <ChevronDown className="size-icon-sm text-muted-foreground" strokeWidth={1.5} aria-hidden="true" />
      </Button>

      <Button
        type="button"
        variant="outline"
        size="icon"
        aria-label="Next month"
        onClick={() => onChange(shiftYearMonth(value, 1))}
      >
        <ChevronRight className="size-icon-sm" strokeWidth={1.5} aria-hidden="true" />
      </Button>

      {open ? (
        <div
          role="dialog"
          aria-label="Choose month and year"
          className="tt-transition-disclosure absolute top-full left-0 z-30 mt-2 w-sidebar rounded-lg border border-border bg-card p-4"
        >
          <div className="flex items-center justify-between gap-2">
            <Button
              type="button"
              variant="ghost"
              size="icon-sm"
              aria-label="Previous year"
              onClick={() => setDisplayYear((prev) => prev - 1)}
            >
              <ChevronLeft className="size-icon-sm" strokeWidth={1.5} aria-hidden="true" />
            </Button>

            <span className="text-sm font-medium text-foreground tabular-nums" aria-live="polite">
              {displayYear}
            </span>

            <Button
              type="button"
              variant="ghost"
              size="icon-sm"
              aria-label="Next year"
              onClick={() => setDisplayYear((prev) => prev + 1)}
            >
              <ChevronRight className="size-icon-sm" strokeWidth={1.5} aria-hidden="true" />
            </Button>
          </div>

          <div className="mt-3 grid grid-cols-3 gap-2">
            {MONTH_LABELS.map((label, index) => {
              const monthNum = index + 1;
              const ym = `${displayYear}-${String(monthNum).padStart(2, "0")}`;
              const isSelected = displayYear === selectedYear && monthNum === selectedMonth;
              const isCurrentMonth = ym === currentYm;

              return (
                <button
                  key={label}
                  type="button"
                  aria-label={`${label} ${displayYear}`}
                  aria-pressed={isSelected}
                  onClick={() => selectMonth(monthNum)}
                  className={cn(
                    "tt-transition-action h-8 rounded-md border text-xs font-medium outline-none focus-visible:ring-2 focus-visible:ring-primary/30",
                    isSelected
                      ? "border-primary bg-primary text-primary-foreground"
                      : isCurrentMonth
                        ? "border-border bg-primary-soft text-primary hover:bg-surface-raised"
                        : "border-transparent bg-surface-raised text-foreground hover:border-border",
                  )}
                >
                  {label}
                </button>
              );
            })}
          </div>
        </div>
      ) : null}
    </div>
  );
}
