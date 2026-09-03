import React from 'react';
import { TransactionType } from '../../types/models';

interface TypeDotProps {
  type: TransactionType;
  showLabel?: boolean;
  className?: string;
}

export const TypeDot: React.FC<TypeDotProps> = ({ type, showLabel = true, className = '' }) => {
  const config = {
    INCOME: {
      dotColor: 'bg-[#5E7A5E]',
      shadow: 'shadow-[0_0_8px_rgba(94,122,94,0.4)]',
      label: 'Income',
      textColor: 'text-[rgba(236,228,211,0.85)]',
    },
    EXPENSE: {
      dotColor: 'bg-[#9C5B44]',
      shadow: 'shadow-[0_0_8px_rgba(156,91,68,0.4)]',
      label: 'Expense',
      textColor: 'text-[rgba(236,228,211,0.85)]',
    },
    TRANSFER_OUT: {
      dotColor: 'bg-[#6E7A86]',
      shadow: 'shadow-[0_0_8px_rgba(110,122,134,0.3)]',
      label: 'Transfer Out (Loan)',
      textColor: 'text-[rgba(236,228,211,0.85)]',
    },
    TRANSFER_IN: {
      dotColor: 'bg-[#6E7A86]',
      shadow: 'shadow-[0_0_8px_rgba(110,122,134,0.3)]',
      label: 'Transfer In (Repayment)',
      textColor: 'text-[rgba(236,228,211,0.85)]',
    },
  }[type];

  return (
    <div className={`inline-flex items-center gap-2 ${className}`} title={config.label}>
      <span
        className={`w-2 h-2 rounded-full shrink-0 ${config.dotColor} ${config.shadow}`}
        aria-hidden="true"
      />
      {showLabel && (
        <span className={`text-xs tracking-wide uppercase font-sans ${config.textColor}`}>
          {config.label}
        </span>
      )}
    </div>
  );
};
