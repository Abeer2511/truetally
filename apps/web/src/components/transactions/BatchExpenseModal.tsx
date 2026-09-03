import React, { useState, useEffect } from 'react';
import { Modal } from '../ui/Modal';
import { Button } from '../ui/Button';
import { Input } from '../ui/Input';
import { Select } from '../ui/Select';
import { RecurrenceFrequency } from '../../types/models';
import { useCategories } from '../../hooks/useCategories';
import { useCurrency } from '../../hooks/useCurrency';
import {
  Plus,
  Trash2,
  Copy,
  RotateCw,
  CheckCircle2,
  AlertCircle,
  Layers,
} from 'lucide-react';

export interface BatchExpenseRow {
  id: string;
  date: string;
  counterparty: string;
  categoryId: string;
  amount: string;
  note: string;
  isRecurring: boolean;
  recurringFrequency: RecurrenceFrequency;
}

interface BatchExpenseModalProps {
  isOpen: boolean;
  onClose: () => void;
  onSubmitBatch: (expenses: Array<{
    type: 'EXPENSE';
    counterparty: string;
    amount: number;
    date: string;
    categoryId?: string | null;
    note?: string;
    isRecurring?: boolean;
    recurringFrequency?: RecurrenceFrequency;
  }>) => void;
}

const createInitialRow = (): BatchExpenseRow => ({
  id: 'row_' + Date.now() + '_' + Math.random().toString(36).substring(2, 6),
  date: new Date().toISOString().split('T')[0],
  counterparty: '',
  categoryId: '',
  amount: '',
  note: '',
  isRecurring: false,
  recurringFrequency: 'MONTHLY',
});

