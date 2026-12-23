import { useEffect, useRef, useState } from "react";
import { Check, Copy } from "lucide-react";
import { cn } from "@/lib/utils";
import { Button } from "./button";
import { ConfirmPulse, useConfirmPulse } from "./confirm-pulse";
import { IconCrossfade } from "./icon-crossfade";

export async function copyTextToClipboard(text: string): Promise<boolean> {
  if (typeof navigator !== "undefined" && navigator.clipboard && typeof navigator.clipboard.writeText === "function") {
    try {
      await navigator.clipboard.writeText(text);
      return true;
    } catch {
      // Fallback below handles restricted contexts cleanly.
    }
  }

  if (typeof document === "undefined" || !document.body) {
    return false;
  }

  const textarea = document.createElement("textarea");
  textarea.value = text;
  textarea.setAttribute("readonly", "true");
  textarea.style.position = "fixed";
  textarea.style.left = "-9999px";
  textarea.style.opacity = "0";
  document.body.appendChild(textarea);

  let ok = false;
  try {
    textarea.select();
    ok = typeof document.execCommand === "function" && document.execCommand("copy");
  } catch {
    ok = false;
  } finally {
    document.body.removeChild(textarea);
  }

  return ok;
}

export interface CopyButtonProps {
  value: string | (() => string);
  label?: string;
  copiedLabel?: string;
  ariaLabel?: string;
  variant?: "outline" | "ghost" | "secondary";
  size?: "xs" | "sm" | "icon-sm";
  disabled?: boolean;
  className?: string;
}

export function CopyButton({
  value,
  label,
  copiedLabel = "Copied",
  ariaLabel,
  variant = "outline",
  size = label ? "xs" : "icon-sm",
  disabled = false,
  className,
}: CopyButtonProps) {
  const [copied, setCopied] = useState(false);
  const timerRef = useRef<number | null>(null);
  const pulse = useConfirmPulse();

  useEffect(() => {
    return () => {
      if (timerRef.current !== null) {
        window.clearTimeout(timerRef.current);
      }
    };
  }, []);

  async function handleCopy() {
    const resolved = typeof value === "function" ? value() : value;
    if (!resolved) {
      return;
    }

    const ok = await copyTextToClipboard(resolved);
    if (!ok) {
      return;
    }

    setCopied(true);
    pulse.trigger();
    if (timerRef.current !== null) {
      window.clearTimeout(timerRef.current);
    }
    timerRef.current = window.setTimeout(() => {
      setCopied(false);
      timerRef.current = null;
    }, 1600);
  }

  const effectiveAriaLabel = ariaLabel ?? (label ? `${copied ? copiedLabel : label}` : copied ? "Copied to clipboard" : "Copy to clipboard");

  return (
    <ConfirmPulse active={pulse.active} pulseKey={pulse.pulseKey} className="inline-flex">
      <Button
        type="button"
        variant={variant}
        size={size}
        disabled={disabled}
        aria-label={effectiveAriaLabel}
        title={effectiveAriaLabel}
        onClick={() => void handleCopy()}
        className={cn(copied && "border-positive/40 text-positive", className)}
      >
        <IconCrossfade
          activeKey={copied ? "check" : "copy"}
          icon={
            copied ? (
              <Check className="size-icon-sm text-positive" strokeWidth={1.5} aria-hidden="true" />
            ) : (
              <Copy className="size-icon-sm" strokeWidth={1.5} aria-hidden="true" />
            )
          }
        />
        {label ? <span>{copied ? copiedLabel : label}</span> : null}
      </Button>
    </ConfirmPulse>
  );
}
