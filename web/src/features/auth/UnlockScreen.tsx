import { useState, type FormEvent } from "react";
import { AlertCircle, AlertTriangle, Eye, EyeOff, LockKeyhole } from "lucide-react";
import { ApiError, type SessionState } from "@/api/client";
import { formatTimestamp } from "@/lib/dates";
import { Button } from "@/ui/button";
import { IconCrossfade } from "@/ui/icon-crossfade";
import { MaskReveal } from "@/ui/mask-reveal";
import { useUnlockMutation } from "./useSession";

interface UnlockScreenProps {
  session: SessionState;
}

function getErrorMessage(error: unknown, session: SessionState): string | null {
  if (!error) {
    return null;
  }

  if (error instanceof ApiError) {
    if (error.code === "wrong_passphrase") {
      return "Wrong passphrase. Check it and try again.";
    }
    if (error.code === "too_many_attempts") {
      return session.lockedOutUntil
        ? `Too many failed attempts. Try again after ${formatTimestamp(session.lockedOutUntil)}.`
        : "Unlocking is temporarily locked after 5 wrong passphrases.";
    }
    if (error.code === "validation_failed") {
      return "Enter a passphrase between 1 and 200 characters.";
    }
    return error.message;
  }

  return "Could not reach TrueTally. Try again.";
}

export function UnlockScreen({ session }: UnlockScreenProps) {
  const [passphrase, setPassphrase] = useState("");
  const [showPassphrase, setShowPassphrase] = useState(false);
  const [validationError, setValidationError] = useState<string | null>(null);
  const unlockMutation = useUnlockMutation();

  const lockedOutUntilMs = session.lockedOutUntil
    ? Date.parse(session.lockedOutUntil)
    : Number.NaN;
  const isLockedOut = !Number.isNaN(lockedOutUntilMs) && lockedOutUntilMs > Date.now();

  const apiErrorMessage = getErrorMessage(unlockMutation.error, session);
  const displayError = validationError ?? apiErrorMessage;

  async function handleSubmit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    setValidationError(null);

    if (passphrase.length === 0 || passphrase.length > 200) {
      setValidationError("Enter a passphrase between 1 and 200 characters.");
      return;
    }

    try {
      await unlockMutation.mutateAsync(passphrase);
      setPassphrase("");
    } catch {
      // Handled through unlockMutation.error state.
    }
  }

  return (
    <main className="flex min-h-screen items-center justify-center bg-background p-6">
      <MaskReveal className="w-full max-w-unlock">
        <section
          aria-labelledby="unlock-heading"
          className="rounded-xl border border-border bg-card p-6"
        >
        <div className="flex items-center gap-3">
          <div className="flex size-10 shrink-0 items-center justify-center rounded-md bg-primary-soft text-primary">
            <LockKeyhole className="size-icon-md" strokeWidth={1.5} aria-hidden="true" />
          </div>
          <div>
            <p className="text-xs font-medium text-muted-foreground">TrueTally</p>
            <h1 id="unlock-heading" className="text-title font-medium text-foreground">
              Unlock ledger
            </h1>
          </div>
        </div>

        <p className="mt-4 text-sm text-secondary-foreground">
          Enter your passphrase to open this ledger. No figures load while locked.
        </p>

        {isLockedOut ? (
          <div
            role="status"
            className="mt-4 flex items-start gap-2 rounded-md bg-warning-soft p-3 text-sm text-warning"
          >
            <AlertTriangle className="mt-1 size-icon-sm shrink-0" strokeWidth={1.5} aria-hidden="true" />
            <span>
              Unlocking is locked until{" "}
              <span className="font-medium tabular-nums">
                {formatTimestamp(session.lockedOutUntil)}
              </span>
              .
            </span>
          </div>
        ) : null}

        {displayError && !isLockedOut ? (
          <div
            role="alert"
            className="mt-4 flex items-start gap-2 rounded-md bg-destructive-soft p-3 text-sm text-destructive"
          >
            <AlertCircle className="mt-1 size-icon-sm shrink-0" strokeWidth={1.5} aria-hidden="true" />
            <span>{displayError}</span>
          </div>
        ) : null}

        <form onSubmit={handleSubmit} className="mt-6 flex flex-col gap-4" noValidate>
          <div className="flex flex-col gap-2">
            <label htmlFor="unlock-passphrase" className="text-sm font-medium text-foreground">
              Passphrase
            </label>
            <div className="relative flex items-center">
              <input
                id="unlock-passphrase"
                name="passphrase"
                type={showPassphrase ? "text" : "password"}
                autoComplete="current-password"
                autoFocus
                maxLength={200}
                value={passphrase}
                onChange={(event) => {
                  setPassphrase(event.target.value);
                  if (validationError) {
                    setValidationError(null);
                  }
                }}
                disabled={unlockMutation.isPending}
                aria-invalid={displayError !== null}
                className="tt-transition-action h-10 w-full rounded-md border border-border bg-surface-raised pr-10 pl-3 text-sm text-foreground outline-none focus-visible:border-primary focus-visible:ring-2 focus-visible:ring-primary/30 disabled:opacity-50"
              />
              <button
                type="button"
                onClick={() => setShowPassphrase((prev) => !prev)}
                aria-label={showPassphrase ? "Hide passphrase" : "Show passphrase"}
                className="tt-transition-action absolute right-1 flex size-8 items-center justify-center rounded-sm text-muted-foreground hover:text-foreground focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-primary/30"
              >
                {showPassphrase ? (
                  <IconCrossfade
                    activeKey="hide"
                    icon={<EyeOff className="size-icon-sm" strokeWidth={1.5} aria-hidden="true" />}
                  />
                ) : (
                  <IconCrossfade
                    activeKey="show"
                    icon={<Eye className="size-icon-sm" strokeWidth={1.5} aria-hidden="true" />}
                  />
                )}
              </button>
            </div>
          </div>

          <Button
            type="submit"
            size="lg"
            disabled={unlockMutation.isPending || isLockedOut}
            className="w-full"
          >
            {unlockMutation.isPending ? "Opening..." : "Unlock"}
          </Button>
        </form>
      </section>
      </MaskReveal>
    </main>
  );
}
