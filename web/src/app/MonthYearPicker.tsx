import { useEffect, useMemo, useRef, useState } from "react";
import { Calendar, Check, ChevronDown, ChevronLeft, ChevronRight } from "lucide-react";
import {
  formatYearMonthLabel,
  getCurrentYearMonth,
  shiftYearMonth,
} from "@/lib/dates";
import { cn } from "@/lib/utils";
import { Button } from "@/ui/button";
import { DisclosurePanel } from "@/ui/disclosure-panel";
import { buildTrailingMonths } from "./MonthContext";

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

type MonthYearPickerProps =
  | {
      mode?: "single";
      value: string;
      onChange: (yearMonth: string) => void;
      values?: never;
      onChangeMany?: never;
      ariaLabel?: string;
    }
  | {
      mode: "multi";
      values: string[];
      onChangeMany: (yearMonths: string[]) => void;
      value?: never;
      onChange?: never;
      ariaLabel?: string;
    };

function parseYearMonth(value: string): { year: number; month: number } {
  const match = /^(\d{4})-(0[1-9]|1[0-2])$/.exec(value);
  if (!match) {
    const fallback = getCurrentYearMonth();
    const [y, m] = fallback.split("-");
    return { year: Number(y), month: Number(m) };
  }

  return { year: Number(match[1]), month: Number(match[2]) };
}

function sameMonthList(a: string[], b: string[]): boolean {
  if (a.length !== b.length) {
    return false;
  }
  for (let i = 0; i < a.length; i += 1) {
    if (a[i] !== b[i]) {
      return false;
    }
  }
  return true;
}

