import React, { useState } from 'react';
import { Card } from '../components/ui/Card';
import { Button } from '../components/ui/Button';
import { Input } from '../components/ui/Input';
import { Select } from '../components/ui/Select';
import { Modal } from '../components/ui/Modal';
import { TypeDot } from '../components/ui/TypeDot';
import { useCurrency } from '../hooks/useCurrency';

export const StyleGuidePage: React.FC = () => {
  const { formatAmount } = useCurrency();
  const [modalOpen, setModalOpen] = useState(false);
  const [testInput, setTestInput] = useState('Arthur Vance');
  const [testSelect, setTestSelect] = useState('TRANSFER_OUT');

  const swatches = [
    { name: 'Ink', hex: '#15130F', role: 'Base Canvas', textColor: '#ECE4D3' },
    { name: 'Parchment', hex: '#ECE4D3', role: 'Primary Typography', textColor: '#15130F' },
    { name: 'Brass', hex: '#C2A468', role: 'Singular Accent & Focus', textColor: '#15130F' },
    { name: 'Moss', hex: '#5E7A5E', role: 'Income / Inflow (+)', textColor: '#ECE4D3' },
    { name: 'Rust', hex: '#9C5B44', role: 'Expense / Outflow (-)', textColor: '#ECE4D3' },
    { name: 'Slate', hex: '#6E7A86', role: 'Transfer / Interpersonal', textColor: '#ECE4D3' },
  ];

  return (
    <div className="space-y-10 pb-16">
      {/* Intro */}
      <div className="border-b border-[rgba(236,228,211,0.08)] pb-6">
        <span className="text-[11px] uppercase tracking-widest text-[#C2A468] font-semibold">
          Internal Specification
        </span>
        <h1 className="font-serif text-3xl sm:text-4xl text-[#ECE4D3] font-normal mt-1">
          Private Bank Statement Design System
        </h1>
        <p className="text-sm text-[rgba(236,228,211,0.6)] mt-2 max-w-2xl font-sans leading-relaxed">
          The visual language of truetally draws inspiration from private vault ledgers and bespoke fiduciary statements: high contrast, hairline dividers, tabular numbers, and disciplined restrained accents.
        </p>
      </div>

      {/* 1. Palette Swatches */}
      <section className="space-y-4">
        <h2 className="font-serif text-xl text-[#ECE4D3] font-normal">01 / Palette Tokens</h2>
        <div className="grid grid-cols-2 sm:grid-cols-3 lg:grid-cols-6 gap-3">
          {swatches.map((swatch) => (
            <div
              key={swatch.name}
              className="p-4 rounded border border-[rgba(236,228,211,0.08)] bg-[#171511] flex flex-col justify-between h-36"
            >
              <div
                className="w-full h-12 rounded border border-black/20"
                style={{ backgroundColor: swatch.hex }}
              />
              <div>
                <p className="font-serif text-sm text-[#ECE4D3] font-medium">{swatch.name}</p>
                <p className="text-xs font-mono text-[rgba(236,228,211,0.5)]">{swatch.hex}</p>
                <p className="text-[10px] text-[rgba(236,228,211,0.4)] mt-0.5">{swatch.role}</p>
              </div>
            </div>
          ))}
        </div>
      </section>

      {/* 2. Typography Scale */}
      <section className="space-y-4">
        <h2 className="font-serif text-xl text-[#ECE4D3] font-normal">02 / Typography & Tabular Numerals</h2>
        <Card>
          <div className="space-y-6">
            <div className="border-b border-[rgba(236,228,211,0.08)] pb-4">
              <span className="text-xs text-[rgba(236,228,211,0.4)] uppercase tracking-wider block mb-1">
                Hero Headline (Fraunces Display Serif)
              </span>
              <p className="font-serif text-4xl text-[#ECE4D3] font-light">
                {formatAmount(15639.10, true)}
              </p>
            </div>

            <div className="border-b border-[rgba(236,228,211,0.08)] pb-4">
              <span className="text-xs text-[rgba(236,228,211,0.4)] uppercase tracking-wider block mb-1">
                Secondary Section Titles (Fraunces Serif)
              </span>
              <h3 className="font-serif text-xl text-[#ECE4D3]">
                Interpersonal Loan Ledger & Settlement Loop
              </h3>
            </div>

            <div>
              <span className="text-xs text-[rgba(236,228,211,0.4)] uppercase tracking-wider block mb-1">
                Tabular Numbers Alignment Demonstration
              </span>
              <p className="text-xs text-[rgba(236,228,211,0.6)] mb-3">
                Strict mono-width numeric figures ensure decimals align across rows:
              </p>
              <div className="bg-[#14120E] p-4 rounded border border-[rgba(236,228,211,0.08)] font-sans max-w-sm">
                <div className="flex justify-between py-1 border-b border-[rgba(236,228,211,0.05)]">
                  <span className="text-xs text-[rgba(236,228,211,0.7)]">Executive Salary</span>
                  <span className="text-xs tabular-nums text-[#5E7A5E] font-medium">+ {formatAmount(8750.00)}</span>
                </div>
                <div className="flex justify-between py-1 border-b border-[rgba(236,228,211,0.05)]">
                  <span className="text-xs text-[rgba(236,228,211,0.7)]">Mayfair Residence</span>
                  <span className="text-xs tabular-nums text-[#9C5B44] font-medium">- {formatAmount(3200.00)}</span>
                </div>
                <div className="flex justify-between py-1">
                  <span className="text-xs text-[rgba(236,228,211,0.7)]">Chamonix Advance</span>
                  <span className="text-xs tabular-nums text-[#6E7A86] font-medium">{formatAmount(850.00)}</span>
                </div>
              </div>
            </div>
          </div>
        </Card>
      </section>

      {/* 3. Semantic Dots & Transaction Indicators */}
      <section className="space-y-4">
        <h2 className="font-serif text-xl text-[#ECE4D3] font-normal">03 / Semantic Indicators (Dots vs Badges)</h2>
        <Card>
          <div className="grid grid-cols-1 sm:grid-cols-2 lg:grid-cols-4 gap-4">
            <div className="p-3 bg-[#14120E] rounded border border-[rgba(236,228,211,0.06)]">
              <TypeDot type="INCOME" />
              <p className="text-[11px] text-[rgba(236,228,211,0.45)] mt-1.5">
                Positive cash inflow counted in net totals.
              </p>
            </div>
            <div className="p-3 bg-[#14120E] rounded border border-[rgba(236,228,211,0.06)]">
              <TypeDot type="EXPENSE" />
              <p className="text-[11px] text-[rgba(236,228,211,0.45)] mt-1.5">
                Direct outflow counted against net position.
              </p>
            </div>
            <div className="p-3 bg-[#14120E] rounded border border-[rgba(236,228,211,0.06)]">
              <TypeDot type="TRANSFER_OUT" />
              <p className="text-[11px] text-[rgba(236,228,211,0.45)] mt-1.5">
                Fronted funds to friends. Excluded from expense totals.
              </p>
            </div>
            <div className="p-3 bg-[#14120E] rounded border border-[rgba(236,228,211,0.06)]">
              <TypeDot type="TRANSFER_IN" />
              <p className="text-[11px] text-[rgba(236,228,211,0.45)] mt-1.5">
                Repayment received. Excluded from income totals.
              </p>
            </div>
          </div>
        </Card>
      </section>

      {/* 4. Base Components */}
      <section className="space-y-4">
        <h2 className="font-serif text-xl text-[#ECE4D3] font-normal">04 / Form & Action Controls</h2>
        <Card>
          <div className="space-y-6">
            <div>
              <span className="text-xs text-[rgba(236,228,211,0.4)] uppercase tracking-wider block mb-3">
                Button States
              </span>
              <div className="flex flex-wrap items-center gap-3">
                <Button variant="primary" size="sm">Primary Brass SM</Button>
                <Button variant="primary" size="md">Primary Brass MD</Button>
                <Button variant="secondary" size="md">Secondary Hairline</Button>
                <Button variant="ghost" size="md">Ghost Link</Button>
                <Button variant="danger" size="md">Danger Action</Button>
                <Button variant="primary" size="md" disabled>Disabled State</Button>
              </div>
            </div>

            <div className="grid grid-cols-1 sm:grid-cols-2 gap-4 pt-4 border-t border-[rgba(236,228,211,0.08)]">
              <Input
                label="Counterparty"
                value={testInput}
                onChange={(e) => setTestInput(e.target.value)}
                hint="Entity or acquaintance involved"
              />
              <Select
                label="Transaction Type"
                value={testSelect}
                onChange={(e) => setTestSelect(e.target.value)}
                options={[
                  { value: 'INCOME', label: 'Income (Inflow)' },
                  { value: 'EXPENSE', label: 'Expense (Outflow)' },
                  { value: 'TRANSFER_OUT', label: 'Transfer Out (Temporary Loan)' },
                  { value: 'TRANSFER_IN', label: 'Transfer In (Repayment)' },
                ]}
              />
            </div>

            <div className="pt-2">
              <Button variant="secondary" onClick={() => setModalOpen(true)}>
                Test Interactive Modal Dialogue
              </Button>
            </div>
          </div>
        </Card>
      </section>

      {/* Sample Modal */}
      <Modal
        isOpen={modalOpen}
        onClose={() => setModalOpen(false)}
        title="Bespoke Confirmation"
        description="A verification prompt adhering to understated bank statement styling."
      >
        <div className="space-y-4 py-2">
          <p className="text-sm text-[rgba(236,228,211,0.8)]">
            Modal windows feature a soft scale/fade animation, clear keyboard dismissal with Escape, and accessible focus treatment.
          </p>
          <div className="flex justify-end gap-3 pt-4 border-t border-[rgba(236,228,211,0.08)]">
            <Button variant="secondary" onClick={() => setModalOpen(false)}>
              Dismiss
            </Button>
            <Button variant="primary" onClick={() => setModalOpen(false)}>
              Acknowledge
            </Button>
          </div>
        </div>
      </Modal>
    </div>
  );
};