export const BatchExpenseModal: React.FC<BatchExpenseModalProps> = ({
  isOpen,
  onClose,
  onSubmitBatch,
}) => {
  const { expenseCategories } = useCategories();
  const { currencyConfig, formatAmount } = useCurrency();

  const [rows, setRows] = useState<BatchExpenseRow[]>([
    createInitialRow(),
    createInitialRow(),
    createInitialRow(),
  ]);

  const [errors, setErrors] = useState<Record<string, { counterparty?: string; amount?: string }>>({});
  const [globalError, setGlobalError] = useState<string | null>(null);

  useEffect(() => {
    if (isOpen) {
      setRows([createInitialRow(), createInitialRow(), createInitialRow()]);
      setErrors({});
      setGlobalError(null);
    }
  }, [isOpen]);

  const handleUpdateRow = (id: string, updates: Partial<BatchExpenseRow>) => {
    setRows((prev) =>
      prev.map((r) => (r.id === id ? { ...r, ...updates } : r))
    );
    // Clear field errors for row if modified
    if (errors[id]) {
      setErrors((prev) => {
        const copy = { ...prev };
        delete copy[id];
        return copy;
      });
    }
    setGlobalError(null);
  };

  const handleAddRow = () => {
    setRows((prev) => [...prev, createInitialRow()]);
  };

  const handleDuplicateRow = (rowToClone: BatchExpenseRow) => {
    const cloned: BatchExpenseRow = {
      ...rowToClone,
      id: 'row_' + Date.now() + '_' + Math.random().toString(36).substring(2, 6),
    };
    setRows((prev) => [...prev, cloned]);
  };

  const handleRemoveRow = (id: string) => {
    if (rows.length <= 1) {
      // Clear single remaining row rather than delete
      setRows([createInitialRow()]);
      return;
    }
    setRows((prev) => prev.filter((r) => r.id !== id));
    if (errors[id]) {
      setErrors((prev) => {
        const copy = { ...prev };
        delete copy[id];
        return copy;
      });
    }
  };

  // Compute live statistics
  const totalAmount = rows.reduce((sum, r) => {
    const val = parseFloat(r.amount);
    return sum + (isNaN(val) || val < 0 ? 0 : val);
  }, 0);

  const recurringCount = rows.filter((r) => r.isRecurring).length;
  const validRowCount = rows.filter((r) => r.counterparty.trim() && parseFloat(r.amount) > 0).length;

  const handleSubmit = (e: React.FormEvent) => {
    e.preventDefault();
    const rowErrors: Record<string, { counterparty?: string; amount?: string }> = {};

    // Filter out completely blank rows
    const nonBlankRows = rows.filter(
      (r) => r.counterparty.trim() || r.amount.trim() || r.note.trim()
    );

    if (nonBlankRows.length === 0) {
      setGlobalError('Please enter at least one expense entry.');
      return;
    }

    const payload: Array<{
      type: 'EXPENSE';
      counterparty: string;
      amount: number;
      date: string;
      categoryId?: string | null;
      note?: string;
      isRecurring?: boolean;
      recurringFrequency?: RecurrenceFrequency;
    }> = [];

    for (const r of nonBlankRows) {
      const rowErr: { counterparty?: string; amount?: string } = {};
      if (!r.counterparty.trim()) {
        rowErr.counterparty = 'Required';
      }
      const numAmount = parseFloat(r.amount);
      if (isNaN(numAmount) || numAmount <= 0) {
        rowErr.amount = 'Invalid';
      }

      if (Object.keys(rowErr).length > 0) {
        rowErrors[r.id] = rowErr;
      } else {
        payload.push({
          type: 'EXPENSE',
          counterparty: r.counterparty.trim(),
          amount: numAmount,
          date: r.date || new Date().toISOString().split('T')[0],
          categoryId: r.categoryId || null,
          note: r.note.trim() || undefined,
          isRecurring: r.isRecurring,
          recurringFrequency: r.isRecurring ? r.recurringFrequency : undefined,
        });
      }
    }

    if (Object.keys(rowErrors).length > 0) {
      setErrors(rowErrors);
      setGlobalError('Please resolve row errors highlighted in red.');
      return;
    }

    onSubmitBatch(payload);
    onClose();
  };

  return (
    <Modal
      isOpen={isOpen}
      onClose={onClose}
      title="Batch Insert Expenses"
      description="Record multiple expense entries in a single pass with individual recurring cadence controls."
      maxWidth="xl"
    >
      <form onSubmit={handleSubmit} className="space-y-5 pt-1 font-sans">
        {/* Global Error Banner */}
        {globalError && (
          <div className="p-3 rounded bg-[rgba(156,91,68,0.12)] border border-[#9C5B44] text-[#B87258] text-xs flex items-center gap-2">
            <AlertCircle className="w-4 h-4 shrink-0" />
            <span>{globalError}</span>
          </div>
        )}

        {/* Expenses List Container */}
        <div className="space-y-3 max-h-[60vh] overflow-y-auto pr-1">
          {rows.map((row, index) => {
            const rowErr = errors[row.id];

            return (
              <div
                key={row.id}
                className={`p-4 rounded border transition-colors ${
                  rowErr
                    ? 'border-[#9C5B44] bg-[rgba(156,91,68,0.04)]'
                    : row.isRecurring
                    ? 'border-[rgba(194,164,104,0.3)] bg-[#171510]'
                    : 'border-[rgba(236,228,211,0.08)] bg-[#14120E] hover:border-[rgba(236,228,211,0.16)]'
                }`}
              >
                {/* Row Header / Label and Quick Actions */}
                <div className="flex items-center justify-between pb-2.5 mb-3 border-b border-[rgba(236,228,211,0.06)] text-xs">
                  <div className="flex items-center gap-2">
                    <span className="w-5 h-5 rounded-full bg-[#1F1C16] border border-[rgba(236,228,211,0.1)] flex items-center justify-center text-[10px] font-mono text-[rgba(236,228,211,0.6)]">
                      {index + 1}
                    </span>
                    <span className="font-medium text-[#ECE4D3] tracking-wide">
                      Expense Item
                    </span>
                    {row.isRecurring && (
                      <span className="inline-flex items-center gap-1 text-[10px] text-[#C2A468] bg-[rgba(194,164,104,0.1)] px-2 py-0.5 rounded border border-[rgba(194,164,104,0.25)] font-mono">
                        <RotateCw className="w-2.5 h-2.5" />
                        {row.recurringFrequency}
                      </span>
                    )}
                  </div>

                  <div className="flex items-center gap-2">
                    <button
                      type="button"
                      onClick={() => handleDuplicateRow(row)}
                      title="Duplicate this entry"
                      className="p-1 text-[rgba(236,228,211,0.4)] hover:text-[#C2A468] transition-colors"
                    >
                      <Copy className="w-3.5 h-3.5" />
                    </button>
                    <button
                      type="button"
                      onClick={() => handleRemoveRow(row.id)}
                      title="Remove row"
                      className="p-1 text-[rgba(236,228,211,0.4)] hover:text-[#B87258] transition-colors"
                    >
                      <Trash2 className="w-3.5 h-3.5" />
                    </button>
                  </div>
                </div>

                {/* Primary Row Inputs Grid */}
                <div className="grid grid-cols-1 sm:grid-cols-12 gap-3 text-xs">
                  {/* Date */}
                  <div className="sm:col-span-3">
                    <Input
                      label="Date"
                      type="date"
                      value={row.date}
                      onChange={(e) => handleUpdateRow(row.id, { date: e.target.value })}
                    />
                  </div>

                  {/* Counterparty / Merchant */}
                  <div className="sm:col-span-5">
                    <Input
                      label="Merchant / Counterparty"
                      placeholder="e.g. Fortnum & Mason, Landlord"
                      value={row.counterparty}
                      onChange={(e) => handleUpdateRow(row.id, { counterparty: e.target.value })}
                      error={rowErr?.counterparty}
                    />
                  </div>

                  {/* Amount */}
                  <div className="sm:col-span-4">
                    <Input
                      label={`Amount (${currencyConfig.symbol})`}
                      type="number"
                      step="0.01"
                      min="0.01"
                      placeholder="0.00"
                      value={row.amount}
                      onChange={(e) => handleUpdateRow(row.id, { amount: e.target.value })}
                      error={rowErr?.amount}
                    />
                  </div>

                  {/* Category */}
                  <div className="sm:col-span-6">
                    <Select
                      label="Category"
                      value={row.categoryId}
                      onChange={(e) => handleUpdateRow(row.id, { categoryId: e.target.value })}
                    >
                      <option value="" className="bg-[#191612]">Uncategorized</option>
                      {expenseCategories.map((c) => (
                        <option key={c.id} value={c.id} className="bg-[#191612]">
                          {c.name}
                        </option>
                      ))}
                    </Select>
                  </div>

                  {/* Private Memo */}
                  <div className="sm:col-span-6">
                    <Input
                      label="Memo / Description"
                      placeholder="Optional notes or context"
                      value={row.note}
                      onChange={(e) => handleUpdateRow(row.id, { note: e.target.value })}
                    />
                  </div>
                </div>

                {/* Per-Expense Recurrence Toggle & Frequency Control */}
                <div className="mt-3 pt-3 border-t border-[rgba(236,228,211,0.06)] flex flex-col sm:flex-row sm:items-center justify-between gap-3">
                  <div className="flex items-center gap-3">
                    <button
                      type="button"
                      onClick={() => handleUpdateRow(row.id, { isRecurring: !row.isRecurring })}
                      className={`inline-flex items-center gap-1.5 px-3 py-1.5 rounded text-xs transition-colors cursor-pointer ${
                        row.isRecurring
                          ? 'bg-[rgba(194,164,104,0.15)] text-[#C2A468] border border-[rgba(194,164,104,0.35)] font-medium'
                          : 'bg-[#191612] text-[rgba(236,228,211,0.5)] hover:text-[#ECE4D3] border border-[rgba(236,228,211,0.1)]'
                      }`}
                    >
                      <RotateCw className={`w-3.5 h-3.5 ${row.isRecurring ? 'animate-spin-slow' : ''}`} />
                      <span>{row.isRecurring ? 'Recurring Active' : 'Make Recurring'}</span>
                    </button>

                    {row.isRecurring ? (
                      <span className="text-[11px] text-[rgba(236,228,211,0.6)]">
                        Frequency:
                      </span>
                    ) : (
                      <span className="text-[11px] text-[rgba(236,228,211,0.35)]">
                        One-off payment
                      </span>
                    )}
                  </div>

                  {/* Frequency Selector Shown when Toggled */}
                  {row.isRecurring && (
                    <div className="flex items-center gap-2">
                      <select
                        value={row.recurringFrequency}
                        onChange={(e) =>
                          handleUpdateRow(row.id, {
                            recurringFrequency: e.target.value as RecurrenceFrequency,
                          })
                        }
                        className="bg-[#1F1C16] border border-[rgba(236,228,211,0.15)] text-[#ECE4D3] rounded px-3 py-1 text-xs focus:outline-none focus:border-[#C2A468] font-sans"
                        aria-label="Recurrence Cadence Frequency"
                      >
                        <option value="DAILY" className="bg-[#191612]">Daily</option>
                        <option value="WEEKLY" className="bg-[#191612]">Weekly</option>
                        <option value="BIWEEKLY" className="bg-[#191612]">Bi-weekly</option>
                        <option value="MONTHLY" className="bg-[#191612]">Monthly</option>
                        <option value="QUARTERLY" className="bg-[#191612]">Quarterly</option>
                        <option value="YEARLY" className="bg-[#191612]">Yearly</option>
                      </select>
                      <span className="text-[10px] text-[#C2A468] font-mono">
                        Cadence: {row.recurringFrequency}
                      </span>
                    </div>
                  )}
                </div>
              </div>
            );
          })}
        </div>

        {/* Append Row Button */}
        <Button
          type="button"
          variant="secondary"
          size="sm"
          onClick={handleAddRow}
          className="w-full border-dashed border-[rgba(236,228,211,0.2)] hover:border-[rgba(194,164,104,0.5)] py-2 text-xs"
        >
          <Plus className="w-3.5 h-3.5 mr-1.5 text-[#C2A468]" />
          Add Another Expense Row
        </Button>

        {/* Live Batch Summary Bar & Commit Action */}
        <div className="p-4 rounded bg-[#100E0B] border border-[rgba(236,228,211,0.08)] flex flex-col sm:flex-row sm:items-center justify-between gap-4">
          <div className="space-y-0.5">
            <span className="text-[10px] uppercase tracking-wider text-[rgba(236,228,211,0.4)] font-mono">
              Batch Ingestion Total
            </span>
            <div className="flex items-baseline gap-3">
              <span className="font-serif text-2xl font-light text-[#ECE4D3] tabular-nums">
                {formatAmount(totalAmount)}
              </span>
              <span className="text-xs text-[rgba(236,228,211,0.5)]">
                ({rows.length} row{rows.length > 1 ? 's' : ''} • {recurringCount} recurring)
              </span>
            </div>
          </div>

          <div className="flex items-center gap-3">
            <Button type="button" variant="secondary" onClick={onClose}>
              Cancel
            </Button>
            <Button type="submit" variant="primary">
              <CheckCircle2 className="w-4 h-4 mr-1.5" />
              Commit {rows.length} Expense{rows.length > 1 ? 's' : ''}
            </Button>
          </div>
        </div>
      </form>
    </Modal>
  );
};
