import React from 'react';
import { useTransactions } from '../hooks/useTransactions';
import { useLoans } from '../hooks/useLoans';
import { HeroNetPosition } from '../components/dashboard/HeroNetPosition';
import { CashFlowChart } from '../components/dashboard/CashFlowChart';
import { OpenLoansCard } from '../components/dashboard/OpenLoansCard';
import { RecentTransactions } from '../components/dashboard/RecentTransactions';
import { Card } from '../components/ui/Card';

export const DashboardPage: React.FC = () => {
  const { transactions, metrics } = useTransactions();
  const { loanSummaries, totalOpenLoans } = useLoans();

  return (
    <div className="space-y-8 pb-12">
      {/* Hero Net Position with animated count up */}
      <HeroNetPosition
        netPosition={metrics.netPosition}
        totalIncome={metrics.totalIncome}
        totalExpense={metrics.totalExpense}
        totalOpenLoans={totalOpenLoans}
      />

      {/* Cash Flow Chart */}
      <Card
        title="Income & Outflow Cadence"
        subtitle="Chronological flow comparison — transfers strictly excluded"
      >
        <CashFlowChart transactions={transactions} />
      </Card>

      {/* Grid: Open Loans & Recent Transactions */}
      <div className="grid grid-cols-1 lg:grid-cols-2 gap-8 items-start">
        <OpenLoansCard
          loanSummaries={loanSummaries}
          totalOpenLoans={totalOpenLoans}
        />
        <RecentTransactions transactions={transactions} />
      </div>
    </div>
  );
};
