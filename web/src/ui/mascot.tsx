import { cn } from "@/lib/utils";

interface MascotIllustrationProps {
  size?: "sm" | "md" | "lg";
  alt?: string;
  className?: string;
}

/**
 * Original static TrueTally mascot (D-104).
 * Placed in calm empty/all-caught-up moments only; never the sole severity signal.
 */
export function MascotIllustration({
  size = "md",
  alt = "",
  className,
}: MascotIllustrationProps) {
  return (
    <img
      src="/truetally-mascot.jpg"
      alt={alt}
      aria-hidden={alt === "" ? true : undefined}
      decoding="async"
      className={cn(
        "shrink-0 object-contain select-none mix-blend-multiply",
        size === "sm"
          ? "size-mascot-sm"
          : size === "lg"
            ? "size-mascot-lg"
            : "size-mascot-md",
        className,
      )}
    />
  );
}
