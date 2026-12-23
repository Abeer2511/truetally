import { useCallback, useEffect, useRef, useState, type ReactNode } from "react";
import { cn } from "@/lib/utils";

/**
 * Triggers a single brief confirmation pulse (<= 160ms) after save/confirm/copy actions.
 * Never loops (D-113).
 */
export function useConfirmPulse(durationMs = 200) {
  const [pulseCount, setPulseCount] = useState(0);
  const [active, setActive] = useState(false);
  const timerRef = useRef<number | null>(null);

  const trigger = useCallback(() => {
    setPulseCount((prev) => prev + 1);
    setActive(true);
    if (timerRef.current !== null) {
      window.clearTimeout(timerRef.current);
    }
    timerRef.current = window.setTimeout(() => {
      setActive(false);
      timerRef.current = null;
    }, durationMs);
  }, [durationMs]);

  useEffect(() => {
    return () => {
      if (timerRef.current !== null) {
        window.clearTimeout(timerRef.current);
      }
    };
  }, []);

  return { active, pulseKey: pulseCount, trigger };
}

interface ConfirmPulseProps {
  active: boolean;
  pulseKey: number;
  className?: string;
  children: ReactNode;
}

export function ConfirmPulse({ active, pulseKey, className, children }: ConfirmPulseProps) {
  return (
    <span
      key={active ? `pulse-${pulseKey}` : "idle"}
      data-slot="confirm-pulse"
      data-pulsing={active ? "true" : "false"}
      className={cn("inline-flex", active && "tt-confirm-pulse", className)}
    >
      {children}
    </span>
  );
}
