import { useQuery } from "@tanstack/react-query";
import { Link } from "react-router";
import { ApiError, fetchAccounts } from "@/api/client";
import { formatDateOnly } from "@/lib/dates";
import { formatMoney, isNegativeMoney } from "@/lib/money";
import { cn } from "@/lib/utils";

export function AccountsPage() {
  const accountsQuery = useQuery({
    queryKey: ["accounts"],
    queryFn: () => fetchAccounts(false),
    retry: false,
  });

  const accounts = accountsQuery.data ?? [];

  return (
    <div className="tt-reveal flex flex-col gap-6">
      <header>
        <h1 className="text-title font-medium text-foreground">Accounts</h1>
        <p className="mt-1 text-sm text-secondary-foreground">
          Configured ledger accounts and balances.
        </p>
      </header>

      <section className="rounded-lg border border-border bg-card p-5">
        {accountsQuery.isLoading ? (
          <p className="text-sm text-muted-foreground">Loading accounts...</p>
        ) : accountsQuery.isError ? (
          <div className="text-sm text-destructive" role="alert">
            <p>
              {accountsQuery.error instanceof ApiError
                ? accountsQuery.error.message
                : "Could not load accounts."}
            </p>
            {accountsQuery.error instanceof ApiError && accountsQuery.error.isSchemaBehind ? (
              <p className="mt-2">
                <Link to="/health" className="text-primary underline">
                  Open Health for migration instructions
                </Link>
              </p>
            ) : null}
          </div>
        ) : accounts.length === 0 ? (
          <p className="text-sm text-muted-foreground">
            No accounts yet. Account creation and editing are added in a later stage.
          </p>
        ) : (
          <div className="overflow-x-auto">
            <table className="w-full border-collapse text-left text-sm">
              <thead>
                <tr className="h-table-row-dense border-b border-border text-xs text-muted-foreground">
                  <th className="pr-4 font-medium">Name</th>
                  <th className="pr-4 font-medium">Kind</th>
                  <th className="pr-4 font-medium">Institution</th>
                  <th className="pr-4 text-right font-medium">Balance</th>
                  <th className="pr-4 font-medium">As of</th>
                  <th className="font-medium">Covered to</th>
                </tr>
              </thead>
              <tbody className="divide-y divide-border">
                {accounts.map((account) => (
                  <tr key={account.id} className="h-table-row">
                    <td className="pr-4 font-medium text-foreground">
                      {account.name}
                      {account.maskedIdentifier ? (
                        <span className="ml-2 text-xs font-normal text-muted-foreground tabular-nums">
                          ••{account.maskedIdentifier}
                        </span>
                      ) : null}
                    </td>
                    <td className="pr-4 text-secondary-foreground">{account.kind}</td>
                    <td className="pr-4 text-secondary-foreground">{account.institution}</td>
                    <td
                      className={cn(
                        "pr-4 text-right font-medium tabular-nums",
                        isNegativeMoney(account.balance) ? "text-destructive" : "text-foreground",
                      )}
                    >
                      {formatMoney(account.balance, account.currency)}
                    </td>
                    <td className="pr-4 text-secondary-foreground tabular-nums">
                      {formatDateOnly(account.balanceAsOf)}
                    </td>
                    <td className="text-secondary-foreground tabular-nums">
                      {formatDateOnly(account.coveredTo)}
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
      </section>
    </div>
  );
}
