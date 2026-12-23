import {
  useEffect,
  useRef,
  useState,
  type ChangeEvent,
  type KeyboardEvent,
} from "react";
import { formatGroupedIntegerDigits } from "@/lib/money";
import { cn } from "@/lib/utils";

interface InrMoneyInputProps {
  id?: string;
  value: string;
  onChange: (nextValue: string) => void;
  ariaLabel?: string;
  paisaAriaLabel?: string;
  currency?: string;
  allowNegative?: boolean;
  disabled?: boolean;
  placeholder?: string;
  paisaPlaceholder?: string;
  size?: "sm" | "md";
  ariaInvalid?: boolean;
  className?: string;
}

interface ParsedParts {
  neg: boolean;
  rupee: string;
  paisa: string;
}

function splitExternalValue(raw: string, allowNegative: boolean): ParsedParts {
  const cleaned = raw.trim().replace(/[₹$,\s]/g, "");
  if (!cleaned) {
    return { neg: false, rupee: "", paisa: "" };
  }

  const hasMinus = cleaned.startsWith("-");
  const neg = allowNegative && hasMinus;
  const unsigned = hasMinus ? cleaned.slice(1) : cleaned;
  const dotIdx = unsigned.indexOf(".");

  if (dotIdx === -1) {
    const digits = unsigned.replace(/\D/g, "").slice(0, 16);
    if (!digits) {
      return { neg, rupee: "", paisa: "" };
    }
    const normalized = digits.replace(/^0+(?=\d)/, "");
    return { neg, rupee: normalized, paisa: "" };
  }

  const rawInt = unsigned.slice(0, dotIdx).replace(/\D/g, "").slice(0, 16);
  const rawFrac = unsigned
    .slice(dotIdx + 1)
    .replace(/\D/g, "")
    .slice(0, 2);

  if (!rawInt && !rawFrac) {
    return { neg, rupee: "", paisa: "" };
  }

  const rupee = rawInt ? rawInt.replace(/^0+(?=\d)/, "") : "";
  return { neg, rupee, paisa: rawFrac };
}

function buildCanonicalMoneyString(neg: boolean, rupee: string, paisa: string): string {
  if (!rupee && !paisa) {
    return "";
  }
  const intPart = rupee ? rupee.replace(/^0+(?=\d)/, "") : "0";
  const fracPart = paisa.padEnd(2, "0");
  const isZero = intPart === "0" && fracPart === "00";
  const prefix = neg && !isZero ? "-" : "";
  return `${prefix}${intPart}.${fracPart}`;
}

function currencySymbolFor(currency: string): string {
  if (currency === "INR") {
    return "₹";
  }
  if (currency === "USD") {
    return "$";
  }
  return currency;
}

function countDigitsBeforeCursor(text: string, cursorPos: number): number {
  let count = 0;
  for (let i = 0; i < Math.min(cursorPos, text.length); i += 1) {
    if (text[i] >= "0" && text[i] <= "9") {
      count += 1;
    }
  }
  return count;
}

function caretPosAfterDigitCount(formatted: string, digitCount: number): number {
  if (digitCount <= 0) {
    return 0;
  }
  let seen = 0;
  for (let i = 0; i < formatted.length; i += 1) {
    if (formatted[i] >= "0" && formatted[i] <= "9") {
      seen += 1;
      if (seen >= digitCount) {
        return i + 1;
      }
    }
  }
  return formatted.length;
}

/**
 * Dual-part money input: live Indian-grouped Rupee integer part + 2-digit Paisa part.
 * Emits canonical comma-free decimal money strings (or "" when blank) using string/BigInt rules only.
 */
