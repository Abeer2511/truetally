import React, { useState } from 'react';
import { useLoans } from '../hooks/useLoans';
import { Card } from '../components/ui/Card';
import { Button } from '../components/ui/Button';
import { LoanLinkModal } from '../components/loans/LoanLinkModal';
import { useCurrency } from '../hooks/useCurrency';
import { Link, Unlink, CheckCircle2 } from 'lucide-react';
import { LoanSummaryItem, SettledLinkDetail } from '../context/MockDataContext';
import { Transaction } from '../types/models';

export const LoansPage: React.FC = () => {
  const { formatAmount } = useCurrency();
  const {
    loanSummaries,
    openLoans,
    unlinkedRepayments,
    settledLinks,
    linkTransfers,
    unlinkTransfer,
    totalOpenLoans,
    totalUnlinkedRepayments,
  } = useLoans();

  const [linkModalOpen, setLinkModalOpen] = useState(false);
  const [selectedOutId, setSelectedOutId] = useState<string | undefined>(undefined);

  const handleOpenLinkModal = (outId?: string) => {
    setSelectedOutId(outId);
    setLinkModalOpen(true);
  };

  const handleConfirmLink = (outId: string, inId: string, matchedAmount: number) => {
    linkTransfers(outId, inId, matchedAmount);
  };

  const handleUnlink = (linkId: string) => {
    if (window.confirm('Dissolve this settlement match and restore the outstanding balances?')) {
      unlinkTransfer(linkId);
    }
  };

  return (
    <div className="space-y-8 pb-16">
      {/* Header & Primary CTA */}
      <div className="flex flex-col sm:flex-row sm:items-center justify-between gap-4 border-b border-[rgba(236,228,211,0.08)] pb-5">
        <div>
          <h2 className="font-serif text-2xl font-normal text-[#ECE4D3] tracking-tight">
            Interpersonal Loans & Netting
          </h2>
          <p className="text-xs text-[rgba(236,228,211,0.5)] mt-1 font-sans">
            Track peer advances without distorting personal income or expenses.
          </p>
        </div>
        <div className="flex items-center gap-2">
          <Button
            variant="primary"
            size="sm"
            onClick={() => handleOpenLinkModal()}
            disabled={openLoans.length === 0 || unlinkedRepayments.length === 0}
          >
            <Link className="w-3.5 h-3.5 mr-1.5" />
            Reconcile / Link Loan
          </Button>
        </div>
      </div>

      {/* Top Metrics Cards */}
      <div className="grid grid-cols-1 sm:grid-cols-3 gap-4 font-sans">
        <div className="p-5 rounded bg-[#171511] border border-[rgba(236,228,211,0.08)]">
          <span className="text-[11px] text-[rgba(236,228,211,0.45)] uppercase tracking-wider block">
            Total Outstanding Owed To You
          </span>
          <p className="font-serif text-2xl font-normal text-[#ECE4D3] tabular-nums mt-1">
            {formatAmount(totalOpenLoans)}
          </p>
          <span className="text-[10px] text-[rgba(236,228,211,0.4)] mt-1 block">
            {openLoans.length} open advance{openLoans.length === 1 ? '' : 's'} across {loanSummaries.filter((s: LoanSummaryItem) => s.outstanding > 0).length} parties
          </span>
        </div>

        <div className="p-5 rounded bg-[#171511] border border-[rgba(236,228,211,0.08)]">
          <span className="text-[11px] text-[rgba(236,228,211,0.45)] uppercase tracking-wider block">
            Unlinked Inbound Repayments
          </span>
          <p className="font-serif text-2xl font-normal text-[#7A9B7A] tabular-nums mt-1">
            {formatAmount(totalUnlinkedRepayments)}
          </p>
          <span className="text-[10px] text-[rgba(236,228,211,0.4)] mt-1 block">
            {unlinkedRepayments.length} payment{unlinkedRepayments.length === 1 ? '' : 's'} available to match
          </span>
        </div>

        <div className="p-5 rounded bg-[#171511] border border-[rgba(236,228,211,0.08)]">
          <span className="text-[11px] text-[rgba(236,228,211,0.45)] uppercase tracking-wider block">
            Settled Loan History
          </span>
          <p className="font-serif text-2xl font-normal text-[#8E9BA8] tabular-nums mt-1">
            {settledLinks.length}
          </p>
          <span className="text-[10px] text-[rgba(236,228,211,0.4)] mt-1 block">
            Fully or partially reconciled pairings
          </span>
        </div>
      </div>

      {/* 1. Counterparty Balances Breakdown */}
      <Card
        title="Outstanding Balances by Counterparty"
        subtitle="Cumulative balance owed per friend or entity"
        noPadding
      >
        {loanSummaries.length === 0 ? (
          <div className="p-8 text-center text-xs text-[rgba(236,228,211,0.5)]">
            No loans or transfers recorded yet.
          </div>
        ) : (
          <div className="divide-y divide-[rgba(236,228,211,0.06)] font-sans text-xs">
            {loanSummaries.map((summary: LoanSummaryItem) => (
              <div
                key={summary.counterparty}
                className="px-5 py-4 flex flex-col sm:flex-row sm:items-center justify-between gap-3 hover:bg-[rgba(236,228,211,0.02)] transition-colors"
              >
                <div>
                  <div className="flex items-center gap-2">
                    <span className="font-medium text-[#ECE4D3] text-sm">
                      {summary.counterparty}
                    </span>
                    {summary.outstanding > 0 ? (
                      <span className="px-2 py-0.5 text-[10px] rounded bg-[rgba(194,164,104,0.12)] text-[#C2A468] border border-[rgba(194,164,104,0.25)]">
                        {summary.unsettledTxCount} Pending
                      </span>
                    ) : (
                      <span className="px-2 py-0.5 text-[10px] rounded bg-[rgba(94,122,94,0.12)] text-[#7A9B7A] border border-[rgba(94,122,94,0.25)]">
                        Fully Settled
                      </span>
                    )}
                  </div>
                  <p className="text-[11px] text-[rgba(236,228,211,0.4)] mt-0.5">
                    Original advances: {formatAmount(summary.totalLoaned)} • Settled so far: {formatAmount(summary.totalSettled)}
                  </p>
                </div>

                <div className="flex items-center gap-6 self-end sm:self-auto">
                  <div className="text-right">
                    <span className="text-[10px] text-[rgba(236,228,211,0.4)] block">
                      Remaining
                    </span>
                    <span className="font-mono text-base tabular-nums font-medium text-[#ECE4D3]">
                      {formatAmount(summary.outstanding)}
                    </span>
                  </div>

                  {summary.outstanding > 0 && (
                    <Button
                      variant="secondary"
                      size="sm"
                      onClick={() => handleOpenLinkModal(summary.openTransactions[0]?.id)}
                      className="text-xs"
                    >
                      Settle Balance
                    </Button>
                  )}
                </div>
              </div>
            ))}
          </div>
        )}
      </Card>

      {/* 2. Open Transfer-Out Rows Ready to Settle */}
      <Card
        title="Unsettled Advances (Transfer Out)"
        subtitle="Individual transfer-out transactions awaiting matching settlement"
        noPadding
      >
        {openLoans.length === 0 ? (
          <div className="p-8 text-center text-xs text-[rgba(236,228,211,0.5)]">
            <CheckCircle2 className="w-5 h-5 mx-auto mb-2 text-[#5E7A5E]" />
            All loan transactions have been completely settled.
          </div>
        ) : (
          <div className="divide-y divide-[rgba(236,228,211,0.06)] font-sans text-xs">
            {openLoans.map((loan: Transaction & { remainingAmount: number; linkedAmount: number }) => (
              <div
                key={loan.id}
                className="px-5 py-3.5 flex flex-col sm:flex-row sm:items-center justify-between gap-3 hover:bg-[rgba(236,228,211,0.02)] transition-colors"
              >
                <div>
                  <div className="flex items-center gap-2">
                    <span className="w-2 h-2 rounded-full bg-[#6E7A86]" />
                    <span className="font-medium text-[#ECE4D3]">{loan.counterparty}</span>
                    <span className="text-[10px] text-[rgba(236,228,211,0.4)]">
                      {loan.date}
                    </span>
                  </div>
                  <p className="text-[11px] text-[rgba(236,228,211,0.5)] mt-0.5 ml-4">
                    {loan.note || 'No memo specified'}
                  </p>
                </div>

                <div className="flex items-center justify-between sm:justify-end gap-4 self-stretch sm:self-auto pt-1 sm:pt-0 border-t sm:border-t-0 border-[rgba(236,228,211,0.04)]">
                  <div className="text-left sm:text-right">
                    <span className="font-mono text-sm tabular-nums text-[#ECE4D3] font-medium block">
                      {formatAmount(loan.remainingAmount)}
                    </span>
                    {loan.linkedAmount > 0 && (
                      <span className="text-[10px] text-[#C2A468] block">
                        Partially paid ({formatAmount(loan.linkedAmount)} repaid)
                      </span>
                    )}
                  </div>
                  <Button
                    variant="secondary"
                    size="sm"
                    onClick={() => handleOpenLinkModal(loan.id)}
                  >
                    Match
                  </Button>
                </div>
              </div>
            ))}
          </div>
        )}
      </Card>

      {/* 3. Settled Loans Audit History */}
      <Card
        title="Settled Pairs Audit"
        subtitle="Historic linkages between outgoing loans and incoming repayments"
        noPadding
      >
        {settledLinks.length === 0 ? (
          <div className="p-8 text-center text-xs text-[rgba(236,228,211,0.5)]">
            No reconciled settlement links recorded yet.
          </div>
        ) : (
          <>
            {/* Desktop Audit Table */}
            <div className="hidden md:block overflow-x-auto">
              <table className="w-full text-left font-sans text-xs border-collapse">
                <thead>
                  <tr className="border-b border-[rgba(236,228,211,0.08)] bg-[#13110D] text-[rgba(236,228,211,0.45)] uppercase tracking-wider text-[10px]">
                    <th className="py-3 px-5 font-medium">Settlement Date</th>
                    <th className="py-3 px-4 font-medium">Loan (Transfer Out)</th>
                    <th className="py-3 px-4 font-medium">Repayment (Transfer In)</th>
                    <th className="py-3 px-5 font-medium text-right">Matched Amount</th>
                    <th className="py-3 px-4 font-medium text-right">Action</th>
                  </tr>
                </thead>
                <tbody className="divide-y divide-[rgba(236,228,211,0.06)]">
                  {settledLinks.map((item: SettledLinkDetail) => (
                    <tr key={item.linkId} className="hover:bg-[rgba(236,228,211,0.02)] transition-colors">
                      <td className="py-3 px-5 text-[rgba(236,228,211,0.5)] tabular-nums">
                        {item.createdAt.split('T')[0]}
                      </td>
                      <td className="py-3 px-4">
                        <div className="font-medium text-[#ECE4D3]">{item.outTx.counterparty}</div>
                        <div className="text-[10px] text-[rgba(236,228,211,0.4)]">
                          {item.outTx.date} • Orig: {formatAmount(item.outTx.amount)}
                        </div>
                      </td>
                      <td className="py-3 px-4">
                        <div className="font-medium text-[#ECE4D3]">{item.inTx.counterparty}</div>
                        <div className="text-[10px] text-[rgba(236,228,211,0.4)]">
                          {item.inTx.date} • Received: {formatAmount(item.inTx.amount)}
                        </div>
                      </td>
                      <td className="py-3 px-5 text-right">
                        <span className="font-mono text-sm tabular-nums text-[#7A9B7A] font-medium">
                          {formatAmount(item.matchedAmount)}
                        </span>
                      </td>
                      <td className="py-3 px-4 text-right">
                        <button
                          onClick={() => handleUnlink(item.linkId)}
                          title="Unlink and restore balance"
                          className="p-1 text-[rgba(236,228,211,0.4)] hover:text-[#B87258] transition-colors"
                        >
                          <Unlink className="w-3.5 h-3.5" />
                        </button>
                      </td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>

            {/* Mobile Audit Cards View */}
            <div className="md:hidden divide-y divide-[rgba(236,228,211,0.06)]">
              {settledLinks.map((item: SettledLinkDetail) => (
                <div key={item.linkId} className="p-4 space-y-2.5 font-sans text-xs">
                  <div className="flex items-center justify-between gap-2">
                    <div className="flex items-center gap-1.5 min-w-0 font-medium text-[#ECE4D3] text-sm">
                      <span className="truncate">{item.outTx.counterparty}</span>
                      <span className="text-[#C2A468] text-xs">➔</span>
                      <span className="truncate">{item.inTx.counterparty}</span>
                    </div>
                    <span className="font-mono text-sm tabular-nums text-[#7A9B7A] font-medium shrink-0">
                      {formatAmount(item.matchedAmount)}
                    </span>
                  </div>

                  <div className="flex flex-wrap items-center justify-between gap-2 text-[11px] text-[rgba(236,228,211,0.45)]">
                    <span>Settled {item.createdAt.split('T')[0]}</span>
                    <span>
                      Loan: {formatAmount(item.outTx.amount)} • Repay: {formatAmount(item.inTx.amount)}
                    </span>
                  </div>

                  <div className="flex items-center justify-end pt-1.5 border-t border-[rgba(236,228,211,0.04)]">
                    <button
                      onClick={() => handleUnlink(item.linkId)}
                      className="text-xs text-[rgba(236,228,211,0.6)] hover:text-[#B87258] flex items-center gap-1.5 transition-colors"
                    >
                      <Unlink className="w-3 h-3" />
                      Unlink & Restore Balance
                    </button>
                  </div>
                </div>
              ))}
            </div>
          </>
        )}
      </Card>

      {/* Link Modal */}
      <LoanLinkModal
        isOpen={linkModalOpen}
        onClose={() => setLinkModalOpen(false)}
        openLoans={openLoans}
        unlinkedRepayments={unlinkedRepayments}
        onConfirmLink={handleConfirmLink}
        preselectedOutId={selectedOutId}
      />
    </div>
  );
};
