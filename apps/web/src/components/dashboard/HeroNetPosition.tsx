import React from 'react';
import { useCountUp } from '../../hooks/useCountUp';
import { useCurrency } from '../../hooks/useCurrency';
import { ArrowUpRight, ArrowDownRight, ShieldCheck } from 'lucide-react';

interface HeroNetPositionProps {
  netPosition: number;
  totalIncome: number;
  totalExpense: number;
  totalOpenLoans: number;
}

export const HeroNetPosition: React.FC<HeroNetPositionProps> = ({
  netPosition,
  totalIncome,
  totalExpense,
  totalOpenLoans,
}) => {
  const { formatAmount } = useCurrency();
  const animatedNet = useCountUp(netPosition, 1100);
  const animatedIncome = useCountUp(totalIncome, 1000);
  const animatedExpense = useCountUp(totalExpense, 1000);

  return (
    <div className="bg-[#171511] border border-[rgba(236,228,211,0.08)] rounded p-6 sm:p-8 relative overflow-hidden">
      {/* Discreet background watermark / monogram */}
      <div className="absolute right-4 -bottom-6 font-serif text-[120px] font-bold text-[rgba(236,228,211,0.02)] pointer-events-none select-none">
        TT
      </div>

      <div className="flex flex-col lg:flex-row lg:items-end justify-between gap-6 relative z-10">
        <div>
          <div className="flex items-center gap-2 mb-2">
            <span className="text-[11px] font-sans uppercase tracking-widest text-[#C2A468] font-semibold">
              Net Cashflow Position
            </span>
            <span className="inline-flex items-center gap-1 text-[10px] text-[rgba(236,228,211,0.5)] bg-[rgba(236,228,211,0.04)] px-2 py-0.5 rounded border border-[rgba(236,228,211,0.06)]">
              <ShieldCheck className="w-3 h-3 text-[#6E7A86]" />
              Transfers & loans strictly excluded
            </span>
          </div>

          {/* Hero Number in Fraunces serif */}
          <div className="flex items-baseline gap-3">
            <h2 className="font-serif text-4xl sm:text-5xl lg:text-6xl font-light tracking-tight text-[#ECE4D3] tabular-nums">
              {formatAmount(animatedNet, true)}
            </h2>
          </div>
          <p className="text-xs text-[rgba(236,228,211,0.5)] mt-2 font-sans">
            Realized liquidity balance across active ledger period.
          </p>
        </div>

        {/* Supporting Figures beside it */}
        <div className="grid grid-cols-2 sm:grid-cols-3 gap-4 lg:gap-6 pt-4 lg:pt-0 border-t lg:border-t-0 border-[rgba(236,228,211,0.08)]">
          {/* Income */}
          <div className="space-y-1">
            <div className="flex items-center gap-1 text-xs text-[rgba(236,228,211,0.6)] font-sans">
              <ArrowUpRight className="w-3.5 h-3.5 text-[#5E7A5E]" />
              <span>Total Income</span>
            </div>
            <p className="text-lg sm:text-xl font-serif text-[#7A9B7A] tabular-nums font-normal">
              {formatAmount(animatedIncome)}
            </p>
          </div>

          {/* Expense */}
          <div className="space-y-1">
            <div className="flex items-center gap-1 text-xs text-[rgba(236,228,211,0.6)] font-sans">
              <ArrowDownRight className="w-3.5 h-3.5 text-[#9C5B44]" />
              <span>Total Expenses</span>
            </div>
            <p className="text-lg sm:text-xl font-serif text-[#B87258] tabular-nums font-normal">
              {formatAmount(animatedExpense)}
            </p>
          </div>

          {/* Open Loans Notice */}
          <div className="col-span-2 sm:col-span-1 space-y-1">
            <div className="flex items-center gap-1 text-xs text-[rgba(236,228,211,0.6)] font-sans">
              <span className="w-2 h-2 rounded-full bg-[#6E7A86]" />
              <span>Open Loans</span>
            </div>
            <p className="text-lg sm:text-xl font-serif text-[#8E9BA8] tabular-nums font-normal">
              {formatAmount(totalOpenLoans)}
            </p>
          </div>
        </div>
      </div>
    </div>
  );
};
