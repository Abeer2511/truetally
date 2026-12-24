import type { ReactNode } from "react";
import { cn } from "@/lib/utils";
import { Guilloche } from "./guilloche";

interface VaultEngravingProps {
  showBand?: boolean;
}

/**
* The engraved background of a vault: a mint rosette in the top-right corner and a
* gold wave band along the bottom. Place it as the first child of any `tt-vault` element.
*/
export function VaultEngraving({ showBand = true }: VaultEngravingProps) {
  return (
    <div className="tt-vault-engraving" aria-hidden="true">
      <Guilloche variant="rosette" className="tt-vault-rosette" />
      {showBand ? <Guilloche variant="band" className="tt-vault-band" /> : null}
    </div>
  );
}

interface VaultCardProps {
  ariaLabel: string;
  serial?: string;
  className?: string;
  children: ReactNode;
}

/** The one dark, engraved "banknote" panel a page may have. Holds the page's key figure. */
export function VaultCard({ ariaLabel, serial, className, children }: VaultCardProps) {
  return (
    <section
      aria-label={ariaLabel}
      data-slot="vault-card"
      className={cn(
        "tt-vault rounded-xl border border-vault-border px-6 pt-6 pb-12 sm:px-8 sm:pt-8",
        className,
      )}
    >
      <VaultEngraving />
      {children}
      {serial ? (
        <p className="tt-vault-serial" aria-hidden="true">
          {serial}
        </p>
      ) : null}
    </section>
  );
}
