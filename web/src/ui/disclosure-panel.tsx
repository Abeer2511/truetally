import type { ReactNode } from "react";
import { AnimatePresence, motion, useReducedMotion } from "motion/react";
import { cn } from "@/lib/utils";
import { TT_DURATION_DISCLOSURE_S, TT_EASE } from "./motion-tokens";

interface DisclosurePanelProps {
  open: boolean;
  id?: string;
  labelledBy?: string;
  className?: string;
  children: ReactNode;
}

/**
 * Reveals inline content in place using opacity and transform only (never height/width
 * interpolation or bouncy springs), honoring prefers-reduced-motion.
 */
export function DisclosurePanel({
  open,
  id,
  labelledBy,
  className,
  children,
}: DisclosurePanelProps) {
  const reducedMotion = useReducedMotion();

  return (
    <AnimatePresence initial={false}>
      {open ? (
        <motion.div
          id={id}
          role={labelledBy ? "region" : undefined}
          aria-labelledby={labelledBy}
          data-slot="disclosure-panel"
          initial={reducedMotion ? false : { opacity: 0, y: -4 }}
          animate={{ opacity: 1, y: 0 }}
          exit={
            reducedMotion
              ? { opacity: 0, transition: { duration: 0 } }
              : { opacity: 0, y: -4 }
          }
          transition={{ duration: reducedMotion ? 0 : TT_DURATION_DISCLOSURE_S, ease: TT_EASE }}
          className={cn("origin-top", className)}
        >
          {children}
        </motion.div>
      ) : null}
    </AnimatePresence>
  );
}
