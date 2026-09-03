import React from 'react';
import { useNavigate } from 'react-router-dom';
import { Card } from '../ui/Card';
import { Button } from '../ui/Button';
import { LoanSummaryItem } from '../../context/MockDataContext';
import { useCurrency } from '../../hooks/useCurrency';
import { ArrowRight, UserCheck } from 'lucide-react';

interface OpenLoansCardProps {
  loanSummaries: LoanSummaryItem[];
  totalOpenLoans: number;
}

export const OpenLoansCard: React.FC<OpenLoansCardProps> = ({
  loanSummaries,
  totalOpenLoans,
}) => {
  const navigate = useNavigate();
  const { formatAmount } = useCurrency();
  const outstandingParties = loanSummaries.filter((s) => s.outstanding > 0);

  return (
    <Card
      title="Active Loan Balances"
      subtitle="Temporary advances pending settlement"
      action={
        <Button
          variant="ghost"
          size="sm"
          onClick={() => navigate('/loans')}
          className="text-xs text-[#C2A468] hover:text-[#D4BA7B]"
        >
          View All <ArrowRight className="w-3.5 h-3.5 ml-1" />
        </Button>
      }
      noPadding
    >
      {outstandingParties.length === 0 ? (
        <div className="p-6 text-center text-xs text-[rgba(236,228,211,0.5)]">
          <UserCheck className="w-6 h-6 mx-auto mb-2 text-[#5E7A5E]/70" />
          All advances and loans are currently fully settled.
        </div>
      ) : (
        <div className="divide-y divide-[rgba(236,228,211,0.06)]">
          {outstandingParties.slice(0, 4).map((party) => (
            <div
              key={party.counterparty}
              onClick={() => navigate('/loans')}
              className="px-5 py-3.5 flex items-center justify-between hover:bg-[rgba(236,228,211,0.02)] transition-colors cursor-pointer group"
            >
              <div>
                <div className="flex items-center gap-2">
                  <span className="w-1.5 h-1.5 rounded-full bg-[#6E7A86]" />
                  <span className="text-xs font-medium text-[#ECE4D3] group-hover:text-[#C2A468] transition-colors">
                    {party.counterparty}
                  </span>
                </div>
                <span className="text-[10px] text-[rgba(236,228,211,0.4)] ml-3.5">
                  {party.unsettledTxCount} open advance{party.unsettledTxCount > 1 ? 's' : ''} • Original {formatAmount(party.totalLoaned)}
                </span>
              </div>

              <div className="text-right">
                <span className="text-sm font-mono tabular-nums text-[#ECE4D3] font-medium block">
                  {formatAmount(party.outstanding)}
                </span>
                <span className="text-[10px] text-[#C2A468]">
                  Outstanding
                </span>
              </div>
            </div>
          ))}
          <div className="px-5 py-3 bg-[#13110D] flex items-center justify-between text-xs text-[rgba(236,228,211,0.6)]">
            <span>Total Outstanding</span>
            <span className="font-mono tabular-nums font-medium text-[#ECE4D3]">
              {formatAmount(totalOpenLoans)}
            </span>
          </div>
        </div>
      )}
    </Card>
  );
};
