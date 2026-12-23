import { useEffect, useId, useRef, type ReactNode, type RefObject } from "react";
import { createPortal } from "react-dom";
import { AnimatePresence, motion, useReducedMotion } from "motion/react";
import { X } from "lucide-react";
import { cn } from "@/lib/utils";
import { Button } from "./button";
import { TT_DURATION_DISCLOSURE_S, TT_EASE } from "./motion-tokens";

interface OverlayBaseProps {
  open: boolean;
  onClose: () => void;
  title: ReactNode;
  description?: ReactNode;
  headerAction?: ReactNode;
  footer?: ReactNode;
  returnFocusRef?: RefObject<HTMLElement | null>;
  initialFocusRef?: RefObject<HTMLElement | null>;
  closeLabel?: string;
  className?: string;
  children: ReactNode;
}

function useOverlayFocusAndEscape(
  open: boolean,
  onClose: () => void,
  returnFocusRef?: RefObject<HTMLElement | null>,
  initialFocusRef?: RefObject<HTMLElement | null>,
  fallbackCloseRef?: RefObject<HTMLButtonElement | null>,
) {
  const onCloseRef = useRef(onClose);
  const previousFocusRef = useRef<HTMLElement | null>(null);

  useEffect(() => {
    onCloseRef.current = onClose;
  }, [onClose]);

  useEffect(() => {
    if (!open) {
      return;
    }

    previousFocusRef.current =
      document.activeElement instanceof HTMLElement ? document.activeElement : null;

    const focusTarget = initialFocusRef?.current ?? fallbackCloseRef?.current;
    focusTarget?.focus();

    function handleKeyDown(event: KeyboardEvent) {
      if (event.key === "Escape") {
        event.preventDefault();
        onCloseRef.current();
      }
    }

    window.addEventListener("keydown", handleKeyDown);
    return () => {
      window.removeEventListener("keydown", handleKeyDown);
      const restoreTarget = returnFocusRef?.current ?? previousFocusRef.current;
      restoreTarget?.focus();
    };
  }, [open, returnFocusRef, initialFocusRef, fallbackCloseRef]);
}

interface DialogProps extends OverlayBaseProps {
  size?: "default" | "wide";
}

export function Dialog({
  open,
  onClose,
  title,
  description,
  headerAction,
  footer,
  returnFocusRef,
  initialFocusRef,
  closeLabel = "Close dialog",
  size = "default",
  className,
  children,
}: DialogProps) {
  const titleId = useId();
  const descriptionId = useId();
  const closeButtonRef = useRef<HTMLButtonElement | null>(null);
  const reducedMotion = useReducedMotion();

  useOverlayFocusAndEscape(open, onClose, returnFocusRef, initialFocusRef, closeButtonRef);

  const content = (
    <AnimatePresence>
      {open ? (
        <div
          className="fixed inset-0 z-50 flex items-center justify-center p-4"
          role="dialog"
          aria-modal="true"
          aria-labelledby={titleId}
          aria-describedby={description ? descriptionId : undefined}
        >
          <motion.div
            data-slot="dialog-backdrop"
            className="fixed inset-0 bg-backdrop"
            initial={reducedMotion ? false : { opacity: 0 }}
            animate={{ opacity: 1 }}
            exit={reducedMotion ? { opacity: 0, transition: { duration: 0 } } : { opacity: 0 }}
            transition={{ duration: reducedMotion ? 0 : TT_DURATION_DISCLOSURE_S, ease: TT_EASE }}
            onClick={onClose}
            aria-hidden="true"
          />
          <motion.div
            data-slot="dialog-panel"
            initial={reducedMotion ? false : { opacity: 0, scale: 0.98, y: 8 }}
            animate={{ opacity: 1, scale: 1, y: 0 }}
            exit={
              reducedMotion
                ? { opacity: 0, transition: { duration: 0 } }
                : { opacity: 0, scale: 0.98, y: 4 }
            }
            transition={{ duration: reducedMotion ? 0 : TT_DURATION_DISCLOSURE_S, ease: TT_EASE }}
            className={cn(
              "tt-glass-strong relative z-10 flex max-h-full w-full flex-col overflow-hidden rounded-xl border border-border",
              size === "wide" ? "max-w-page" : "max-w-dialog",
              className,
            )}
          >
            <header className="flex items-start justify-between gap-3 border-b border-border px-5 py-4">
              <div className="min-w-0 flex-1">
                <h2 id={titleId} className="text-base font-medium text-foreground">
                  {title}
                </h2>
                {description ? (
                  <p id={descriptionId} className="mt-1 text-xs text-muted-foreground">
                    {description}
                  </p>
                ) : null}
              </div>
              <div className="flex shrink-0 items-center gap-2">
                {headerAction}
                <Button
                  ref={closeButtonRef}
                  type="button"
                  variant="ghost"
                  size="icon"
                  aria-label={closeLabel}
                  onClick={onClose}
                >
                  <X className="size-icon-sm" strokeWidth={1.5} aria-hidden="true" />
                </Button>
              </div>
            </header>
            <div className="tt-rubberband-scroll min-h-0 flex-1 overflow-y-auto p-5">
              {children}
            </div>
            {footer ? (
              <footer className="border-t border-border bg-surface-raised px-5 py-4">{footer}</footer>
            ) : null}
          </motion.div>
        </div>
      ) : null}
    </AnimatePresence>
  );

  return typeof document !== "undefined" ? createPortal(content, document.body) : content;
}

