import type { PreviewLine } from "@/api/client";
import { formatDateOnly } from "@/lib/dates";
import { formatMoney } from "@/lib/money";
import { cn } from "@/lib/utils";

export interface PreviewLineHighlight {
  postingDate: string;
  amount: string;
  direction: string;
  description: string;
}

export function ExtractedLinesTable({
  lines,
  currency = "INR",
  highlightLine,
}: {
  lines: PreviewLine[];
  currency?: string;
  highlightLine?: PreviewLineHighlight | null;
}) {
  if (lines.length === 0) {
    return (
      <p className="text-xs text-muted-foreground">
        No transaction lines extracted in this section.
      </p>
    );
  }

  return (
    <div
      className="overflow-auto rounded-md border border-border"
      style={{ height: "calc(var(--sidebar-width) + var(--space-16))" }}
    >
      <table className="w-full border-collapse text-left text-xs">
        <thead className="sticky top-0 bg-surface-raised">
          <tr className="h-table-row-dense border-b border-border text-muted-foreground">
            <th className="px-3 font-medium">Date</th>
            <th className="px-3 font-medium">Description</th>
            <th className="px-3 font-medium">Ref</th>
            <th className="px-3 text-right font-medium">Amount</th>
            <th className="px-3 text-right font-medium">Balance</th>
            <th className="px-3 text-right font-medium">Page / Row</th>
          </tr>
        </thead>
        <tbody className="divide-y divide-border bg-card">
          {lines.map((line, idx) => {
            const isHighlighted =
              highlightLine !== null &&
              highlightLine !== undefined &&
              line.postingDate === highlightLine.postingDate &&
              line.direction === highlightLine.direction &&
              line.amount === highlightLine.amount &&
              line.description === highlightLine.description;

            return (
              <tr
                key={`${line.page}-${line.rowOnPage}-${idx}`}
                className={cn("h-table-row-dense", isHighlighted ? "bg-primary-soft" : undefined)}
              >
                <td className="whitespace-nowrap px-3 text-secondary-foreground tabular-nums">
                  {formatDateOnly(line.postingDate)}
                </td>
                <td className="px-3 font-medium text-foreground">{line.description}</td>
                <td className="whitespace-nowrap px-3 text-muted-foreground tabular-nums">
                  {line.reference ?? "—"}
                </td>
                <td
                  className={cn(
                    "whitespace-nowrap px-3 text-right font-medium tabular-nums",
                    line.direction === "C" ? "text-positive" : "text-foreground",
                  )}
                >
                  {line.direction === "D" ? "-" : "+"}
                  {formatMoney(line.amount, currency)}
                </td>
                <td className="whitespace-nowrap px-3 text-right text-secondary-foreground tabular-nums">
                  {line.runningBalance ? formatMoney(line.runningBalance, currency) : "—"}
                </td>
                <td className="whitespace-nowrap px-3 text-right text-muted-foreground tabular-nums">
                  p{line.page} r{line.rowOnPage}
                </td>
              </tr>
            );
          })}
        </tbody>
      </table>
    </div>
  );
}