export function InrMoneyInput({
  id,
  value,
  onChange,
  ariaLabel,
  paisaAriaLabel,
  currency = "INR",
  allowNegative = false,
  disabled = false,
  placeholder = "0",
  paisaPlaceholder = "00",
  size = "md",
  ariaInvalid,
  className,
}: InrMoneyInputProps) {
  const rupeeRef = useRef<HTMLInputElement | null>(null);
  const paisaRef = useRef<HTMLInputElement | null>(null);
  const lastEmittedRef = useRef<string | null>(null);

  const [parts, setParts] = useState<ParsedParts>(() =>
    splitExternalValue(value, allowNegative),
  );

  useEffect(() => {
    if (value !== lastEmittedRef.current) {
      setParts(splitExternalValue(value, allowNegative));
      lastEmittedRef.current = null;
    }
  }, [value, allowNegative]);

  const formattedRupee = formatGroupedIntegerDigits(parts.rupee, currency);
  const resolvedPaisaAriaLabel =
    paisaAriaLabel ?? (ariaLabel ? `${ariaLabel} paisa` : "Paisa");
  const symbol = currencySymbolFor(currency);

  function commit(next: ParsedParts) {
    setParts(next);
    const emitted = buildCanonicalMoneyString(next.neg, next.rupee, next.paisa);
    lastEmittedRef.current = emitted;
    onChange(emitted);
  }

  function handleToggleNegative() {
    if (!allowNegative || disabled) {
      return;
    }
    commit({ ...parts, neg: !parts.neg });
  }

  function handleRupeeChange(event: ChangeEvent<HTMLInputElement>) {
    const raw = event.target.value;
    const caret = event.target.selectionStart ?? raw.length;
    const trimmed = raw.trim().replace(/[₹$,\s]/g, "");

    if (trimmed.includes(".")) {
      const hasMinus = trimmed.startsWith("-");
      const nextNeg = allowNegative ? hasMinus || parts.neg : false;
      const unsigned = hasMinus ? trimmed.slice(1) : trimmed;
      const dotIdx = unsigned.indexOf(".");
      const intDigits = unsigned.slice(0, dotIdx).replace(/\D/g, "").slice(0, 16);
      const fracDigits = unsigned
        .slice(dotIdx + 1)
        .replace(/\D/g, "")
        .slice(0, 2);

      const normalizedRupee = intDigits ? intDigits.replace(/^0+(?=\d)/, "") : "";
      const nextPaisa = fracDigits || parts.paisa;
      commit({ neg: nextNeg, rupee: normalizedRupee, paisa: nextPaisa });

      // Typing "." alone shifts straight to Paisa box.
      if (unsigned.slice(dotIdx + 1) === "") {
        requestAnimationFrame(() => {
          paisaRef.current?.focus();
          paisaRef.current?.select();
        });
      }
      return;
    }

    const hasMinus = allowNegative && trimmed.includes("-");
    const nextNeg = allowNegative ? (trimmed.startsWith("-") ? true : hasMinus ? !parts.neg : parts.neg) : false;
    const digitsBefore = countDigitsBeforeCursor(raw, caret);
    const cleanDigits = trimmed.replace(/\D/g, "").slice(0, 16);
    const nextRupee = cleanDigits ? cleanDigits.replace(/^0+(?=\d)/, "") : "";
    const nextFormatted = formatGroupedIntegerDigits(nextRupee, currency);

    commit({ neg: nextNeg && (nextRupee.length > 0 || parts.paisa.length > 0), rupee: nextRupee, paisa: parts.paisa });

    requestAnimationFrame(() => {
      const input = rupeeRef.current;
      if (input && document.activeElement === input) {
        const nextPos = caretPosAfterDigitCount(nextFormatted, digitsBefore);
        input.setSelectionRange(nextPos, nextPos);
      }
    });
  }

  function handleRupeeKeyDown(event: KeyboardEvent<HTMLInputElement>) {
    if (event.key === ".") {
      event.preventDefault();
      paisaRef.current?.focus();
      paisaRef.current?.select();
      return;
    }
    if (event.key === "-" && allowNegative) {
      event.preventDefault();
      commit({ ...parts, neg: !parts.neg });
      return;
    }
    if (event.key === "+" && allowNegative) {
      event.preventDefault();
      commit({ ...parts, neg: false });
      return;
    }
    if (event.key === "Backspace" && allowNegative && parts.neg && parts.rupee === "") {
      event.preventDefault();
      commit({ ...parts, neg: false });
    }
  }

  function handlePaisaChange(event: ChangeEvent<HTMLInputElement>) {
    const rawDigits = event.target.value.replace(/\D/g, "").slice(0, 2);
    commit({ ...parts, paisa: rawDigits });
  }

  function handlePaisaKeyDown(event: KeyboardEvent<HTMLInputElement>) {
    if (
      event.key === "Backspace" &&
      (parts.paisa === "" ||
        (event.currentTarget.selectionStart === 0 && event.currentTarget.selectionEnd === 0))
    ) {
      event.preventDefault();
      rupeeRef.current?.focus();
      const len = formattedRupee.length;
      requestAnimationFrame(() => {
        rupeeRef.current?.setSelectionRange(len, len);
      });
    }
  }

  function handlePaisaBlur() {
    if (parts.paisa.length === 1) {
      commit({ ...parts, paisa: parts.paisa.padEnd(2, "0") });
    }
  }

  return (
    <div
      className={cn(
        "tt-transition-action flex w-full items-center overflow-hidden rounded-md border border-input bg-input-bg text-foreground focus-within:border-primary focus-within:bg-card focus-within:ring-2 focus-within:ring-primary/30",
        size === "sm" ? "h-8 text-xs" : "h-nav-row text-sm",
        disabled && "pointer-events-none opacity-60",
        className,
      )}
    >
      {allowNegative ? (
        <button
          type="button"
          disabled={disabled}
          aria-label={`Toggle negative sign${ariaLabel ? ` for ${ariaLabel}` : ""}`}
          aria-pressed={parts.neg}
          onClick={handleToggleNegative}
          className={cn(
            "tt-transition-action flex h-full shrink-0 items-center justify-center border-r border-border px-2 font-medium hover:bg-surface-raised focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-inset focus-visible:ring-primary/30",
            parts.neg ? "bg-destructive-soft text-destructive" : "text-muted-foreground",
          )}
        >
          {parts.neg ? "−" : "+"}
        </button>
      ) : null}

      <span
        aria-hidden="true"
        className={cn(
          "shrink-0 select-none text-muted-foreground",
          size === "sm" ? "pl-2 pr-1" : "pl-3 pr-1",
        )}
      >
        {allowNegative && parts.neg ? `-${symbol}` : symbol}
      </span>

      <input
        ref={rupeeRef}
        id={id}
        type="text"
        inputMode="decimal"
        disabled={disabled}
        aria-label={ariaLabel}
        aria-invalid={ariaInvalid}
        placeholder={placeholder}
        value={formattedRupee}
        onChange={handleRupeeChange}
        onKeyDown={handleRupeeKeyDown}
        className="h-full min-w-0 flex-1 bg-transparent pr-1 text-right tabular-nums text-foreground placeholder:text-muted-foreground outline-none"
      />

      <span
        aria-hidden="true"
        className="shrink-0 select-none px-1 font-medium text-muted-foreground"
      >
        .
      </span>

      <input
        ref={paisaRef}
        id={id ? `${id}-paisa` : undefined}
        type="text"
        inputMode="numeric"
        maxLength={2}
        disabled={disabled}
        aria-label={resolvedPaisaAriaLabel}
        placeholder={paisaPlaceholder}
        value={parts.paisa}
        onFocus={(event) => event.currentTarget.select()}
        onChange={handlePaisaChange}
        onKeyDown={handlePaisaKeyDown}
        onBlur={handlePaisaBlur}
        className={cn(
          "h-full shrink-0 border-l border-border bg-surface-raised text-center tabular-nums text-foreground placeholder:text-muted-foreground outline-none",
          size === "sm" ? "w-8" : "w-10",
        )}
      />
    </div>
  );
}