interface DrawerProps extends OverlayBaseProps {
  side?: "left" | "right";
}

export function Drawer({
  open,
  onClose,
  title,
  description,
  headerAction,
  footer,
  returnFocusRef,
  initialFocusRef,
  closeLabel = "Close panel",
  side = "right",
  className,
  children,
}: DrawerProps) {
  const titleId = useId();
  const descriptionId = useId();
  const closeButtonRef = useRef<HTMLButtonElement | null>(null);
  const reducedMotion = useReducedMotion();
  const slideOffset = side === "left" ? -16 : 16;

  useOverlayFocusAndEscape(open, onClose, returnFocusRef, initialFocusRef, closeButtonRef);

  const content = (
    <AnimatePresence>
      {open ? (
        <div
          className={cn(
            "fixed inset-0 z-50 flex",
            side === "right" ? "justify-end" : "justify-start",
          )}
          role="dialog"
          aria-modal="true"
          aria-labelledby={titleId}
          aria-describedby={description ? descriptionId : undefined}
        >
          <motion.div
            data-slot="drawer-backdrop"
            className="fixed inset-0 bg-backdrop"
            initial={reducedMotion ? false : { opacity: 0 }}
            animate={{ opacity: 1 }}
            exit={reducedMotion ? { opacity: 0, transition: { duration: 0 } } : { opacity: 0 }}
            transition={{ duration: reducedMotion ? 0 : TT_DURATION_DISCLOSURE_S, ease: TT_EASE }}
            onClick={onClose}
            aria-hidden="true"
          />
          <motion.aside
            data-slot="drawer-panel"
            initial={reducedMotion ? false : { opacity: 0, x: slideOffset }}
            animate={{ opacity: 1, x: 0 }}
            exit={
              reducedMotion
                ? { opacity: 0, transition: { duration: 0 } }
                : { opacity: 0, x: slideOffset }
            }
            transition={{ duration: reducedMotion ? 0 : TT_DURATION_DISCLOSURE_S, ease: TT_EASE }}
            className={cn(
              "tt-glass-strong relative z-10 flex h-full w-full max-w-drawer flex-col",
              side === "right" ? "border-l border-border" : "border-r border-border",
              className,
            )}
          >
            <header className="flex items-start justify-between gap-3 border-b border-border px-5 py-4">
              <div className="min-w-0 flex-1">
                <h2 id={titleId} className="text-base font-medium text-foreground">
                  {title}
                </h2>
                {description ? (
                  <p id={descriptionId} className="mt-1 text-xs text-muted-foreground">
                    {description}
                  </p>
                ) : null}
              </div>
              <div className="flex shrink-0 items-center gap-2">
                {headerAction}
                <Button
                  ref={closeButtonRef}
                  type="button"
                  variant="ghost"
                  size="icon"
                  aria-label={closeLabel}
                  onClick={onClose}
                >
                  <X className="size-icon-sm" strokeWidth={1.5} aria-hidden="true" />
                </Button>
              </div>
            </header>
            <div className="tt-rubberband-scroll min-h-0 flex-1 overflow-y-auto p-5">
              {children}
            </div>
            {footer ? (
              <footer className="border-t border-border bg-surface-raised px-5 py-4">{footer}</footer>
            ) : null}
          </motion.aside>
        </div>
      ) : null}
    </AnimatePresence>
  );

  return typeof document !== "undefined" ? createPortal(content, document.body) : content;
}