export function MonthYearPicker(props: MonthYearPickerProps) {
  const isMulti = props.mode === "multi";
  const currentYm = getCurrentYearMonth();

  const selectedMonths = useMemo(() => {
    if (!isMulti) {
      return [props.value];
    }
    const sorted = Array.from(new Set(props.values)).sort();
    return sorted.length > 0 ? sorted : [currentYm];
  }, [isMulti, props, currentYm]);

  const anchorMonth = selectedMonths[selectedMonths.length - 1] ?? currentYm;
  const { year: anchorYear } = parseYearMonth(anchorMonth);

  const [open, setOpen] = useState(false);
  const [displayYear, setDisplayYear] = useState(anchorYear);

  const containerRef = useRef<HTMLDivElement | null>(null);
  const triggerRef = useRef<HTMLButtonElement | null>(null);

  const presets = useMemo(
    () => [
      { id: "this_month", label: "This month", months: [currentYm] },
      { id: "last_3", label: "Last 3 months", months: buildTrailingMonths(currentYm, 3) },
      { id: "last_6", label: "Last 6 months", months: buildTrailingMonths(currentYm, 6) },
      { id: "last_12", label: "Last year", months: buildTrailingMonths(currentYm, 12) },
    ],
    [currentYm],
  );

  useEffect(() => {
    setDisplayYear(anchorYear);
  }, [anchorYear]);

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

  function handleStep(delta: number) {
    if (!isMulti) {
      props.onChange(shiftYearMonth(props.value, delta));
      return;
    }
    props.onChangeMany(selectedMonths.map((m) => shiftYearMonth(m, delta)));
  }

  function handleSelectMonth(monthNumber: number) {
    const ym = `${displayYear}-${String(monthNumber).padStart(2, "0")}`;
    if (!isMulti) {
      props.onChange(ym);
      setOpen(false);
      triggerRef.current?.focus();
      return;
    }

    const exists = selectedMonths.includes(ym);
    if (exists && selectedMonths.length === 1) {
      return;
    }
    const next = exists
      ? selectedMonths.filter((m) => m !== ym)
      : [...selectedMonths, ym].sort();
    props.onChangeMany(next);
  }

  const buttonLabel = useMemo(() => {
    if (selectedMonths.length === 1) {
      return formatYearMonthLabel(selectedMonths[0]);
    }
    const matchingPreset = presets.find((p) => sameMonthList(p.months, selectedMonths));
    if (matchingPreset) {
      return matchingPreset.label;
    }
    if (selectedMonths.length === 2) {
      return selectedMonths.map((m) => formatYearMonthLabel(m)).join(", ");
    }
    return `${selectedMonths.length} months selected`;
  }, [selectedMonths, presets]);

  return (
    <div ref={containerRef} className="relative flex items-center gap-1" role="group" aria-label="Month picker">
      <Button
        type="button"
        variant="outline"
        size="icon"
        aria-label="Previous month"
        onClick={() => handleStep(-1)}
      >
        <ChevronLeft className="size-icon-sm" strokeWidth={1.5} aria-hidden="true" />
      </Button>

      <Button
        ref={triggerRef}
        type="button"
        variant="outline"
        aria-label={props.ariaLabel ?? "Selected month"}
        aria-expanded={open}
        aria-haspopup="dialog"
        onClick={() => {
          setDisplayYear(anchorYear);
          setOpen((prev) => !prev);
        }}
        className="min-w-0 gap-2 px-3 font-medium"
      >
        <Calendar className="size-icon-sm text-muted-foreground" strokeWidth={1.5} aria-hidden="true" />
        <span className="tabular-nums">{buttonLabel}</span>
        <ChevronDown className="size-icon-sm text-muted-foreground" strokeWidth={1.5} aria-hidden="true" />
      </Button>

      <Button
        type="button"
        variant="outline"
        size="icon"
        aria-label="Next month"
        onClick={() => handleStep(1)}
      >
        <ChevronRight className="size-icon-sm" strokeWidth={1.5} aria-hidden="true" />
      </Button>

      <DisclosurePanel
        open={open}
        className="absolute top-full right-0 z-30 mt-2 w-sidebar rounded-lg border border-border bg-card p-4 sm:right-auto sm:left-0"
      >
        <div role="dialog" aria-label="Choose month and year">
          {isMulti ? (
            <div className="mb-3 flex flex-col gap-1.5 border-b border-border pb-3">
              <span className="text-xs font-medium text-secondary-foreground">Quick ranges</span>
              <div className="grid grid-cols-2 gap-1.5">
                {presets.map((preset) => {
                  const active = sameMonthList(preset.months, selectedMonths);
                  return (
                    <button
                      key={preset.id}
                      type="button"
                      onClick={() => {
                        props.onChangeMany(preset.months);
                        setOpen(false);
                        triggerRef.current?.focus();
                      }}
                      className={cn(
                        "tt-transition-action rounded-md border px-2 py-1.5 text-left text-xs font-medium outline-none focus-visible:ring-2 focus-visible:ring-primary/30",
                        active
                          ? "border-primary bg-primary-soft text-primary"
                          : "border-border bg-background text-foreground hover:bg-surface-raised",
                      )}
                    >
                      {preset.label}
                    </button>
                  );
                })}
              </div>
            </div>
          ) : null}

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
              const isSelected = selectedMonths.includes(ym);
              const isCurrentMonth = ym === currentYm;

              return (
                <button
                  key={label}
                  type="button"
                  aria-label={`${label} ${displayYear}`}
                  aria-pressed={isSelected}
                  onClick={() => handleSelectMonth(monthNum)}
                  className={cn(
                    "tt-transition-action flex h-8 items-center justify-center gap-1 rounded-md border text-xs font-medium outline-none focus-visible:ring-2 focus-visible:ring-primary/30",
                    isSelected
                      ? "border-primary bg-primary text-primary-foreground"
                      : isCurrentMonth
                        ? "border-border bg-primary-soft text-primary hover:bg-surface-raised"
                        : "border-transparent bg-surface-raised text-foreground hover:border-border",
                  )}
                >
                  {isMulti && isSelected ? (
                    <Check className="size-icon-sm" strokeWidth={2} aria-hidden="true" />
                  ) : null}
                  <span>{label}</span>
                </button>
              );
            })}
          </div>

          {isMulti ? (
            <div className="mt-3 flex items-center justify-between border-t border-border pt-2.5 text-xs">
              <span className="text-muted-foreground tabular-nums">
                {selectedMonths.length} month{selectedMonths.length === 1 ? "" : "s"}
              </span>
              <Button
                type="button"
                size="sm"
                onClick={() => {
                  setOpen(false);
                  triggerRef.current?.focus();
                }}
              >
                Done
              </Button>
            </div>
          ) : null}
        </div>
      </DisclosurePanel>
    </div>
  );
}
