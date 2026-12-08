import { QueryClient, QueryClientProvider } from "@tanstack/react-query";
import { BrowserRouter, Navigate, Route, Routes } from "react-router";
import { AccountsPage } from "@/features/accounts/AccountsPage";
import { UnlockScreen } from "@/features/auth/UnlockScreen";
import { useSessionQuery } from "@/features/auth/useSession";
import { HealthPage } from "@/features/health/HealthPage";
import { StagePlaceholderPage } from "@/features/placeholders/StagePlaceholderPage";
import { Button } from "@/ui/button";
import { AppShell } from "./AppShell";
import { MonthProvider } from "./MonthContext";

export function createAppQueryClient() {
  return new QueryClient({
    defaultOptions: {
      queries: {
        refetchOnWindowFocus: false,
      },
    },
  });
}

function SessionGate() {
  const sessionQuery = useSessionQuery();

  if (sessionQuery.isLoading) {
    return (
      <main className="flex min-h-screen items-center justify-center bg-background p-6">
        <p className="text-sm text-muted-foreground">Checking session...</p>
      </main>
    );
  }

  if (sessionQuery.isError || !sessionQuery.data) {
    return (
      <main className="flex min-h-screen items-center justify-center bg-background p-6">
        <section className="w-full max-w-unlock rounded-xl border border-border bg-card p-6">
          <h1 className="text-base font-medium text-foreground">TrueTally</h1>
          <p className="mt-2 text-sm text-destructive" role="alert">
            Could not check session status. Ensure the TrueTally service is running.
          </p>
          <Button
            type="button"
            variant="outline"
            className="mt-4"
            onClick={() => {
              void sessionQuery.refetch();
            }}
          >
            Retry
          </Button>
        </section>
      </main>
    );
  }

  if (!sessionQuery.data.unlocked) {
    return <UnlockScreen session={sessionQuery.data} />;
  }

  return (
    <MonthProvider>
      <Routes>
        <Route element={<AppShell />}>
          <Route
            path="/"
            element={
              <StagePlaceholderPage
                title="Dashboard"
                stage="Stage 2"
                summary="Spending breakdown and trends arrive once statement import and classification are built in Stage 2."
                showQuickLinks
              />
            }
          />
          <Route
            path="/import"
            element={
              <StagePlaceholderPage
                title="Import"
                stage="Stage 2"
                summary="Statement upload, preview, duplicate checks, and import undo are added in Stage 2."
              />
            }
          />
          <Route
            path="/review"
            element={
              <StagePlaceholderPage
                title="Review"
                stage="Stage 2–3"
                summary="Statement line labelling, unknown payees, and transfer matching are added in Stages 2 and 3."
              />
            }
          />
          <Route
            path="/ledger"
            element={
              <StagePlaceholderPage
                title="Ledger"
                stage="Stage 2–3"
                summary="Balanced entries and manual adjustment postings are added in Stages 2 and 3."
              />
            }
          />
          <Route path="/accounts" element={<AccountsPage />} />
          <Route
            path="/months"
            element={
              <StagePlaceholderPage
                title="Months"
                stage="Stage 3"
                summary="Coverage checklists, month closing, and import session timings are added in Stage 3."
              />
            }
          />
          <Route path="/health" element={<HealthPage />} />
          <Route path="*" element={<Navigate to="/" replace />} />
        </Route>
      </Routes>
    </MonthProvider>
  );
}

export function App({
  queryClient,
}: {
  queryClient?: QueryClient;
} = {}) {
  const client = queryClient ?? createAppQueryClient();

  return (
    <QueryClientProvider client={client}>
      <BrowserRouter>
        <SessionGate />
      </BrowserRouter>
    </QueryClientProvider>
  );
}
