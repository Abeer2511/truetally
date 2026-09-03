import { useMemo } from 'react';
import { useMockData } from '../context/MockDataContext';
import { Transaction, TransactionType } from '../types/models';

export type TransactionSortOption = 'date_desc' | 'date_asc' | 'amount_desc' | 'amount_asc';

export interface TransactionFilters {
  type?: TransactionType | 'ALL';
  categoryId?: string | 'ALL';
  search?: string;
  startDate?: string;
  endDate?: string;
  sortBy?: TransactionSortOption;
}

export const useTransactions = (filters?: TransactionFilters) => {
  const {
    transactions,
    addTransaction,
    addBatchTransactions,
    updateTransaction,
    deleteTransaction,
    deleteTransactionsBatch,
    metrics,
  } = useMockData();

  const filteredTransactions = useMemo(() => {
    let list = [...transactions].sort(
      (a, b) => new Date(b.date).getTime() - new Date(a.date).getTime()
    );

    if (!filters) return list;

    if (filters.type && filters.type !== 'ALL') {
      list = list.filter((t) => t.type === filters.type);
    }

    if (filters.categoryId && filters.categoryId !== 'ALL') {
      list = list.filter((t) => t.categoryId === filters.categoryId);
    }

    if (filters.search && filters.search.trim()) {
      const q = filters.search.toLowerCase().trim();
      list = list.filter(
        (t) =>
          t.counterparty.toLowerCase().includes(q) ||
          (t.note && t.note.toLowerCase().includes(q))
      );
    }

    if (filters.startDate) {
      list = list.filter((t) => t.date >= filters.startDate!);
    }

    if (filters.endDate) {
      list = list.filter((t) => t.date <= filters.endDate!);
    }

    if (filters.sortBy === 'amount_desc') {
      list = list.sort((a, b) => b.amount - a.amount);
    } else if (filters.sortBy === 'amount_asc') {
      list = list.sort((a, b) => a.amount - b.amount);
    } else if (filters.sortBy === 'date_asc') {
      list = list.sort((a, b) => new Date(a.date).getTime() - new Date(b.date).getTime());
    } else {
      // Default: date_desc (newest first)
      list = list.sort((a, b) => new Date(b.date).getTime() - new Date(a.date).getTime());
    }

    return list;
  }, [transactions, filters]);

  return {
    transactions: filteredTransactions,
    rawTransactions: transactions,
    metrics,
    addTransaction,
    addBatchTransactions,
    updateTransaction,
    deleteTransaction,
    deleteTransactionsBatch,
    isLoading: false,
    error: null,
  };
};
