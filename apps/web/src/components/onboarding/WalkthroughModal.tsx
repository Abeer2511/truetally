import React, { useState, useEffect } from 'react';
import { Modal } from '../ui/Modal';
import { Button } from '../ui/Button';
import { useCurrency } from '../../hooks/useCurrency';
import {
  Shield,
  ArrowRight,
  ArrowLeft,
  CheckCircle2,
  ArrowLeftRight,
  TrendingUp,
  FileSpreadsheet,
  Coins,
  Sparkles,
} from 'lucide-react';

interface WalkthroughModalProps {
  isOpen: boolean;
  onClose: () => void;
}

export const WalkthroughModal: React.FC<WalkthroughModalProps> = ({ isOpen, onClose }) => {
  const [currentStep, setCurrentStep] = useState(1);
  const { currencyConfig, formatAmount } = useCurrency();
  const totalSteps = 4;

  useEffect(() => {
    if (isOpen) {
      setCurrentStep(1);
    }
  }, [isOpen]);

  const handleNext = () => {
    if (currentStep < totalSteps) {
      setCurrentStep(currentStep + 1);
    } else {
      handleComplete();
    }
  };

  const handlePrev = () => {
    if (currentStep > 1) {
      setCurrentStep(currentStep - 1);
    }
  };

  const handleComplete = () => {
    localStorage.setItem('truetally_onboarded', 'true');
    onClose();
  };

  return (
    <Modal
      isOpen={isOpen}
      onClose={handleComplete}
      maxWidth="lg"
    >
      <div className="space-y-6 pt-1 font-sans">
        {/* Step Indicator & Header */}
        <div className="flex items-center justify-between border-b border-[rgba(236,228,211,0.08)] pb-3">
          <div className="flex items-center gap-2">
            <span className="inline-flex items-center justify-center w-5 h-5 rounded-full bg-[rgba(194,164,104,0.15)] text-[#C2A468] text-xs font-bold font-mono">
              {currentStep}
            </span>
            <span className="text-xs uppercase tracking-widest text-[#C2A468] font-semibold">
              Step {currentStep} of {totalSteps} — Welcome Tour
            </span>
          </div>
          <button
            onClick={handleComplete}
            className="text-xs text-[rgba(236,228,211,0.45)] hover:text-[#ECE4D3] transition-colors"
          >
            Skip Walkthrough
          </button>
        </div>

        {/* Step 1: Welcome & Private Bank Ledger Philosophy */}
        {currentStep === 1 && (
          <div className="space-y-4">
            <div className="p-6 rounded bg-[#13110D] border border-[rgba(236,228,211,0.08)] text-center relative overflow-hidden">
              <div className="w-14 h-14 mx-auto rounded-full bg-[rgba(194,164,104,0.1)] border border-[rgba(194,164,104,0.25)] flex items-center justify-center text-[#C2A468] mb-3">
                <span className="font-serif text-xl font-bold">TT</span>
              </div>
              <h3 className="font-serif text-2xl text-[#ECE4D3] font-normal">
                Welcome to truetally
              </h3>
              <p className="text-xs text-[rgba(236,228,211,0.6)] max-w-md mx-auto mt-2 leading-relaxed">
                A private financial statement built specifically for tracking personal expenses and friend-to-friend loan netting without SaaS clutter or generic dashboards.
              </p>
            </div>

            <div className="grid grid-cols-1 sm:grid-cols-3 gap-3 text-xs">
              <div className="p-3.5 rounded bg-[#171511] border border-[rgba(236,228,211,0.06)] space-y-1">
                <span className="text-[#C2A468] font-medium block">1. Private Statement</span>
                <p className="text-[11px] text-[rgba(236,228,211,0.5)] leading-relaxed">
                  Hairline dividers, Fraunces serif headlines, and tabular alignment like an exclusive bank record.
                </p>
              </div>
              <div className="p-3.5 rounded bg-[#171511] border border-[rgba(236,228,211,0.06)] space-y-1">
                <span className="text-[#7A9B7A] font-medium block">2. Strict Isolation</span>
                <p className="text-[11px] text-[rgba(236,228,211,0.5)] leading-relaxed">
                  Loans and repayments never contaminate your true income or personal expense calculations.
                </p>
              </div>
              <div className="p-3.5 rounded bg-[#171511] border border-[rgba(236,228,211,0.06)] space-y-1">
                <span className="text-[#8E9BA8] font-medium block">3. One-Click Netting</span>
                <p className="text-[11px] text-[rgba(236,228,211,0.5)] leading-relaxed">
                  Easily match outgoing advances against repayments, supporting full or partial settlements.
                </p>
              </div>
            </div>
          </div>
        )}

        {/* Step 2: The Core Rule — Transfers vs Income/Expense */}
        {currentStep === 2 && (
          <div className="space-y-4">
            <div>
              <h3 className="font-serif text-xl text-[#ECE4D3] font-normal">
                The Core Principle: Loans ≠ Expenses
              </h3>
              <p className="text-xs text-[rgba(236,228,211,0.6)] mt-1">
                Every transaction has a strictly audited classification:
              </p>
            </div>

            <div className="space-y-2.5">
              {/* Income */}
              <div className="p-3 rounded bg-[#14120E] border border-[rgba(94,122,94,0.25)] flex items-center justify-between text-xs">
                <div className="flex items-center gap-3">
                  <span className="w-2.5 h-2.5 rounded-full bg-[#5E7A5E]" />
                  <div>
                    <span className="font-medium text-[#7A9B7A]">INCOME (Inflows)</span>
                    <p className="text-[11px] text-[rgba(236,228,211,0.45)]">
                      Salary, consulting retainers, dividends. Counted positively towards your net position.
                    </p>
                  </div>
                </div>
                <span className="font-mono tabular-nums text-[#7A9B7A] font-medium">+ {formatAmount(8750)}</span>
              </div>

              {/* Expense */}
              <div className="p-3 rounded bg-[#14120E] border border-[rgba(156,91,68,0.25)] flex items-center justify-between text-xs">
                <div className="flex items-center gap-3">
                  <span className="w-2.5 h-2.5 rounded-full bg-[#9C5B44]" />
                  <div>
                    <span className="font-medium text-[#B87258]">EXPENSE (Outflows)</span>
                    <p className="text-[11px] text-[rgba(236,228,211,0.45)]">
                      Rent, groceries, dining, transit. Counted negatively towards your net position.
                    </p>
                  </div>
                </div>
                <span className="font-mono tabular-nums text-[#B87258] font-medium">- {formatAmount(3200)}</span>
              </div>

              {/* Transfer Out */}
              <div className="p-3 rounded bg-[#14120E] border border-[rgba(110,122,134,0.3)] flex items-center justify-between text-xs">
                <div className="flex items-center gap-3">
                  <span className="w-2.5 h-2.5 rounded-full bg-[#6E7A86]" />
                  <div>
                    <span className="font-medium text-[#8E9BA8]">TRANSFER_OUT (Temporary Loan)</span>
                    <p className="text-[11px] text-[rgba(236,228,211,0.45)]">
                      Fronting concert tickets or trip deposits for friends. <strong className="text-[#C2A468]">NOT an expense</strong>.
                    </p>
                  </div>
                </div>
                <span className="font-mono tabular-nums text-[#8E9BA8] font-medium">{formatAmount(850)}</span>
              </div>

              {/* Transfer In */}
              <div className="p-3 rounded bg-[#14120E] border border-[rgba(110,122,134,0.3)] flex items-center justify-between text-xs">
                <div className="flex items-center gap-3">
                  <span className="w-2.5 h-2.5 rounded-full bg-[#6E7A86]" />
                  <div>
                    <span className="font-medium text-[#8E9BA8]">TRANSFER_IN (Peer Repayment)</span>
                    <p className="text-[11px] text-[rgba(236,228,211,0.45)]">
                      A friend paying you back. <strong className="text-[#C2A468]">NOT taxable income</strong>.
                    </p>
                  </div>
                </div>
                <span className="font-mono tabular-nums text-[#8E9BA8] font-medium">+ {formatAmount(350)}</span>
              </div>
            </div>
          </div>
        )}

        {/* Step 3: Reconciling Peer Loans */}
        {currentStep === 3 && (
          <div className="space-y-4">
            <div>
              <h3 className="font-serif text-xl text-[#ECE4D3] font-normal">
                How Loan Netting Works
              </h3>
              <p className="text-xs text-[rgba(236,228,211,0.6)] mt-1">
                Close the loop on temporary peer advances in the Loans & Netting screen:
              </p>
            </div>

            <div className="p-5 rounded bg-[#14120E] border border-[rgba(236,228,211,0.08)] space-y-4">
              <div className="flex flex-col sm:flex-row sm:items-center justify-between gap-3 text-xs">
                <div className="p-3 bg-[#1A1713] rounded border border-[rgba(110,122,134,0.3)] flex-1">
                  <span className="text-[10px] uppercase text-[#6E7A86] block font-semibold">1. Open Advance (Out)</span>
                  <p className="font-medium text-[#ECE4D3] mt-0.5">Arthur Vance</p>
                  <p className="font-mono text-sm text-[#ECE4D3] tabular-nums mt-1 font-semibold">{formatAmount(850)}</p>
                </div>

                <div className="flex items-center justify-center">
                  <div className="w-8 h-8 rounded-full bg-[rgba(194,164,104,0.12)] border border-[#C2A468] flex items-center justify-center text-[#C2A468]">
                    <ArrowLeftRight className="w-4 h-4" />
                  </div>
                </div>

                <div className="p-3 bg-[#1A1713] rounded border border-[rgba(94,122,94,0.3)] flex-1">
                  <span className="text-[10px] uppercase text-[#7A9B7A] block font-semibold">2. Repayment (In)</span>
                  <p className="font-medium text-[#ECE4D3] mt-0.5">Sophie Moreau</p>
                  <p className="font-mono text-sm text-[#7A9B7A] tabular-nums mt-1 font-semibold">{formatAmount(350)}</p>
                </div>
              </div>

              <div className="p-3 bg-[rgba(194,164,104,0.08)] rounded border border-[rgba(194,164,104,0.2)] text-xs text-[rgba(236,228,211,0.7)] space-y-1">
                <span className="text-[#C2A468] font-medium block">Partial Settlement Supported:</span>
                <p className="text-[11px] leading-relaxed">
                  When you match Arthur's {formatAmount(850)} advance with a {formatAmount(350)} repayment, truetally automatically logs the reconciled pair and leaves Arthur with exactly {formatAmount(500)} remaining balance!
                </p>
              </div>
            </div>
          </div>
        )}

        {/* Step 4: Currency Selection & Tools */}
        {currentStep === 4 && (
          <div className="space-y-4">
            <div>
              <h3 className="font-serif text-xl text-[#ECE4D3] font-normal">
                Configured For You: Rupee Currency ({currencyConfig.symbol})
              </h3>
              <p className="text-xs text-[rgba(236,228,211,0.6)] mt-1">
                Your demo instance is preset to Indian Rupee ({currencyConfig.symbol}) with full flexibility:
              </p>
            </div>

            <div className="grid grid-cols-1 sm:grid-cols-2 gap-3 text-xs">
              <div className="p-4 rounded bg-[#14120E] border border-[rgba(236,228,211,0.08)] space-y-1.5">
                <Coins className="w-5 h-5 text-[#C2A468]" />
                <span className="font-medium text-[#ECE4D3] block">Currency Configuration</span>
                <p className="text-[11px] text-[rgba(236,228,211,0.5)] leading-relaxed">
                  Configure your primary currency anytime within <strong>Settings</strong> to switch between ₹ INR, $ USD, € EUR, or £ GBP.
                </p>
              </div>

              <div className="p-4 rounded bg-[#14120E] border border-[rgba(236,228,211,0.08)] space-y-1.5">
                <FileSpreadsheet className="w-5 h-5 text-[#7A9B7A]" />
                <span className="font-medium text-[#ECE4D3] block">CSV Statement Ingestion</span>
                <p className="text-[11px] text-[rgba(236,228,211,0.5)] leading-relaxed">
                  Import bank CSV statements in a 3-step wizard with automatic batch tracking so you never lose an audit trail.
                </p>
              </div>
            </div>

            <div className="p-3.5 bg-[#171511] rounded border border-[rgba(236,228,211,0.08)] text-center">
              <p className="text-xs text-[rgba(236,228,211,0.7)]">
                You can replay this tour anytime from the top bar or from <strong className="text-[#C2A468]">Settings</strong>.
              </p>
            </div>
          </div>
        )}

        {/* Footer Navigation */}
        <div className="flex items-center justify-between pt-4 border-t border-[rgba(236,228,211,0.08)]">
          {/* Progress dots */}
          <div className="flex items-center gap-1.5">
            {[1, 2, 3, 4].map((step) => (
              <button
                key={step}
                onClick={() => setCurrentStep(step)}
                className={`w-2 h-2 rounded-full transition-colors ${
                  currentStep === step ? 'bg-[#C2A468] w-4' : 'bg-[rgba(236,228,211,0.2)] hover:bg-[rgba(236,228,211,0.4)]'
                }`}
                aria-label={`Go to step ${step}`}
              />
            ))}
          </div>

          <div className="flex items-center gap-2">
            {currentStep > 1 && (
              <Button variant="secondary" size="sm" onClick={handlePrev}>
                <ArrowLeft className="w-3.5 h-3.5 mr-1" />
                Back
              </Button>
            )}
            <Button variant="primary" size="sm" onClick={handleNext}>
              {currentStep === totalSteps ? (
                <>
                  <CheckCircle2 className="w-3.5 h-3.5 mr-1" />
                  Enter Ledger
                </>
              ) : (
                <>
                  Continue
                  <ArrowRight className="w-3.5 h-3.5 ml-1" />
                </>
              )}
            </Button>
          </div>
        </div>
      </div>
    </Modal>
  );
};
