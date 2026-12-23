import { useEffect, useState, type ReactNode } from "react";
import { createPortal } from "react-dom";
import { AnimatePresence, motion, useReducedMotion } from "motion/react";
import { AlertCircle, CheckCircle2, Info, X } from "lucide-react";
import { cn } from "@/lib/utils";
import { Button } from "./button";
import { TT_DURATION_DISCLOSURE_S, TT_EASE } from "./motion-tokens";

export type ToastTone = "positive" | "destructive" | "info";

export interface StatusToastBannerProps {
  message: string | null;
  tone?: ToastTone;
  onDismiss: () => void;
  actions?: ReactNode;
  autoHideMs?: number;
  className?: string;
}

export function StatusToastBanner({
  message,
  tone = "positive",
  onDismiss,
  actions,
  autoHideMs,
  className,
}: StatusToastBannerProps) {
  const reducedMotion = useReducedMotion();
  const [paused, setPaused] = useState(false);

  const effectiveAutoHideMs =
    autoHideMs !== undefined
      ? autoHideMs
      : tone === "destructive"
        ? 0
        : actions
          ? 7000
          : 4500;

  useEffect(() => {
    if (!message || effectiveAutoHideMs <= 0 || paused) {
      return;
    }

    const timer = window.setTimeout(() => {
      onDismiss();
    }, effectiveAutoHideMs);

    return () => {
      window.clearTimeout(timer);
    };
  }, [message, effectiveAutoHideMs, paused, onDismiss]);

  useEffect(() => {
    setPaused(false);
  }, [message, tone]);

  const role = tone === "destructive" ? "alert" : "status";

  const toneClasses =
    tone === "destructive"
      ? "border-destructive/40 bg-destructive-soft text-destructive"
      : tone === "info"
        ? "border-primary/40 bg-primary-soft text-primary"
        : "border-positive/40 bg-positive-soft text-positive";

  const progressColorClass =
    tone === "destructive"
      ? "bg-destructive"
      : tone === "info"
        ? "bg-primary"
        : "bg-positive";

  const node = (
    <div className="pointer-events-none fixed inset-x-0 top-4 z-50 flex justify-center px-4">
      <AnimatePresence>
        {message ? (
          <motion.div
            key="tt-status-toast"
            role={role}
            aria-live={tone === "destructive" ? "assertive" : "polite"}
            initial={reducedMotion ? false : { opacity: 0, y: -14, scale: 0.985 }}
            animate={{ opacity: 1, y: 0, scale: 1 }}
            exit={
              reducedMotion
                ? { opacity: 0, transition: { duration: 0 } }
                : { opacity: 0, y: -10, scale: 0.985 }
            }
            transition={{ duration: reducedMotion ? 0 : TT_DURATION_DISCLOSURE_S, ease: TT_EASE }}
            onMouseEnter={() => setPaused(true)}
            onMouseLeave={() => setPaused(false)}
            onFocus={() => setPaused(true)}
            onBlur={(event) => {
              if (!event.currentTarget.contains(event.relatedTarget)) {
                setPaused(false);
              }
            }}
            className={cn(
              "pointer-events-auto tt-glass-strong flex w-full max-w-2xl flex-col overflow-hidden rounded-xl border text-sm",
              toneClasses,
              className,
            )}
          >
            <div className="flex flex-wrap items-center justify-between gap-3 px-4 py-3">
              <div className="flex min-w-0 flex-1 items-center gap-2">
                {tone === "destructive" ? (
                  <AlertCircle className="size-icon-sm shrink-0" strokeWidth={1.5} aria-hidden="true" />
                ) : tone === "info" ? (
                  <Info className="size-icon-sm shrink-0" strokeWidth={1.5} aria-hidden="true" />
                ) : (
                  <CheckCircle2 className="size-icon-sm shrink-0" strokeWidth={1.5} aria-hidden="true" />
                )}
                <p className="min-w-0 flex-1 break-words font-medium text-foreground">
                  {message}
                </p>
              </div>

              <div className="flex shrink-0 flex-wrap items-center gap-2">
                {actions}
                <Button
                  type="button"
                  size="icon-sm"
                  variant="ghost"
                  aria-label="Dismiss notification"
                  onClick={onDismiss}
                  className="text-foreground hover:bg-card"
                >
                  <X className="size-icon-sm" strokeWidth={1.5} aria-hidden="true" />
                </Button>
              </div>
            </div>

            {effectiveAutoHideMs > 0 && !reducedMotion && !paused ? (
              <motion.div
                key={`bar-${message}`}
                initial={{ scaleX: 1 }}
                animate={{ scaleX: 0 }}
                transition={{ duration: effectiveAutoHideMs / 1000, ease: "linear" }}
                style={{ transformOrigin: "0% 50%" }}
                className={cn("h-1 w-full opacity-40", progressColorClass)}
              />
            ) : null}
          </motion.div>
        ) : null}
      </AnimatePresence>
    </div>
  );

  if (typeof document !== "undefined" && document.body) {
    return createPortal(node, document.body);
  }

  return node;
}
