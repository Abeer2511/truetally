import { useState, type FormEvent } from "react";
import { AlertCircle, AlertTriangle, ArrowRight, Eye, EyeOff, LockKeyhole, ShieldCheck } from "lucide-react";
import { ApiError, type SessionState } from "@/api/client";
import { formatTimestamp } from "@/lib/dates";
import { Button } from "@/ui/button";
import { IconCrossfade } from "@/ui/icon-crossfade";
import { MascotIllustration } from "@/ui/mascot";
import { useUnlockMutation } from "./useSession";

interface UnlockScreenProps {
  session: SessionState;
  onUnlocked?: () => void;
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

export function UnlockScreen({ session, onUnlocked }: UnlockScreenProps) {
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
      onUnlocked?.();
    } catch {
      // Handled through unlockMutation.error state.
    }
  }

  return (
    <main className="tt-drafting-grid flex min-h-screen items-center justify-center p-4 sm:p-6">
      <div className="tt-reveal w-full max-w-unlock-split">
        <section
          aria-labelledby="unlock-heading"
          className="tt-glass-strong grid grid-cols-1 overflow-hidden rounded-xl border border-border md:grid-cols-12"
        >
          {/* Mascot showcase pane: compact strip on narrow mobile, calm focal half on desktop */}
          <div className="flex flex-row items-center justify-between gap-4 border-b border-border bg-surface-raised p-4 md:col-span-5 md:flex-col md:justify-between md:border-r md:border-b-0 md:p-8 md:text-center">
            <div className="inline-flex items-center gap-2 rounded-sm border border-border bg-card px-3 py-1 text-xs font-medium text-secondary-foreground">
              <ShieldCheck className="size-icon-sm text-primary" strokeWidth={1.5} aria-hidden="true" />
              <span>Local-only ledger</span>
            </div>

            <div className="flex shrink-0 items-center justify-center rounded-xl border border-border bg-card p-3 md:p-5">
              <MascotIllustration
                size="lg"
                alt="TrueTally owl mascot beside a closed teal ledger notebook"
                className="size-mascot-sm md:size-mascot-lg"
              />
            </div>

            <div className="hidden space-y-1 md:block">
              <p className="text-xs font-medium text-foreground">Balanced statements. Clear net worth.</p>
              <p className="text-xs text-muted-foreground">Private data stays locked on disk</p>
            </div>
          </div>

          {/* Primary brand wordmark + high-contrast unlock form */}
          <div className="flex flex-col justify-center bg-card p-5 sm:p-8 md:col-span-7">
            <div className="flex items-center justify-between gap-3">
              <h1 id="unlock-heading" className="text-hero font-medium text-foreground">
                TrueTally
              </h1>
              <span className="inline-flex items-center gap-2 rounded-sm border border-border bg-surface-raised px-3 py-1 text-xs font-medium text-secondary-foreground">
                <LockKeyhole className="size-icon-sm text-primary" strokeWidth={1.5} aria-hidden="true" />
                <span>Locked</span>
              </span>
            </div>

            <p className="mt-2 text-sm text-secondary-foreground">
              Personal finance ledger and statement vault.
            </p>

            {isLockedOut ? (
              <div
                role="status"
                className="mt-5 flex items-start gap-2 rounded-md border border-warning bg-warning-soft p-3 text-sm text-warning"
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
                className="mt-5 flex items-start gap-2 rounded-md border border-destructive bg-destructive-soft p-3 text-sm text-destructive"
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
                    placeholder="Enter passphrase"
                    value={passphrase}
                    onChange={(event) => {
                      setPassphrase(event.target.value);
                      if (validationError) {
                        setValidationError(null);
                      }
                    }}
                    disabled={unlockMutation.isPending}
                    aria-invalid={displayError !== null}
                    className="tt-transition-action h-10 w-full rounded-md border border-border bg-input-bg pr-10 pl-3 text-sm text-foreground placeholder:text-muted-foreground outline-none focus-visible:border-primary focus-visible:bg-card focus-visible:ring-2 focus-visible:ring-primary/30 disabled:opacity-50"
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
                className="w-full justify-between px-4"
              >
                <span>{unlockMutation.isPending ? "Opening ledger..." : "Unlock"}</span>
                <ArrowRight className="size-icon-sm" strokeWidth={1.5} aria-hidden="true" />
              </Button>
            </form>
          </div>
        </section>
      </div>
    </main>
  );
}
