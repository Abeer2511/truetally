import React, { createContext, useContext, useState, useEffect, useMemo } from 'react';
import { User, Category, Transaction, TransferLink, ImportBatch } from '../types/models';
import { CurrencyCode, CurrencyConfig, CURRENCIES, DEFAULT_CURRENCY } from '../types/currency';
import { formatCurrency } from '../hooks/useCountUp';
import {
  INITIAL_USER,
  INITIAL_CATEGORIES,
  INITIAL_TRANSACTIONS,
  INITIAL_TRANSFER_LINKS,
  INITIAL_IMPORT_BATCHES,
} from '../data/initialData';


const STORAGE_KEY = 'truetally_state_v1';

export type LoanSummaryItem = {
  counterparty: string;
  totalLoaned: number;
  totalSettled: number;
  outstanding: number;
  unsettledTxCount: number;
  openTransactions: Array<Transaction & { remainingAmount: number; linkedAmount: number }>;
  settledTransactions: Array<Transaction & { linkedAmount: number }>;
};

export type SettledLinkDetail = {
  linkId: string;
  matchedAmount: number;
  createdAt: string;
  outTx: Transaction;
  inTx: Transaction;
};

export type UnlinkedRepayment = Transaction & {
  remainingUnlinkedAmount: number;
  linkedAmount: number;
};

interface MockDataContextType {
  user: User | null;
  login: (email: string, name?: string) => void;
  logout: () => void;
  updateUserProfile: (updates: Partial<User>) => void;
  
  // Transactions
  transactions: Transaction[];
  addTransaction: (data: Omit<Transaction, 'id' | 'userId' | 'createdAt'>) => Transaction;
  addBatchTransactions: (items: Array<Omit<Transaction, 'id' | 'userId' | 'createdAt'>>) => Transaction[];
  updateTransaction: (id: string, updates: Partial<Transaction>) => void;
  deleteTransaction: (id: string) => void;
  deleteTransactionsBatch: (ids: string[]) => void;
  
  // Categories
  categories: Category[];
  addCategory: (name: string, kind: 'income' | 'expense') => Category;
  updateCategory: (id: string, updates: Partial<Category>) => void;
  deleteCategory: (id: string) => void;
  
  // Loan & Transfer Netting
  transferLinks: TransferLink[];
  linkTransfers: (outTransactionId: string, inTransactionId: string, matchedAmount: number) => TransferLink;
  unlinkTransfer: (linkId: string) => void;
  
  // Import Batches
  importBatches: ImportBatch[];
  importTransactionsBatch: (filename: string, rows: Array<{
    date: string;
    description?: string;
    counterparty: string;
    amount: number;
    type: Transaction['type'];
    categoryId?: string | null;
  }>) => ImportBatch;
  
  // Computed Net Position & Loan Metrics
  metrics: {
    totalIncome: number;
    totalExpense: number;
    netPosition: number;
    totalOpenLoans: number;
    unlinkedRepaymentsTotal: number;
  };
  
  // Computed Loan details
  loanSummariesByCounterparty: LoanSummaryItem[];
  allOpenLoans: Array<Transaction & { remainingAmount: number; linkedAmount: number }>;
  unlinkedRepayments: UnlinkedRepayment[];
  allSettledLinks: SettledLinkDetail[];

  // Currency Settings
  currency: CurrencyCode;
  setCurrency: (code: CurrencyCode) => void;
  currencyConfig: CurrencyConfig;
  formatAmount: (amount: number, includeSign?: boolean) => string;

  // Utility
  resetToSeedData: () => void;
}

const MockDataContext = createContext<MockDataContextType | undefined>(undefined);

