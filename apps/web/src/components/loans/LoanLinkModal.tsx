import React, { useState } from 'react';
import { Modal } from '../ui/Modal';
import { Button } from '../ui/Button';
import { Input } from '../ui/Input';
import { Transaction } from '../../types/models';
import { UnlinkedRepayment } from '../../context/MockDataContext';
import { useCurrency } from '../../hooks/useCurrency';
import { Check, ArrowRight, Link as LinkIcon } from 'lucide-react';

interface LoanLinkModalProps {
  isOpen: boolean;
  onClose: () => void;
  openLoans: Array<Transaction & { remainingAmount: number; linkedAmount: number }>;
  unlinkedRepayments: UnlinkedRepayment[];
  onConfirmLink: (outId: string, inId: string, matchedAmount: number) => void;
  preselectedOutId?: string;
}

export const LoanLinkModal: React.FC<LoanLinkModalProps> = ({
  isOpen,
  onClose,
  openLoans,
  unlinkedRepayments,
  onConfirmLink,
  preselectedOutId,
}) => {
  const { currencyConfig, formatAmount } = useCurrency();
  const [selectedOutId, setSelectedOutId] = useState<string>(preselectedOutId || (openLoans[0]?.id || ''));
  const [selectedInId, setSelectedInId] = useState<string>(unlinkedRepayments[0]?.id || '');
  const [matchAmount, setMatchAmount] = useState<string>('');
  const [isSettlingAnim, setIsSettlingAnim] = useState<boolean>(false);

  // Sync selected outId
  React.useEffect(() => {
    if (preselectedOutId) {
      setSelectedOutId(preselectedOutId);
    } else if (openLoans.length > 0 && !selectedOutId) {
      setSelectedOutId(openLoans[0].id);
    }
  }, [preselectedOutId, openLoans, selectedOutId]);

  React.useEffect(() => {
    if (unlinkedRepayments.length > 0 && !selectedInId) {
      setSelectedInId(unlinkedRepayments[0].id);
    }
  }, [unlinkedRepayments, selectedInId]);

  const selectedOut = openLoans.find((l) => l.id === selectedOutId);
  const selectedIn = unlinkedRepayments.find((r) => r.id === selectedInId);

  // Calculate default match amount whenever selections change
  React.useEffect(() => {
    if (selectedOut && selectedIn) {
      const maxMatch = Math.min(selectedOut.remainingAmount, selectedIn.remainingUnlinkedAmount);
      setMatchAmount(maxMatch.toFixed(2));
    }
  }, [selectedOut, selectedIn]);

  const handleLinkSubmit = (e: React.FormEvent) => {
    e.preventDefault();
    if (!selectedOut || !selectedIn) return;

    const amount = parseFloat(matchAmount);
    if (isNaN(amount) || amount <= 0) return;

    // Trigger orchestrated row sliding animation
    setIsSettlingAnim(true);

    setTimeout(() => {
      onConfirmLink(selectedOut.id, selectedIn.id, amount);
      setIsSettlingAnim(false);
      onClose();
    }, 900);
  };

  return (
    <Modal
      isOpen={isOpen}
      onClose={onClose}
      title="Settle & Reconcile Loan"
      description="Match an outstanding loan advance with a repayment received."
      maxWidth="lg"
    >
      <form onSubmit={handleLinkSubmit} className="space-y-6 pt-1">
        {isSettlingAnim ? (
          /* The orchestrated settling animation: rows slide together with settling checkmark */
          <div className="py-12 flex flex-col items-center justify-center space-y-4">
            <div className="flex items-center gap-4 animate-pulse">
              <div className="px-4 py-2 bg-[#1B1914] border border-[#6E7A86] rounded text-xs">
                {selectedOut?.counterparty} ({formatAmount(parseFloat(matchAmount) || 0)})
              </div>
              <ArrowRight className="w-4 h-4 text-[#C2A468]" />
              <div className="px-4 py-2 bg-[#1B1914] border border-[#5E7A5E] rounded text-xs">
                {selectedIn?.counterparty} ({formatAmount(parseFloat(matchAmount) || 0)})
              </div>
            </div>
            <div className="w-12 h-12 rounded-full bg-[#5E7A5E]/20 border border-[#5E7A5E] flex items-center justify-center text-[#7A9B7A] transition-all transform scale-110">
              <Check className="w-6 h-6" />
            </div>
            <p className="font-serif text-sm text-[#ECE4D3]">
              Reconciling transfer pair in ledger...
            </p>
          </div>
        ) : (
          <>
            {/* Pick Outgoing Loan */}
            <div className="space-y-2">
              <label className="text-xs font-sans font-medium text-[rgba(236,228,211,0.7)] tracking-wide">
                1. Select Outstanding Loan (Transfer Out)
              </label>
              {openLoans.length === 0 ? (
                <p className="text-xs text-[rgba(236,228,211,0.4)] italic">
                  No outstanding loans require settlement.
                </p>
              ) : (
                <div className="grid grid-cols-1 gap-2 max-h-44 overflow-y-auto">
                  {openLoans.map((loan) => (
                    <div
                      key={loan.id}
                      onClick={() => setSelectedOutId(loan.id)}
                      className={`p-3 rounded border text-xs cursor-pointer transition-colors flex items-center justify-between ${
                        selectedOutId === loan.id
                          ? 'bg-[rgba(194,164,104,0.12)] border-[#C2A468] text-[#ECE4D3]'
                          : 'bg-[#14120E] border-[rgba(236,228,211,0.08)] text-[rgba(236,228,211,0.7)] hover:border-[rgba(236,228,211,0.2)]'
                      }`}
                    >
                      <div>
                        <div className="font-medium text-[#ECE4D3]">{loan.counterparty}</div>
                        <div className="text-[10px] text-[rgba(236,228,211,0.4)]">
                          {loan.date} • {loan.note || 'No note'}
                        </div>
                      </div>
                      <div className="text-right">
                        <div className="font-mono tabular-nums text-[#ECE4D3] font-medium">
                          {formatAmount(loan.remainingAmount)}
                        </div>
                        <div className="text-[10px] text-[rgba(236,228,211,0.4)]">
                          Orig: {formatAmount(loan.amount)}
                        </div>
                      </div>
                    </div>
                  ))}
                </div>
              )}
            </div>

            {/* Pick Incoming Repayment */}
            <div className="space-y-2">
              <label className="text-xs font-sans font-medium text-[rgba(236,228,211,0.7)] tracking-wide">
                2. Select Available Repayment (Transfer In)
              </label>
              {unlinkedRepayments.length === 0 ? (
                <div className="p-3 bg-[#14120E] rounded border border-[rgba(236,228,211,0.08)] text-xs text-[rgba(236,228,211,0.5)]">
                  No unlinked repayments found. Record a "Transfer In" first to settle.
                </div>
              ) : (
                <div className="grid grid-cols-1 gap-2 max-h-44 overflow-y-auto">
                  {unlinkedRepayments.map((repay) => (
                    <div
                      key={repay.id}
                      onClick={() => setSelectedInId(repay.id)}
                      className={`p-3 rounded border text-xs cursor-pointer transition-colors flex items-center justify-between ${
                        selectedInId === repay.id
                          ? 'bg-[rgba(94,122,94,0.15)] border-[#5E7A5E] text-[#ECE4D3]'
                          : 'bg-[#14120E] border-[rgba(236,228,211,0.08)] text-[rgba(236,228,211,0.7)] hover:border-[rgba(236,228,211,0.2)]'
                      }`}
                    >
                      <div>
                        <div className="font-medium text-[#ECE4D3]">{repay.counterparty}</div>
                        <div className="text-[10px] text-[rgba(236,228,211,0.4)]">
                          {repay.date} • {repay.note || 'Repayment'}
                        </div>
                      </div>
                      <div className="text-right">
                        <div className="font-mono tabular-nums text-[#7A9B7A] font-medium">
                          {formatAmount(repay.remainingUnlinkedAmount)}
                        </div>
                        <div className="text-[10px] text-[rgba(236,228,211,0.4)]">Available</div>
                      </div>
                    </div>
                  ))}
                </div>
              )}
            </div>

            {/* Matched Amount (Supports Partial Settlements) */}
            <div className="pt-2 border-t border-[rgba(236,228,211,0.08)]">
              <Input
                label={`Matched Settlement Amount (${currencyConfig.symbol})`}
                type="number"
                step="0.01"
                min="0.01"
                max={
                  selectedOut && selectedIn
                    ? Math.min(selectedOut.remainingAmount, selectedIn.remainingUnlinkedAmount)
                    : undefined
                }
                value={matchAmount}
                onChange={(e) => setMatchAmount(e.target.value)}
                hint="Supports partial payments. Outstanding balance will update automatically."
              />
            </div>

            {/* Footer buttons */}
            <div className="flex justify-end gap-3 pt-4 border-t border-[rgba(236,228,211,0.08)]">
              <Button type="button" variant="secondary" onClick={onClose}>
                Cancel
              </Button>
              <Button
                type="submit"
                variant="primary"
                disabled={!selectedOut || !selectedIn || !matchAmount || parseFloat(matchAmount) <= 0}
              >
                <LinkIcon className="w-3.5 h-3.5 mr-1.5" />
                Confirm & Reconcile
              </Button>
            </div>
          </>
        )}
      </form>
    </Modal>
  );
};
