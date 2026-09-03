import React from 'react';
import { useNavigate } from 'react-router-dom';
import { Transaction } from '../../types/models';
import { TypeDot } from '../ui/TypeDot';
import { Card } from '../ui/Card';
import { Button } from '../ui/Button';
import { useCurrency } from '../../hooks/useCurrency';
import { useCategories } from '../../hooks/useCategories';
import { ArrowRight } from 'lucide-react';

interface RecentTransactionsProps {
  transactions: Transaction[];
}

export const RecentTransactions: React.FC<RecentTransactionsProps> = ({ transactions }) => {
  const navigate = useNavigate();
  const { categoryMap } = useCategories();
  const { formatAmount } = useCurrency();
  const recent = transactions.slice(0, 6);

  const getAmountDisplay = (tx: Transaction) => {
    switch (tx.type) {
      case 'INCOME':
        return {
          text: `+${formatAmount(tx.amount)}`,
          color: 'text-[#7A9B7A]',
        };
      case 'EXPENSE':
        return {
          text: `-${formatAmount(tx.amount)}`,
          color: 'text-[#B87258]',
        };
      case 'TRANSFER_OUT':
        return {
          text: formatAmount(tx.amount),
          color: 'text-[#8E9BA8]',
        };
      case 'TRANSFER_IN':
        return {
          text: `+${formatAmount(tx.amount)}`,
          color: 'text-[#8E9BA8]',
        };
    }
  };

  return (
    <Card
      title="Recent Ledger Entries"
      subtitle="Chronological transaction feed"
      action={
        <Button
          variant="ghost"
          size="sm"
          onClick={() => navigate('/transactions')}
          className="text-xs text-[#C2A468] hover:text-[#D4BA7B]"
        >
          Full Ledger <ArrowRight className="w-3.5 h-3.5 ml-1" />
        </Button>
      }
      noPadding
    >
      <div className="divide-y divide-[rgba(236,228,211,0.06)]">
        {recent.map((tx) => {
          const amount = getAmountDisplay(tx);
          const category = tx.categoryId ? categoryMap.get(tx.categoryId)?.name : null;

          return (
            <div
              key={tx.id}
              onClick={() => navigate('/transactions')}
              className="px-5 py-3.5 flex items-center justify-between hover:bg-[rgba(236,228,211,0.02)] transition-colors cursor-pointer group text-xs font-sans"
            >
              <div className="flex items-center gap-3.5 min-w-0 pr-4">
                <TypeDot type={tx.type} showLabel={false} />
                <div className="min-w-0">
                  <p className="font-medium text-[#ECE4D3] group-hover:text-[#C2A468] transition-colors truncate">
                    {tx.counterparty}
                  </p>
                  <p className="text-[11px] text-[rgba(236,228,211,0.45)] truncate">
                    {category ? `${category} • ` : ''}
                    {tx.note || tx.date}
                  </p>
                </div>
              </div>

              <div className="text-right shrink-0">
                <span className={`font-mono text-sm tabular-nums font-medium ${amount.color}`}>
                  {amount.text}
                </span>
                <span className="block text-[10px] text-[rgba(236,228,211,0.4)]">
                  {tx.date}
                </span>
              </div>
            </div>
          );
        })}
      </div>
    </Card>
  );
};
