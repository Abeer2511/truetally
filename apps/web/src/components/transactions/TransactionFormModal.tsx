import React, { useState, useEffect } from 'react';
import { Modal } from '../ui/Modal';
import { Input } from '../ui/Input';
import { Select } from '../ui/Select';
import { Button } from '../ui/Button';
import { Transaction, TransactionType, RecurrenceFrequency } from '../../types/models';
import { useCategories } from '../../hooks/useCategories';
import { useCurrency } from '../../hooks/useCurrency';
import { RotateCw, Layers } from 'lucide-react';

interface TransactionFormModalProps {
  isOpen: boolean;
  onClose: () => void;
  onSubmit: (data: {
    type: TransactionType;
    counterparty: string;
    amount: number;
    date: string;
    categoryId?: string | null;
    note?: string;
    isRecurring?: boolean;
    recurringFrequency?: RecurrenceFrequency;
  }) => void;
  initialData?: Transaction | null;
  onSwitchToBatch?: () => void;
}

export const TransactionFormModal: React.FC<TransactionFormModalProps> = ({
  isOpen,
  onClose,
  onSubmit,
  initialData,
  onSwitchToBatch,
}) => {
  const { categories, incomeCategories, expenseCategories } = useCategories();
  const { currencyConfig } = useCurrency();

  const [type, setType] = useState<TransactionType>('EXPENSE');
  const [counterparty, setCounterparty] = useState('');
  const [amount, setAmount] = useState('');
  const [date, setDate] = useState(() => new Date().toISOString().split('T')[0]);
  const [categoryId, setCategoryId] = useState('');
  const [note, setNote] = useState('');
  const [isRecurring, setIsRecurring] = useState(false);
  const [recurringFrequency, setRecurringFrequency] = useState<RecurrenceFrequency>('MONTHLY');
  const [errors, setErrors] = useState<Record<string, string>>({});

  useEffect(() => {
    if (initialData) {
      setType(initialData.type);
      setCounterparty(initialData.counterparty);
      setAmount(initialData.amount.toString());
      setDate(initialData.date);
      setCategoryId(initialData.categoryId || '');
      setNote(initialData.note || '');
      setIsRecurring(Boolean(initialData.isRecurring));
      setRecurringFrequency(initialData.recurringFrequency || 'MONTHLY');
    } else {
      setType('EXPENSE');
      setCounterparty('');
      setAmount('');
      setDate(new Date().toISOString().split('T')[0]);
      setCategoryId('');
      setNote('');
      setIsRecurring(false);
      setRecurringFrequency('MONTHLY');
    }
    setErrors({});
  }, [initialData, isOpen]);

  const handleSubmit = (e: React.FormEvent) => {
    e.preventDefault();
    const newErrors: Record<string, string> = {};

    if (!counterparty.trim()) {
      newErrors.counterparty = 'Counterparty is required.';
    }
    const numAmount = parseFloat(amount);
    if (isNaN(numAmount) || numAmount <= 0) {
      newErrors.amount = 'Please enter a valid positive amount.';
    }
    if (!date) {
      newErrors.date = 'Date is required.';
    }

    if (Object.keys(newErrors).length > 0) {
      setErrors(newErrors);
      return;
    }

    onSubmit({
      type,
      counterparty: counterparty.trim(),
      amount: numAmount,
      date,
      categoryId: type === 'TRANSFER_OUT' || type === 'TRANSFER_IN' ? null : (categoryId || null),
      note: note.trim() || undefined,
      isRecurring: type === 'EXPENSE' ? isRecurring : undefined,
      recurringFrequency: type === 'EXPENSE' && isRecurring ? recurringFrequency : undefined,
    });

    onClose();
  };

  const isTransfer = type === 'TRANSFER_OUT' || type === 'TRANSFER_IN';
  const filteredCategories = type === 'INCOME' ? incomeCategories : expenseCategories;

  return (
    <Modal
      isOpen={isOpen}
      onClose={onClose}
      title={initialData ? 'Modify Ledger Entry' : 'Record Transaction'}
      description="All amounts are positive; sign and netting behavior are governed by type."
      maxWidth="md"
    >
      <form onSubmit={handleSubmit} className="space-y-4 pt-1">
        {/* Switch to Batch Entry mode option */}
        {!initialData && onSwitchToBatch && (
          <div className="p-2.5 rounded bg-[rgba(194,164,104,0.06)] border border-[rgba(194,164,104,0.18)] flex items-center justify-between text-xs font-sans">
            <span className="text-[rgba(236,228,211,0.7)] flex items-center gap-1.5">
              <Layers className="w-3.5 h-3.5 text-[#C2A468]" />
              Need to record multiple expenses at once?
            </span>
            <button
              type="button"
              onClick={() => {
                onClose();
                onSwitchToBatch();
              }}
              className="text-[#C2A468] hover:text-[#D4BA7B] font-medium underline underline-offset-2 transition-colors cursor-pointer text-xs"
            >
              Open Batch Entry →
            </button>
          </div>
        )}

        {/* Type Selector Segmented Tabs */}
        <div className="space-y-1.5">
          <label className="text-xs font-sans font-medium text-[rgba(236,228,211,0.7)] tracking-wide">
            Transaction Classification
          </label>
          <div className="grid grid-cols-2 sm:grid-cols-4 gap-1.5 p-1 bg-[#14120E] border border-[rgba(236,228,211,0.1)] rounded">
            {[
              { id: 'INCOME', label: 'Income', dot: 'bg-[#5E7A5E]' },
              { id: 'EXPENSE', label: 'Expense', dot: 'bg-[#9C5B44]' },
              { id: 'TRANSFER_OUT', label: 'Loan Out', dot: 'bg-[#6E7A86]' },
              { id: 'TRANSFER_IN', label: 'Repay In', dot: 'bg-[#6E7A86]' },
            ].map((t) => (
              <button
                type="button"
                key={t.id}
                onClick={() => {
                  setType(t.id as TransactionType);
                  setCategoryId('');
                }}
                className={`flex items-center justify-center gap-1.5 py-1.5 px-2 rounded text-xs font-sans transition-colors ${
                  type === t.id
                    ? 'bg-[#221E18] text-[#ECE4D3] border border-[rgba(236,228,211,0.2)] font-medium shadow-xs'
                    : 'text-[rgba(236,228,211,0.5)] hover:text-[#ECE4D3] border border-transparent'
                }`}
              >
                <span className={`w-1.5 h-1.5 rounded-full ${t.dot}`} />
                <span>{t.label}</span>
              </button>
            ))}
          </div>
        </div>

        {/* Counterparty */}
        <Input
          label="Counterparty"
          value={counterparty}
          onChange={(e) => setCounterparty(e.target.value)}
          placeholder={isTransfer ? 'e.g. Arthur Vance' : 'e.g. Acutis Advisory Partners'}
          error={errors.counterparty}
          hint={isTransfer ? 'The person fronted funds or repaying you' : 'Who paid you or who you paid'}
        />

        {/* Amount & Date in 2 columns */}
        <div className="grid grid-cols-1 sm:grid-cols-2 gap-4">
          <Input
            label={`Amount (${currencyConfig.symbol})`}
            type="number"
            step="0.01"
            min="0.01"
            value={amount}
            onChange={(e) => setAmount(e.target.value)}
            placeholder="0.00"
            error={errors.amount}
          />
          <Input
            label="Transaction Date"
            type="date"
            value={date}
            onChange={(e) => setDate(e.target.value)}
            error={errors.date}
          />
        </div>

        {/* Category (if not transfer) */}
        {!isTransfer ? (
          <Select
            label="Category"
            value={categoryId}
            onChange={(e) => setCategoryId(e.target.value)}
          >
            <option value="" className="bg-[#191612]">Uncategorized</option>
            {filteredCategories.map((c) => (
              <option key={c.id} value={c.id} className="bg-[#191612]">
                {c.name}
              </option>
            ))}
          </Select>
        ) : (
          <div className="p-3 rounded bg-[#13110D] border border-[rgba(236,228,211,0.06)] text-xs text-[rgba(236,228,211,0.5)]">
            <span className="text-[#C2A468] font-medium">Interpersonal Loan Note: </span>
            Transfers are tracked in the Loans & Netting ledger and do not alter your net income/expense calculations.
          </div>
        )}
        {/* Recurrence Control for Expenses */}
        {type === 'EXPENSE' && (
          <div className="p-3.5 rounded bg-[#161410] border border-[rgba(236,228,211,0.08)] space-y-3 font-sans">
            <div className="flex items-center justify-between">
              <div className="flex items-center gap-2">
                <RotateCw className={`w-4 h-4 transition-colors ${isRecurring ? 'text-[#C2A468]' : 'text-[rgba(236,228,211,0.4)]'}`} />
                <div>
                  <span className="text-xs font-medium text-[#ECE4D3] block">
                    Make Recurring Expense
                  </span>
                  <span className="text-[10px] text-[rgba(236,228,211,0.45)]">
                    Cadence frequency controls for periodic outlays
                  </span>
                </div>
              </div>
              <label className="relative inline-flex items-center cursor-pointer">
                <input
                  type="checkbox"
                  checked={isRecurring}
                  onChange={(e) => setIsRecurring(e.target.checked)}
                  className="sr-only peer"
                />
                <div className="w-9 h-5 bg-[#1F1C16] border border-[rgba(236,228,211,0.2)] peer-focus:outline-none rounded-full peer peer-checked:after:translate-x-full peer-checked:after:border-white after:content-[''] after:absolute after:top-[2px] after:left-[2px] after:bg-[#ECE4D3] after:border-[rgba(236,228,211,0.3)] after:border after:rounded-full after:h-4 after:w-4 after:transition-all peer-checked:bg-[#C2A468]"></div>
              </label>
            </div>

            {/* Expanded Frequency Control */}
            {isRecurring && (
              <div className="pt-2.5 border-t border-[rgba(236,228,211,0.06)] grid grid-cols-1 sm:grid-cols-2 gap-3">
                <Select
                  label="Repetition Frequency"
                  value={recurringFrequency}
                  onChange={(e) => setRecurringFrequency(e.target.value as RecurrenceFrequency)}
                >
                  <option value="DAILY" className="bg-[#191612]">Daily</option>
                  <option value="WEEKLY" className="bg-[#191612]">Weekly</option>
                  <option value="BIWEEKLY" className="bg-[#191612]">Bi-weekly (Every 2 weeks)</option>
                  <option value="MONTHLY" className="bg-[#191612]">Monthly (Standard)</option>
                  <option value="QUARTERLY" className="bg-[#191612]">Quarterly (Every 3 months)</option>
                  <option value="YEARLY" className="bg-[#191612]">Yearly (Annual)</option>
                </Select>
                <div className="flex flex-col justify-center">
                  <span className="text-[10px] uppercase tracking-wider text-[rgba(236,228,211,0.4)] font-mono">
                    Cadence Frequency
                  </span>
                  <span className="text-xs text-[#C2A468] mt-1 font-medium flex items-center gap-1">
                    <RotateCw className="w-3 h-3" />
                    Recurs {recurringFrequency.toLowerCase()}
                  </span>
                </div>
              </div>
            )}
          </div>
        )}

        {/* Note */}
        <Input
          label="Private Memo / Note"
          value={note}
          onChange={(e) => setNote(e.target.value)}
          placeholder="e.g. Royal Opera tickets front"
        />

        {/* Footer buttons */}
        <div className="flex justify-end gap-3 pt-4 border-t border-[rgba(236,228,211,0.08)]">
          <Button type="button" variant="secondary" onClick={onClose}>
            Cancel
          </Button>
          <Button type="submit" variant="primary">
            {initialData ? 'Save Changes' : 'Record in Ledger'}
          </Button>
        </div>
      </form>
    </Modal>
  );
};
