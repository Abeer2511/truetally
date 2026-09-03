import React from 'react';
import { TransactionType } from '../../types/models';
import { TransactionSortOption } from '../../hooks/useTransactions';
import { useCategories } from '../../hooks/useCategories';
import { Search, X, Calendar, ArrowUpDown } from 'lucide-react';

interface TransactionFilterBarProps {
  selectedType: TransactionType | 'ALL';
  onSelectType: (type: TransactionType | 'ALL') => void;
  selectedCategory: string | 'ALL';
  onSelectCategory: (catId: string | 'ALL') => void;
  searchQuery: string;
  onSearchChange: (q: string) => void;
  startDate: string;
  onStartDateChange: (date: string) => void;
  endDate: string;
  onEndDateChange: (date: string) => void;
  sortBy: TransactionSortOption;
  onSortByChange: (sort: TransactionSortOption) => void;
  onResetFilters: () => void;
}

export const TransactionFilterBar: React.FC<TransactionFilterBarProps> = ({
  selectedType,
  onSelectType,
  selectedCategory,
  onSelectCategory,
  searchQuery,
  onSearchChange,
  startDate,
  onStartDateChange,
  endDate,
  onEndDateChange,
  sortBy,
  onSortByChange,
  onResetFilters,
}) => {
  const { categories } = useCategories();

  const typeTabs: Array<{ id: TransactionType | 'ALL'; label: string; dot?: string }> = [
    { id: 'ALL', label: 'All Entries' },
    { id: 'INCOME', label: 'Income', dot: 'bg-[#5E7A5E]' },
    { id: 'EXPENSE', label: 'Expense', dot: 'bg-[#9C5B44]' },
    { id: 'TRANSFER_OUT', label: 'Loans Out', dot: 'bg-[#6E7A86]' },
    { id: 'TRANSFER_IN', label: 'Repay In', dot: 'bg-[#6E7A86]' },
  ];

  const hasActiveFilters =
    selectedType !== 'ALL' ||
    selectedCategory !== 'ALL' ||
    searchQuery.trim().length > 0 ||
    Boolean(startDate) ||
    Boolean(endDate) ||
    sortBy !== 'date_desc';

  return (
    <div className="space-y-3 font-sans">
      {/* Top row: Type Tabs and Search */}
      <div className="flex flex-col md:flex-row items-stretch md:items-center justify-between gap-3">
        {/* Type tabs */}
        <div className="flex items-center overflow-x-auto pb-1 md:pb-0 gap-1 border-b border-[rgba(236,228,211,0.08)] md:border-b-0">
          {typeTabs.map((tab) => (
            <button
              key={tab.id}
              onClick={() => onSelectType(tab.id)}
              className={`flex items-center gap-2 px-3 py-1.5 rounded text-xs font-medium transition-colors whitespace-nowrap ${
                selectedType === tab.id
                  ? 'bg-[rgba(194,164,104,0.12)] text-[#ECE4D3] border border-[rgba(194,164,104,0.3)]'
                  : 'text-[rgba(236,228,211,0.55)] hover:text-[#ECE4D3] hover:bg-[rgba(236,228,211,0.04)]'
              }`}
            >
              {tab.dot && <span className={`w-1.5 h-1.5 rounded-full ${tab.dot}`} />}
              <span>{tab.label}</span>
            </button>
          ))}
        </div>

        {/* Search input & Category dropdown */}
        <div className="flex items-center gap-2.5">
          <div className="relative min-w-[200px]">
            <Search className="w-3.5 h-3.5 absolute left-3 top-1/2 -translate-y-1/2 text-[rgba(236,228,211,0.4)] pointer-events-none" />
            <input
              type="text"
              value={searchQuery}
              onChange={(e) => onSearchChange(e.target.value)}
              placeholder="Search counterparty or note..."
              className="w-full bg-[#171511] text-[#ECE4D3] text-xs pl-8 pr-3 py-1.5 rounded border border-[rgba(236,228,211,0.1)] placeholder-[rgba(236,228,211,0.3)] focus:border-[#C2A468] focus:outline-none"
            />
            {searchQuery && (
              <button
                onClick={() => onSearchChange('')}
                className="absolute right-2 top-1/2 -translate-y-1/2 text-[rgba(236,228,211,0.4)] hover:text-[#ECE4D3]"
              >
                <X className="w-3 h-3" />
              </button>
            )}
          </div>

          <select
            value={selectedCategory}
            onChange={(e) => onSelectCategory(e.target.value)}
            className="bg-[#171511] text-[#ECE4D3] text-xs px-3 py-1.5 rounded border border-[rgba(236,228,211,0.1)] focus:border-[#C2A468] focus:outline-none cursor-pointer"
          >
            <option value="ALL">All Categories</option>
            {categories.map((c) => (
              <option key={c.id} value={c.id}>
                {c.name}
              </option>
            ))}
          </select>
        </div>
      </div>

      {/* Second row: Date Range & Sort by Amount/Date */}
      <div className="flex flex-wrap items-center justify-between gap-3 pt-2 border-t border-[rgba(236,228,211,0.06)] text-xs">
        <div className="flex flex-wrap items-center gap-2 text-[rgba(236,228,211,0.7)]">
          <div className="flex items-center gap-1 text-[11px] text-[rgba(236,228,211,0.5)]">
            <Calendar className="w-3.5 h-3.5 text-[#C2A468]" />
            <span>Date Range:</span>
          </div>

          <div className="flex items-center gap-1.5">
            <input
              type="date"
              value={startDate}
              onChange={(e) => onStartDateChange(e.target.value)}
              className="bg-[#171511] text-[#ECE4D3] text-xs px-2.5 py-1 rounded border border-[rgba(236,228,211,0.1)] focus:border-[#C2A468] focus:outline-none"
              placeholder="From"
              aria-label="Start date filter"
            />
            <span className="text-[rgba(236,228,211,0.4)]">to</span>
            <input
              type="date"
              value={endDate}
              onChange={(e) => onEndDateChange(e.target.value)}
              className="bg-[#171511] text-[#ECE4D3] text-xs px-2.5 py-1 rounded border border-[rgba(236,228,211,0.1)] focus:border-[#C2A468] focus:outline-none"
              placeholder="To"
              aria-label="End date filter"
            />
            {(startDate || endDate) && (
              <button
                type="button"
                onClick={() => {
                  onStartDateChange('');
                  onEndDateChange('');
                }}
                className="text-[10px] text-[rgba(236,228,211,0.4)] hover:text-[#ECE4D3] p-1"
                title="Clear date range"
              >
                <X className="w-3 h-3" />
              </button>
            )}
          </div>
        </div>

        <div className="flex items-center gap-3">
          {/* Sort Control */}
          <div className="flex items-center gap-1.5">
            <ArrowUpDown className="w-3.5 h-3.5 text-[#C2A468]" />
            <span className="text-[11px] text-[rgba(236,228,211,0.5)]">Sort:</span>
            <select
              value={sortBy}
              onChange={(e) => onSortByChange(e.target.value as TransactionSortOption)}
              className="bg-[#171511] text-[#ECE4D3] text-xs px-2.5 py-1 rounded border border-[rgba(236,228,211,0.1)] focus:border-[#C2A468] focus:outline-none cursor-pointer"
            >
              <option value="date_desc">Date (Newest first)</option>
              <option value="date_asc">Date (Oldest first)</option>
              <option value="amount_desc">Amount (Highest first)</option>
              <option value="amount_asc">Amount (Lowest first)</option>
            </select>
          </div>

          {hasActiveFilters && (
            <button
              onClick={onResetFilters}
              title="Reset all filters"
              className="text-xs text-[#C2A468] hover:text-[#D4BA7B] underline underline-offset-4 px-1 cursor-pointer font-medium"
            >
              Reset All
            </button>
          )}
        </div>
      </div>
    </div>
  );
};
