import React, { useState, useEffect } from 'react';
import { useSearchParams } from 'react-router-dom';
import { useTransactions, TransactionSortOption } from '../hooks/useTransactions';
import { useCategories } from '../hooks/useCategories';
import { Transaction, TransactionType, RecurrenceFrequency } from '../types/models';
import { TypeDot } from '../components/ui/TypeDot';
import { Button } from '../components/ui/Button';
import { Card } from '../components/ui/Card';
import { DeleteConfirmModal } from '../components/ui/DeleteConfirmModal';
import { TransactionFilterBar } from '../components/transactions/TransactionFilterBar';
import { TransactionFormModal } from '../components/transactions/TransactionFormModal';
import { BatchExpenseModal } from '../components/transactions/BatchExpenseModal';
import { useCurrency } from '../hooks/useCurrency';
import { Plus, Edit3, Trash2, Layers, RotateCw, ArrowUpDown } from 'lucide-react';

export const TransactionsPage: React.FC = () => {
  const [searchParams, setSearchParams] = useSearchParams();
  const { formatAmount } = useCurrency();
  const [selectedType, setSelectedType] = useState<TransactionType | 'ALL'>('ALL');
  const [selectedCategory, setSelectedCategory] = useState<string | 'ALL'>('ALL');
  const [searchQuery, setSearchQuery] = useState('');
  const [startDate, setStartDate] = useState('');
  const [endDate, setEndDate] = useState('');
  const [sortBy, setSortBy] = useState<TransactionSortOption>('date_desc');

  const {
    transactions,
    addTransaction,
    addBatchTransactions,
    updateTransaction,
    deleteTransaction,
    deleteTransactionsBatch,
  } = useTransactions({
    type: selectedType,
    categoryId: selectedCategory,
    search: searchQuery,
    startDate,
    endDate,
    sortBy,
  });

  const { categoryMap } = useCategories();

  const [modalOpen, setModalOpen] = useState(false);
  const [batchModalOpen, setBatchModalOpen] = useState(false);
  const [editingTx, setEditingTx] = useState<Transaction | null>(null);
  const [recentlyTouchedId, setRecentlyTouchedId] = useState<string | null>(null);

  // Multi-selection state for mass delete
  const [selectedIds, setSelectedIds] = useState<Set<string>>(new Set());

  // In-UI Delete confirmation modal state
  const [deleteModalOpen, setDeleteModalOpen] = useState(false);
  const [deleteTarget, setDeleteTarget] = useState<
    | { type: 'single'; tx: Transaction }
    | { type: 'batch'; ids: string[]; totalAmount: number }
    | null
  >(null);

  // Check if opened via ?action=new
  useEffect(() => {
    if (searchParams.get('action') === 'new') {
      setEditingTx(null);
      setModalOpen(true);
      setSearchParams({}, { replace: true });
    }
  }, [searchParams, setSearchParams]);

  const handleCreateOrUpdate = (data: {
    type: TransactionType;
    counterparty: string;
    amount: number;
    date: string;
    categoryId?: string | null;
    note?: string;
    isRecurring?: boolean;
    recurringFrequency?: RecurrenceFrequency;
  }) => {
    if (editingTx) {
      updateTransaction(editingTx.id, data);
      setRecentlyTouchedId(editingTx.id);
    } else {
      const created = addTransaction(data);
      setRecentlyTouchedId(created.id);
    }
    setEditingTx(null);

    // Fade out touch highlight after 2.5s
    setTimeout(() => {
      setRecentlyTouchedId(null);
    }, 2500);
  };

  const handleBatchSubmit = (expenses: Array<{
    type: 'EXPENSE';
    counterparty: string;
    amount: number;
    date: string;
    categoryId?: string | null;
    note?: string;
    isRecurring?: boolean;
    recurringFrequency?: RecurrenceFrequency;
  }>) => {
    const created = addBatchTransactions(expenses);
    if (created.length > 0) {
      setRecentlyTouchedId(created[0].id);
      setTimeout(() => {
        setRecentlyTouchedId(null);
      }, 2500);
    }
  };

  // Selection helpers
  const isAllSelected = transactions.length > 0 && transactions.every((t) => selectedIds.has(t.id));
  const isSomeSelected = transactions.some((t) => selectedIds.has(t.id)) && !isAllSelected;

  const handleToggleSelectAll = () => {
    if (isAllSelected) {
      setSelectedIds(new Set());
    } else {
      setSelectedIds(new Set(transactions.map((t) => t.id)));
    }
  };

  const handleToggleSelect = (id: string) => {
    setSelectedIds((prev) => {
      const next = new Set(prev);
      if (next.has(id)) {
        next.delete(id);
      } else {
        next.add(id);
      }
      return next;
    });
  };

  const handleClearSelection = () => {
    setSelectedIds(new Set());
  };

  const selectedTotalAmount = transactions
    .filter((t) => selectedIds.has(t.id))
    .reduce((sum, t) => sum + t.amount, 0);

  // In-UI Delete Handlers (Replacing window.confirm)
  const handleRequestDeleteSingle = (tx: Transaction) => {
    setDeleteTarget({ type: 'single', tx });
    setDeleteModalOpen(true);
  };

  const handleRequestDeleteBatch = () => {
    if (selectedIds.size === 0) return;
    setDeleteTarget({
      type: 'batch',
      ids: Array.from(selectedIds),
      totalAmount: selectedTotalAmount,
    });
    setDeleteModalOpen(true);
  };

  const handleConfirmDelete = () => {
    if (!deleteTarget) return;
    if (deleteTarget.type === 'single') {
      deleteTransaction(deleteTarget.tx.id);
      setSelectedIds((prev) => {
        const next = new Set(prev);
        next.delete(deleteTarget.tx.id);
        return next;
      });
    } else if (deleteTarget.type === 'batch') {
      deleteTransactionsBatch(deleteTarget.ids);
      setSelectedIds(new Set());
    }
    setDeleteTarget(null);
    setDeleteModalOpen(false);
  };

  // Toggle amount sort when clicking Amount column in desktop table
  const handleToggleAmountSort = () => {
    if (sortBy === 'amount_desc') {
      setSortBy('amount_asc');
    } else if (sortBy === 'amount_asc') {
      setSortBy('date_desc');
    } else {
      setSortBy('amount_desc');
    }
  };

  const getAmountDisplay = (tx: Transaction): { text: string; color: string } => {
    switch (tx.type) {
      case 'INCOME':
        return { text: `+${formatAmount(tx.amount)}`, color: 'text-[#7A9B7A]' };
      case 'EXPENSE':
        return { text: `-${formatAmount(tx.amount)}`, color: 'text-[#B87258]' };
      case 'TRANSFER_OUT':
        return { text: formatAmount(tx.amount), color: 'text-[#8E9BA8]' };
      case 'TRANSFER_IN':
        return { text: `+${formatAmount(tx.amount)}`, color: 'text-[#8E9BA8]' };
      default:
        return { text: formatAmount(tx.amount), color: 'text-[#ECE4D3]' };
    }
  };

  return (
    <div className="space-y-6 pb-16">
      {/* Header & Primary CTA */}
      <div className="flex flex-col sm:flex-row sm:items-center justify-between gap-4 border-b border-[rgba(236,228,211,0.08)] pb-5">
        <div>
          <h2 className="font-serif text-2xl font-normal text-[#ECE4D3] tracking-tight">
            General Ledger
          </h2>
          <p className="text-xs text-[rgba(236,228,211,0.5)] mt-1 font-sans">
            Comprehensive audit record with real-time interpersonal transfer tracking.
          </p>
        </div>
        <div className="flex items-center gap-2.5">
          <Button
            variant="secondary"
            size="sm"
            onClick={() => setBatchModalOpen(true)}
            className="text-xs"
          >
            <Layers className="w-3.5 h-3.5 mr-1.5 text-[#C2A468]" />
            Batch Insert
          </Button>
          <Button
            variant="primary"
            size="sm"
            onClick={() => {
              setEditingTx(null);
              setModalOpen(true);
            }}
            className="shadow-sm text-xs"
          >
            <Plus className="w-4 h-4 mr-1.5" />
            Record Transaction
          </Button>
        </div>
      </div>

      {/* Filter Bar */}
      <TransactionFilterBar
        selectedType={selectedType}
        onSelectType={setSelectedType}
        selectedCategory={selectedCategory}
        onSelectCategory={setSelectedCategory}
        searchQuery={searchQuery}
        onSearchChange={setSearchQuery}
        startDate={startDate}
        onStartDateChange={setStartDate}
        endDate={endDate}
        onEndDateChange={setEndDate}
        sortBy={sortBy}
        onSortByChange={setSortBy}
        onResetFilters={() => {
          setSelectedType('ALL');
          setSelectedCategory('ALL');
          setSearchQuery('');
          setStartDate('');
          setEndDate('');
          setSortBy('date_desc');
        }}
      />

      {/* Ledger Table Container */}
      <Card noPadding>
        {transactions.length === 0 ? (
          <div className="py-16 px-4 text-center">
            <p className="font-serif text-base text-[rgba(236,228,211,0.7)]">
              No ledger entries match criteria
            </p>
            <p className="text-xs text-[rgba(236,228,211,0.4)] mt-1">
              Adjust filters or record a new transaction to populate the ledger.
            </p>
          </div>
        ) : (
          <>
            {/* Desktop Table View */}
            <div className="hidden md:block overflow-x-auto">
              <table className="w-full text-left font-sans text-xs border-collapse">
                <thead>
                  <tr className="border-b border-[rgba(236,228,211,0.08)] bg-[#13110D] text-[rgba(236,228,211,0.45)] uppercase tracking-wider text-[10px]">
                    <th className="py-3 px-3 w-10 text-center">
                      <input
                        type="checkbox"
                        checked={isAllSelected}
                        ref={(el) => {
                          if (el) el.indeterminate = isSomeSelected;
                        }}
                        onChange={handleToggleSelectAll}
                        className="w-3.5 h-3.5 rounded border-[rgba(236,228,211,0.2)] bg-[#191612] text-[#C2A468] accent-[#C2A468] focus:ring-0 focus:outline-none cursor-pointer"
                        aria-label="Select all transactions on page"
                      />
                    </th>
                    <th className="py-3 px-5 font-medium">Type</th>
                    <th className="py-3 px-4 font-medium">Date</th>
                    <th className="py-3 px-4 font-medium">Counterparty</th>
                    <th className="py-3 px-4 font-medium hidden md:table-cell">Category / Memo</th>
                    <th
                      onClick={handleToggleAmountSort}
                      className="py-3 px-5 font-medium text-right cursor-pointer select-none hover:text-[#ECE4D3] transition-colors group"
                      title="Click to sort by amount"
                    >
                      <span className="inline-flex items-center gap-1.5 justify-end">
                        <span>Amount</span>
                        <ArrowUpDown className={`w-3 h-3 ${sortBy.startsWith('amount') ? 'text-[#C2A468]' : 'text-[rgba(236,228,211,0.3)] group-hover:text-[#ECE4D3]'}`} />
                        {sortBy === 'amount_desc' && <span className="text-[#C2A468] font-mono">↓</span>}
                        {sortBy === 'amount_asc' && <span className="text-[#C2A468] font-mono">↑</span>}
                      </span>
                    </th>
                    <th className="py-3 px-4 font-medium text-right w-20">Actions</th>
                  </tr>
                </thead>
                <tbody className="divide-y divide-[rgba(236,228,211,0.06)]">
                  {transactions.map((tx: Transaction) => {
                    const amount = getAmountDisplay(tx);
                    const catName = tx.categoryId ? categoryMap.get(tx.categoryId)?.name : null;
                    const isHighlighted = tx.id === recentlyTouchedId;
                    const isSelected = selectedIds.has(tx.id);

                    return (
                      <tr
                        key={tx.id}
                        className={`hover:bg-[rgba(236,228,211,0.02)] transition-colors group ${
                          isSelected
                            ? 'bg-[rgba(194,164,104,0.08)]'
                            : isHighlighted
                            ? 'bg-[rgba(194,164,104,0.12)] duration-500'
                            : ''
                        }`}
                      >
                        {/* Checkbox */}
                        <td className="py-3 px-3 w-10 text-center">
                          <input
                            type="checkbox"
                            checked={isSelected}
                            onChange={() => handleToggleSelect(tx.id)}
                            className="w-3.5 h-3.5 rounded border-[rgba(236,228,211,0.2)] bg-[#191612] text-[#C2A468] accent-[#C2A468] focus:ring-0 focus:outline-none cursor-pointer"
                            aria-label={`Select transaction ${tx.counterparty}`}
                          />
                        </td>

                        {/* Type Dot */}
                        <td className="py-3 px-5 whitespace-nowrap">
                          <TypeDot type={tx.type} />
                        </td>

                        {/* Date */}
                        <td className="py-3 px-4 text-[rgba(236,228,211,0.6)] tabular-nums whitespace-nowrap">
                          {tx.date}
                        </td>

                        {/* Counterparty */}
                        <td className="py-3 px-4 font-medium text-[#ECE4D3] whitespace-nowrap">
                          <div className="flex items-center gap-2">
                            <span>{tx.counterparty}</span>
                            {tx.isRecurring && (
                              <span
                                title={`Recurring Cadence: ${tx.recurringFrequency || 'MONTHLY'}`}
                                className="inline-flex items-center gap-1 text-[10px] text-[#C2A468] bg-[rgba(194,164,104,0.1)] px-1.5 py-0.5 rounded border border-[rgba(194,164,104,0.25)] font-mono"
                              >
                                <RotateCw className="w-2.5 h-2.5" />
                                {tx.recurringFrequency || 'MONTHLY'}
                              </span>
                            )}
                          </div>
                        </td>

                        {/* Category & Memo */}
                        <td className="py-3 px-4 text-[rgba(236,228,211,0.55)] hidden md:table-cell">
                          <div className="truncate max-w-xs">
                            {catName && (
                              <span className="text-[#ECE4D3]/75 mr-2">
                                {catName}
                              </span>
                            )}
                            {tx.note && (
                              <span className="text-[rgba(236,228,211,0.4)] italic">
                                {tx.note}
                              </span>
                            )}
                            {!catName && !tx.note && '—'}
                          </div>
                        </td>

                        {/* Amount (Tabular Numerals, Right-Aligned) */}
                        <td className="py-3 px-5 text-right whitespace-nowrap">
                          <span className={`font-mono text-sm tabular-nums font-medium ${amount.color}`}>
                            {amount.text}
                          </span>
                        </td>

                        {/* Actions */}
                        <td className="py-3 px-4 text-right whitespace-nowrap">
                          <div className="flex items-center justify-end gap-1.5 opacity-60 group-hover:opacity-100 transition-opacity">
                            <button
                              onClick={() => {
                                setEditingTx(tx);
                                setModalOpen(true);
                              }}
                              title="Edit transaction"
                              className="p-1 text-[rgba(236,228,211,0.5)] hover:text-[#C2A468] rounded transition-colors"
                            >
                              <Edit3 className="w-3.5 h-3.5" />
                            </button>
                            <button
                              onClick={() => handleRequestDeleteSingle(tx)}
                              title="Delete transaction"
                              className="p-1 text-[rgba(236,228,211,0.5)] hover:text-[#B87258] rounded transition-colors"
                            >
                              <Trash2 className="w-3.5 h-3.5" />
                            </button>
                          </div>
                        </td>
                      </tr>
                    );
                  })}
                </tbody>
              </table>
            </div>

            {/* Mobile Card View (No Horizontal Scrolling) */}
            <div className="md:hidden divide-y divide-[rgba(236,228,211,0.06)]">
              {transactions.map((tx: Transaction) => {
                const amount = getAmountDisplay(tx);
                const catName = tx.categoryId ? categoryMap.get(tx.categoryId)?.name : null;
                const isHighlighted = tx.id === recentlyTouchedId;
                const isSelected = selectedIds.has(tx.id);

                return (
                  <div
                    key={tx.id}
                    className={`p-4 space-y-2.5 transition-colors ${
                      isSelected
                        ? 'bg-[rgba(194,164,104,0.08)] border-l-2 border-l-[#C2A468]'
                        : isHighlighted
                        ? 'bg-[rgba(194,164,104,0.12)] duration-500'
                        : 'hover:bg-[rgba(236,228,211,0.02)]'
                    }`}
                  >
                    {/* Top Row: Checkbox + Type Dot + Counterparty and Amount */}
                    <div className="flex items-center justify-between gap-2">
                      <div className="flex items-center gap-2.5 min-w-0">
                        <input
                          type="checkbox"
                          checked={isSelected}
                          onChange={() => handleToggleSelect(tx.id)}
                          className="w-4 h-4 rounded border-[rgba(236,228,211,0.2)] bg-[#191612] text-[#C2A468] accent-[#C2A468] focus:ring-0 focus:outline-none cursor-pointer shrink-0"
                          aria-label={`Select entry ${tx.counterparty}`}
                        />
                        <TypeDot type={tx.type} showLabel={false} />
                        <span className="font-medium text-[#ECE4D3] text-sm truncate">
                          {tx.counterparty}
                        </span>
                        {tx.isRecurring && (
                          <span
                            title={`Recurring Cadence: ${tx.recurringFrequency || 'MONTHLY'}`}
                            className="inline-flex items-center gap-1 text-[9px] text-[#C2A468] bg-[rgba(194,164,104,0.1)] px-1.5 py-0.5 rounded border border-[rgba(194,164,104,0.25)] font-mono shrink-0"
                          >
                            <RotateCw className="w-2 h-2" />
                            {tx.recurringFrequency || 'MONTHLY'}
                          </span>
                        )}
                      </div>
                      <span className={`font-mono text-sm tabular-nums font-semibold shrink-0 ${amount.color}`}>
                        {amount.text}
                      </span>
                    </div>

                    {/* Sub Row: Type Label, Date, Category & Memo */}
                    <div className="flex flex-wrap items-center gap-x-2 gap-y-1 text-xs text-[rgba(236,228,211,0.55)] pl-6">
                      <span className="text-[10px] uppercase font-semibold text-[rgba(236,228,211,0.4)]">
                        {tx.type.replace('_', ' ')}
                      </span>
                      <span>•</span>
                      <span className="tabular-nums">{tx.date}</span>
                      {catName && (
                        <>
                          <span>•</span>
                          <span className="text-[#ECE4D3]/80">{catName}</span>
                        </>
                      )}
                      {tx.note && (
                        <>
                          <span>•</span>
                          <span className="italic text-[rgba(236,228,211,0.4)] truncate max-w-[180px]">
                            {tx.note}
                          </span>
                        </>
                      )}
                    </div>

                    {/* Actions Row */}
                    <div className="flex items-center justify-end gap-4 pt-1.5 border-t border-[rgba(236,228,211,0.04)] text-xs">
                      <button
                        onClick={() => {
                          setEditingTx(tx);
                          setModalOpen(true);
                        }}
                        className="text-[#C2A468] hover:text-[#D4BA7B] font-medium flex items-center gap-1 py-0.5"
                      >
                        <Edit3 className="w-3 h-3" />
                        Edit
                      </button>
                      <button
                        onClick={() => handleRequestDeleteSingle(tx)}
                        className="text-[#B87258] hover:text-[#C77C62] font-medium flex items-center gap-1 py-0.5"
                      >
                        <Trash2 className="w-3 h-3" />
                        Delete
                      </button>
                    </div>
                  </div>
                );
              })}
            </div>
          </>
        )}
      </Card>

      {/* Floating Mass Action Bar */}
      {selectedIds.size > 0 && (
        <div className="fixed bottom-6 left-1/2 -translate-x-1/2 z-40 bg-[#171511] border border-[#C2A468]/60 shadow-2xl rounded-full px-5 py-2.5 flex items-center gap-4 text-xs font-sans animate-fadeIn">
          <div className="flex items-center gap-2">
            <span className="w-5 h-5 rounded-full bg-[#C2A468] text-[#15130F] font-bold flex items-center justify-center text-[10px] font-mono">
              {selectedIds.size}
            </span>
            <span className="text-[#ECE4D3] font-medium">
              selected
            </span>
            <span className="text-[rgba(236,228,211,0.4)] hidden sm:inline">•</span>
            <span className="font-mono text-[#ECE4D3] tabular-nums hidden sm:inline">
              Total: {formatAmount(selectedTotalAmount)}
            </span>
          </div>

          <div className="h-4 w-px bg-[rgba(236,228,211,0.15)]" />

          <div className="flex items-center gap-2">
            <button
              onClick={handleClearSelection}
              className="text-[rgba(236,228,211,0.6)] hover:text-[#ECE4D3] px-2 py-1 transition-colors cursor-pointer"
            >
              Deselect
            </button>
            <button
              onClick={handleRequestDeleteBatch}
              className="inline-flex items-center gap-1.5 px-3.5 py-1.5 rounded-full bg-[#9C5B44] text-[#ECE4D3] hover:bg-[#B87258] active:bg-[#854B37] font-medium transition-colors shadow-sm cursor-pointer"
            >
              <Trash2 className="w-3.5 h-3.5" />
              <span>Delete ({selectedIds.size})</span>
            </button>
          </div>
        </div>
      )}

      {/* Single Transaction Modal */}
      <TransactionFormModal
        isOpen={modalOpen}
        onClose={() => {
          setModalOpen(false);
          setEditingTx(null);
        }}
        onSubmit={handleCreateOrUpdate}
        initialData={editingTx}
        onSwitchToBatch={() => setBatchModalOpen(true)}
      />

      {/* Multi-Expense Batch Modal */}
      <BatchExpenseModal
        isOpen={batchModalOpen}
        onClose={() => setBatchModalOpen(false)}
        onSubmitBatch={handleBatchSubmit}
      />

      {/* In-UI Delete Confirmation Modal (Replaces browser alerts) */}
      <DeleteConfirmModal
        isOpen={deleteModalOpen}
        onClose={() => {
          setDeleteModalOpen(false);
          setDeleteTarget(null);
        }}
        onConfirm={handleConfirmDelete}
        isBatch={deleteTarget?.type === 'batch'}
        itemCount={deleteTarget?.type === 'batch' ? deleteTarget.ids.length : 1}
        counterparty={deleteTarget?.type === 'single' ? deleteTarget.tx.counterparty : undefined}
        totalAmount={
          deleteTarget?.type === 'single'
            ? deleteTarget.tx.amount
            : deleteTarget?.type === 'batch'
            ? deleteTarget.totalAmount
            : undefined
        }
      />
    </div>
  );
};