export const MockDataProvider: React.FC<{ children: React.ReactNode }> = ({ children }) => {
  const [user, setUser] = useState<User | null>(() => {
    try {
      const saved = localStorage.getItem(STORAGE_KEY + '_user');
      return saved ? JSON.parse(saved) : INITIAL_USER;
    } catch {
      return INITIAL_USER;
    }
  });

  const [categories, setCategories] = useState<Category[]>(() => {
    try {
      const saved = localStorage.getItem(STORAGE_KEY + '_categories');
      return saved ? JSON.parse(saved) : INITIAL_CATEGORIES;
    } catch {
      return INITIAL_CATEGORIES;
    }
  });

  const [transactions, setTransactions] = useState<Transaction[]>(() => {
    try {
      const saved = localStorage.getItem(STORAGE_KEY + '_transactions');
      return saved ? JSON.parse(saved) : INITIAL_TRANSACTIONS;
    } catch {
      return INITIAL_TRANSACTIONS;
    }
  });

  const [transferLinks, setTransferLinks] = useState<TransferLink[]>(() => {
    try {
      const saved = localStorage.getItem(STORAGE_KEY + '_links');
      return saved ? JSON.parse(saved) : INITIAL_TRANSFER_LINKS;
    } catch {
      return INITIAL_TRANSFER_LINKS;
    }
  });

  const [importBatches, setImportBatches] = useState<ImportBatch[]>(() => {
    try {
      const saved = localStorage.getItem(STORAGE_KEY + '_batches');
      return saved ? JSON.parse(saved) : INITIAL_IMPORT_BATCHES;
    } catch {
      return INITIAL_IMPORT_BATCHES;
    }
  });

  const [currency, setCurrencyState] = useState<CurrencyCode>(() => {
    try {
      const saved = localStorage.getItem(STORAGE_KEY + '_currency');
      return (saved as CurrencyCode) || DEFAULT_CURRENCY;
    } catch {
      return DEFAULT_CURRENCY;
    }
  });

  const setCurrency = (code: CurrencyCode) => {
    setCurrencyState(code);
    try {
      localStorage.setItem(STORAGE_KEY + '_currency', code);
    } catch (e) {
      console.warn('Currency storage sync error:', e);
    }
  };

  const currencyConfig = CURRENCIES[currency] || CURRENCIES.INR;

  const formatAmount = (amount: number, includeSign = false) => {
    return formatCurrency(amount, includeSign, currency);
  };

  // Sync to local storage
  useEffect(() => {
    try {
      if (user) localStorage.setItem(STORAGE_KEY + '_user', JSON.stringify(user));
      else localStorage.removeItem(STORAGE_KEY + '_user');
      localStorage.setItem(STORAGE_KEY + '_categories', JSON.stringify(categories));
      localStorage.setItem(STORAGE_KEY + '_transactions', JSON.stringify(transactions));
      localStorage.setItem(STORAGE_KEY + '_links', JSON.stringify(transferLinks));
      localStorage.setItem(STORAGE_KEY + '_batches', JSON.stringify(importBatches));
    } catch (e) {
      console.warn('Storage sync error:', e);
    }
  }, [user, categories, transactions, transferLinks, importBatches]);

  const login = (email: string, name?: string) => {
    const newUser: User = {
      id: user?.id || 'usr_' + Date.now(),
      email,
      name: name || (email.split('@')[0].charAt(0).toUpperCase() + email.split('@')[0].slice(1)),
    };
    setUser(newUser);
  };

  const logout = () => {
    setUser(null);
  };

  const updateUserProfile = (updates: Partial<User>) => {
    if (!user) return;
    setUser({ ...user, ...updates });
  };

  // Transaction Actions
  const addTransaction = (data: Omit<Transaction, 'id' | 'userId' | 'createdAt'>): Transaction => {
    const newTx: Transaction = {
      ...data,
      id: 'tx_' + Date.now() + '_' + Math.random().toString(36).substring(2, 7),
      userId: user?.id || 'usr_01',
      createdAt: new Date().toISOString(),
    };
    setTransactions((prev) => [newTx, ...prev]);
    return newTx;
  };

  const addBatchTransactions = (
    items: Array<Omit<Transaction, 'id' | 'userId' | 'createdAt'>>
  ): Transaction[] => {
    const baseTime = Date.now();
    const newTxs: Transaction[] = items.map((item, index) => ({
      ...item,
      id: `tx_${baseTime}_${index}_${Math.random().toString(36).substring(2, 7)}`,
      userId: user?.id || 'usr_01',
      createdAt: new Date(baseTime + index * 10).toISOString(),
    }));
    setTransactions((prev) => [...newTxs, ...prev]);
    return newTxs;
  };

  const updateTransaction = (id: string, updates: Partial<Transaction>) => {
    setTransactions((prev) =>
      prev.map((tx) => (tx.id === id ? { ...tx, ...updates } : tx))
    );
  };

  const deleteTransaction = (id: string) => {
    // Also remove any transfer links referencing this transaction
    setTransferLinks((prev) =>
      prev.filter((link) => link.outTransactionId !== id && link.inTransactionId !== id)
    );
    setTransactions((prev) => prev.filter((tx) => tx.id !== id));
  };

  const deleteTransactionsBatch = (ids: string[]) => {
    const idSet = new Set(ids);
    setTransferLinks((prev) =>
      prev.filter((link) => !idSet.has(link.outTransactionId) && !idSet.has(link.inTransactionId))
    );
    setTransactions((prev) => prev.filter((tx) => !idSet.has(tx.id)));
  };

  // Category Actions
  const addCategory = (name: string, kind: 'income' | 'expense'): Category => {
    const newCat: Category = {
      id: 'cat_' + Date.now(),
      userId: user?.id || 'usr_01',
      name: name.trim(),
      kind,
    };
    setCategories((prev) => [...prev, newCat]);
    return newCat;
  };

  const updateCategory = (id: string, updates: Partial<Category>) => {
    setCategories((prev) =>
      prev.map((cat) => (cat.id === id ? { ...cat, ...updates } : cat))
    );
  };

  const deleteCategory = (id: string) => {
    // Nullify category references in transactions
    setTransactions((prev) =>
      prev.map((tx) => (tx.categoryId === id ? { ...tx, categoryId: null } : tx))
    );
    setCategories((prev) => prev.filter((cat) => cat.id !== id));
  };

  // Transfer Link Actions
  const linkTransfers = (outTransactionId: string, inTransactionId: string, matchedAmount: number): TransferLink => {
    const outTx = transactions.find((t) => t.id === outTransactionId);
    const inTx = transactions.find((t) => t.id === inTransactionId);

    if (!outTx || outTx.type !== 'TRANSFER_OUT') {
      throw new Error('Out transaction must be of type TRANSFER_OUT');
    }
    if (!inTx || inTx.type !== 'TRANSFER_IN') {
      throw new Error('In transaction must be of type TRANSFER_IN');
    }

    const newLink: TransferLink = {
      id: 'link_' + Date.now(),
      outTransactionId,
      inTransactionId,
      matchedAmount: Math.abs(matchedAmount),
      createdAt: new Date().toISOString(),
    };

    setTransferLinks((prev) => [...prev, newLink]);
    return newLink;
  };

  const unlinkTransfer = (linkId: string) => {
    setTransferLinks((prev) => prev.filter((l) => l.id !== linkId));
  };

  // Import Batch Actions
  const importTransactionsBatch = (
    filename: string,
    rows: Array<{
      date: string;
      description?: string;
      counterparty: string;
      amount: number;
      type: Transaction['type'];
      categoryId?: string | null;
    }>
  ): ImportBatch => {
    const batchId = 'batch_' + Date.now();
    const newBatch: ImportBatch = {
      id: batchId,
      userId: user?.id || 'usr_01',
      filename,
      importedAt: new Date().toISOString(),
      rowCount: rows.length,
    };

    const newTransactions: Transaction[] = rows.map((r, idx) => ({
      id: `tx_imp_${Date.now()}_${idx}`,
      userId: user?.id || 'usr_01',
      categoryId: r.categoryId || null,
      importBatchId: batchId,
      type: r.type,
      amount: Math.abs(r.amount),
      date: r.date,
      counterparty: r.counterparty || 'Unknown',
      note: r.description || undefined,
      createdAt: new Date().toISOString(),
    }));

    setImportBatches((prev) => [newBatch, ...prev]);
    setTransactions((prev) => [...newTransactions, ...prev]);
    return newBatch;
  };

  const resetToSeedData = () => {
    setUser(INITIAL_USER);
    setCategories(INITIAL_CATEGORIES);
    setTransactions(INITIAL_TRANSACTIONS);
    setTransferLinks(INITIAL_TRANSFER_LINKS);
    setImportBatches(INITIAL_IMPORT_BATCHES);
    setCurrencyState(DEFAULT_CURRENCY);
    localStorage.removeItem(STORAGE_KEY + '_user');
    localStorage.removeItem(STORAGE_KEY + '_categories');
    localStorage.removeItem(STORAGE_KEY + '_transactions');
    localStorage.removeItem(STORAGE_KEY + '_links');
    localStorage.removeItem(STORAGE_KEY + '_batches');
    localStorage.removeItem(STORAGE_KEY + '_currency');
  };

  // DERIVED COMPUTATIONS
  // 1. Metrics: Income, Expense, Net Position (TRANSFERS MUST STRICTLY BE EXCLUDED)
  const metrics = useMemo(() => {
    let totalIncome = 0;
    let totalExpense = 0;

    for (const tx of transactions) {
      if (tx.type === 'INCOME') {
        totalIncome += tx.amount;
      } else if (tx.type === 'EXPENSE') {
        totalExpense += tx.amount;
      }
      // TRANSFER_OUT and TRANSFER_IN are NEVER summed into Income / Expense
    }

    const netPosition = totalIncome - totalExpense;

    // Calculate total open loans (outstanding balance of TRANSFER_OUT transactions)
    const outLinksMap = new Map<string, number>();
    for (const link of transferLinks) {
      const current = outLinksMap.get(link.outTransactionId) || 0;
      outLinksMap.set(link.outTransactionId, current + link.matchedAmount);
    }

    let totalOpenLoans = 0;
    for (const tx of transactions) {
      if (tx.type === 'TRANSFER_OUT') {
        const linked = outLinksMap.get(tx.id) || 0;
        const remaining = Math.max(0, tx.amount - linked);
        totalOpenLoans += remaining;
      }
    }

    // Calculate unlinked repayments
    const inLinksMap = new Map<string, number>();
    for (const link of transferLinks) {
      const current = inLinksMap.get(link.inTransactionId) || 0;
      inLinksMap.set(link.inTransactionId, current + link.matchedAmount);
    }

    let unlinkedRepaymentsTotal = 0;
    for (const tx of transactions) {
      if (tx.type === 'TRANSFER_IN') {
        const linked = inLinksMap.get(tx.id) || 0;
        const remaining = Math.max(0, tx.amount - linked);
        unlinkedRepaymentsTotal += remaining;
      }
    }

    return {
      totalIncome,
      totalExpense,
      netPosition,
      totalOpenLoans,
      unlinkedRepaymentsTotal,
    };
  }, [transactions, transferLinks]);

  // 2. Open Loans Details
  const allOpenLoans = useMemo(() => {
    const outLinksMap = new Map<string, number>();
    for (const link of transferLinks) {
      const current = outLinksMap.get(link.outTransactionId) || 0;
      outLinksMap.set(link.outTransactionId, current + link.matchedAmount);
    }

    const open: Array<Transaction & { remainingAmount: number; linkedAmount: number }> = [];
    for (const tx of transactions) {
      if (tx.type === 'TRANSFER_OUT') {
        const linked = outLinksMap.get(tx.id) || 0;
        const remaining = Math.max(0, tx.amount - linked);
        if (remaining > 0.001) {
          open.push({
            ...tx,
            remainingAmount: remaining,
            linkedAmount: linked,
          });
        }
      }
    }
    return open.sort((a, b) => new Date(b.date).getTime() - new Date(a.date).getTime());
  }, [transactions, transferLinks]);

  // 3. Unlinked Repayments
  const unlinkedRepayments = useMemo(() => {
    const inLinksMap = new Map<string, number>();
    for (const link of transferLinks) {
      const current = inLinksMap.get(link.inTransactionId) || 0;
      inLinksMap.set(link.inTransactionId, current + link.matchedAmount);
    }

    const unlinked: UnlinkedRepayment[] = [];
    for (const tx of transactions) {
      if (tx.type === 'TRANSFER_IN') {
        const linked = inLinksMap.get(tx.id) || 0;
        const remaining = Math.max(0, tx.amount - linked);
        if (remaining > 0.001) {
          unlinked.push({
            ...tx,
            remainingUnlinkedAmount: remaining,
            linkedAmount: linked,
          });
        }
      }
    }
    return unlinked.sort((a, b) => new Date(b.date).getTime() - new Date(a.date).getTime());
  }, [transactions, transferLinks]);

  // 4. Settled links detail
  const allSettledLinks = useMemo(() => {
    const txMap = new Map(transactions.map((t) => [t.id, t]));
    const list: SettledLinkDetail[] = [];

    for (const link of transferLinks) {
      const outTx = txMap.get(link.outTransactionId);
      const inTx = txMap.get(link.inTransactionId);
      if (outTx && inTx) {
        list.push({
          linkId: link.id,
          matchedAmount: link.matchedAmount,
          createdAt: link.createdAt,
          outTx,
          inTx,
        });
      }
    }
    return list.sort((a, b) => new Date(b.createdAt).getTime() - new Date(a.createdAt).getTime());
  }, [transferLinks, transactions]);

  // 5. Loan Summaries grouped by counterparty
  const loanSummariesByCounterparty = useMemo(() => {
    const outLinksMap = new Map<string, number>();
    for (const link of transferLinks) {
      const current = outLinksMap.get(link.outTransactionId) || 0;
      outLinksMap.set(link.outTransactionId, current + link.matchedAmount);
    }

    const counterpartyMap = new Map<string, LoanSummaryItem>();

    for (const tx of transactions) {
      if (tx.type === 'TRANSFER_OUT') {
        const party = tx.counterparty || 'Unspecified';
        if (!counterpartyMap.has(party)) {
          counterpartyMap.set(party, {
            counterparty: party,
            totalLoaned: 0,
            totalSettled: 0,
            outstanding: 0,
            unsettledTxCount: 0,
            openTransactions: [],
            settledTransactions: [],
          });
        }
        const item = counterpartyMap.get(party)!;
        const linked = outLinksMap.get(tx.id) || 0;
        const remaining = Math.max(0, tx.amount - linked);

        item.totalLoaned += tx.amount;
        item.totalSettled += linked;
        item.outstanding += remaining;

        if (remaining > 0.001) {
          item.unsettledTxCount += 1;
          item.openTransactions.push({
            ...tx,
            remainingAmount: remaining,
            linkedAmount: linked,
          });
        } else {
          item.settledTransactions.push({
            ...tx,
            linkedAmount: linked,
          });
        }
      }
    }

    return Array.from(counterpartyMap.values()).sort((a, b) => b.outstanding - a.outstanding);
  }, [transactions, transferLinks]);

  return (
    <MockDataContext.Provider
      value={{
        user,
        login,
        logout,
        updateUserProfile,
        transactions,
        addTransaction,
        addBatchTransactions,
        updateTransaction,
        deleteTransaction,
        deleteTransactionsBatch,
        categories,
        addCategory,
        updateCategory,
        deleteCategory,
        transferLinks,
        linkTransfers,
        unlinkTransfer,
        importBatches,
        importTransactionsBatch,
        metrics,
        loanSummariesByCounterparty,
        allOpenLoans,
        unlinkedRepayments,
        allSettledLinks,
        currency,
        setCurrency,
        currencyConfig,
        formatAmount,
        resetToSeedData,
      }}
    >
      {children}
    </MockDataContext.Provider>
  );
};

export const useMockData = () => {
  const context = useContext(MockDataContext);
  if (!context) {
    throw new Error('useMockData must be used within a MockDataProvider');
  }
  return context;
};
