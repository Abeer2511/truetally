import type { ReactNode } from "react";
import { motion, useReducedMotion } from "motion/react";
import { TT_DURATION_REVEAL_S, TT_EASE, TT_MAX_STAGGER_S } from "./motion-tokens";

interface MaskRevealProps {
  delayIndex?: number;
  className?: string;
  children: ReactNode;
}

/**
 * One-shot clip-path wipe entrance for the hero or primary chart (<= 240ms).
 * Stagger is capped strictly at 40ms steps (docs/design-system.md).
 */
export function MaskReveal({ delayIndex = 0, className, children }: MaskRevealProps) {
  const reducedMotion = useReducedMotion();
  const boundedDelay = Math.min(Math.max(0, delayIndex), 3) * TT_MAX_STAGGER_S;

  return (
    <motion.div
      data-slot="mask-reveal"
      initial={
        reducedMotion
          ? false
          : { opacity: 0, clipPath: "inset(0 0 100% 0)" }
      }
      animate={{ opacity: 1, clipPath: "inset(0 0 0% 0)" }}
      transition={{
        duration: reducedMotion ? 0 : TT_DURATION_REVEAL_S,
        delay: reducedMotion ? 0 : boundedDelay,
        ease: TT_EASE,
      }}
      className={className}
    >
      {children}
    </motion.div>
  );
}
