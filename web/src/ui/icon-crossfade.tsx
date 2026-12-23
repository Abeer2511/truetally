import type { ReactNode } from "react";
import { AnimatePresence, motion, useReducedMotion } from "motion/react";
import { cn } from "@/lib/utils";
import { TT_DURATION_ACTION_S, TT_EASE } from "./motion-tokens";

interface IconCrossfadeProps {
  activeKey: string;
  icon: ReactNode;
  className?: string;
}

/**
 * Crossfades between two state icons (e.g. Copy -> Check, Lock <-> Unlock)
 * using a subtle 2px blur morph with fixed box size so neighbors never shift.
 */
export function IconCrossfade({ activeKey, icon, className }: IconCrossfadeProps) {
  const reducedMotion = useReducedMotion();

  return (
    <span
      data-slot="icon-crossfade"
      data-active-key={activeKey}
      className={cn("relative inline-flex size-icon-sm shrink-0 items-center justify-center", className)}
    >
      <AnimatePresence initial={false}>
        <motion.span
          key={activeKey}
          className="absolute inset-0 flex items-center justify-center"
          initial={reducedMotion ? false : { opacity: 0, filter: "blur(var(--blur-icon-crossfade))", scale: 0.9 }}
          animate={{ opacity: 1, filter: "blur(0px)", scale: 1 }}
          exit={
            reducedMotion
              ? { opacity: 0, transition: { duration: 0 } }
              : { opacity: 0, filter: "blur(var(--blur-icon-crossfade))", scale: 0.9 }
          }
          transition={{ duration: reducedMotion ? 0 : TT_DURATION_ACTION_S, ease: TT_EASE }}
        >
          {icon}
        </motion.span>
      </AnimatePresence>
    </span>
  );
}
