import { QueryClient, QueryClientProvider } from "@tanstack/react-query";
import { MotionConfig } from "motion/react";
import { BrowserRouter, Navigate, Route, Routes, useNavigate } from "react-router";
import { AccountsPage } from "@/features/accounts/AccountsPage";
import { UnlockScreen } from "@/features/auth/UnlockScreen";
import { useSessionQuery } from "@/features/auth/useSession";
import { DashboardPage } from "@/features/dashboard/DashboardPage";
import { HealthPage } from "@/features/health/HealthPage";
import { ImportPage } from "@/features/import/ImportPage";
import { InvestmentsPage } from "@/features/investments/InvestmentsPage";
import { KnowledgeBasePage } from "@/features/kb/KnowledgeBasePage";
import { LedgerPage } from "@/features/ledger/LedgerPage";
import { LinesPage } from "@/features/lines/LinesPage";
import { LoanPartiesPage } from "@/features/loans/LoanPartiesPage";
import { MonthsPage } from "@/features/months/MonthsPage";
import { NetWorthPage } from "@/features/networth/NetWorthPage";
import { ReviewPage } from "@/features/review/ReviewPage";
import { SettingsPage } from "@/features/settings/SettingsPage";
import { SpendingPage } from "@/features/spending/SpendingPage";
import { TransfersPanel } from "@/features/transfers/TransfersPanel";
import { Button } from "@/ui/button";
import { AppShell } from "./AppShell";
import { LedgerFilterProvider } from "./LedgerFilterContext";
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
  const navigate = useNavigate();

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
    return (
      <UnlockScreen
        session={sessionQuery.data}
        onUnlocked={() => {
          navigate("/", { replace: true });
        }}
      />
    );
  }

  return (
    <MonthProvider>
      <LedgerFilterProvider>
        <Routes>
          <Route element={<AppShell />}>
            <Route path="/" element={<DashboardPage />} />
            <Route path="/spending" element={<SpendingPage />} />
            <Route path="/import" element={<ImportPage />} />
            <Route path="/review" element={<ReviewPage />} />
            <Route path="/transfers" element={<TransfersPanel />} />
            <Route path="/lines" element={<LinesPage />} />
            <Route path="/ledger" element={<LedgerPage />} />
            <Route path="/accounts" element={<AccountsPage />} />
            <Route path="/investments" element={<InvestmentsPage />} />
            <Route path="/net-worth" element={<NetWorthPage />} />
            <Route path="/loans" element={<LoanPartiesPage />} />
            <Route path="/months" element={<MonthsPage />} />
            <Route path="/health" element={<HealthPage />} />
            <Route path="/kb" element={<KnowledgeBasePage />} />
            <Route path="/settings" element={<SettingsPage />} />
            <Route path="*" element={<Navigate to="/" replace />} />
          </Route>
        </Routes>
      </LedgerFilterProvider>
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
    <MotionConfig reducedMotion="user">
      <QueryClientProvider client={client}>
        <BrowserRouter>
          <SessionGate />
        </BrowserRouter>
      </QueryClientProvider>
    </MotionConfig>
  );
}
