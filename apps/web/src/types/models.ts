export type User = {
  id: string;
  email: string;
  name: string;
};

export type CategoryKind = 'income' | 'expense';

export type Category = {
  id: string;
  userId: string;
  name: string;
  kind: CategoryKind;
};

export type TransactionType = 'INCOME' | 'EXPENSE' | 'TRANSFER_OUT' | 'TRANSFER_IN';

export type RecurrenceFrequency = 'DAILY' | 'WEEKLY' | 'BIWEEKLY' | 'MONTHLY' | 'QUARTERLY' | 'YEARLY';

export type Transaction = {
  id: string;
  userId: string;
  categoryId?: string | null;
  importBatchId?: string | null;
  type: TransactionType;
  amount: number; // Always positive; sign and netting implied by type
  date: string; // ISO date YYYY-MM-DD
  counterparty: string;
  note?: string;
  createdAt?: string;
  isRecurring?: boolean;
  recurringFrequency?: RecurrenceFrequency;
};

export type ImportBatch = {
  id: string;
  userId: string;
  filename: string;
  importedAt: string;
  rowCount: number;
};

export type TransferLink = {
  id: string;
  outTransactionId: string; // Must be TRANSFER_OUT
  inTransactionId: string;  // Must be TRANSFER_IN
  matchedAmount: number;   // Supports partial repayments
  createdAt: string;
};

export type LoanStatus = 'unsettled' | 'partially_settled' | 'settled';

export type LoanPosition = {
  counterparty: string;
  totalOut: number;
  totalSettled: number;
  outstanding: number;
  status: LoanStatus;
  outTransactions: Transaction[];
  settledLinks: Array<{
    link: TransferLink;
    inTx: Transaction;
    outTx: Transaction;
  }>;
};
