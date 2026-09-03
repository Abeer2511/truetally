import { User, Category, Transaction, TransferLink, ImportBatch } from '../types/models';

export const INITIAL_USER: User = {
  id: 'usr_01',
  name: 'Julian Thorne',
  email: 'julian@thorne.capital',
};

export const INITIAL_CATEGORIES: Category[] = [
  // Income
  { id: 'cat_sal', userId: 'usr_01', name: 'Executive Salary', kind: 'income' },
  { id: 'cat_consult', userId: 'usr_01', name: 'Advisory Retainer', kind: 'income' },
  { id: 'cat_yield', userId: 'usr_01', name: 'Treasury & Yield', kind: 'income' },
  
  // Expense
  { id: 'cat_lease', userId: 'usr_01', name: 'Private Lease & Residence', kind: 'expense' },
  { id: 'cat_groc', userId: 'usr_01', name: 'Provisions & Cellar', kind: 'expense' },
  { id: 'cat_dining', userId: 'usr_01', name: 'Dining & Hospitality', kind: 'expense' },
  { id: 'cat_travel', userId: 'usr_01', name: 'Aviation & Transit', kind: 'expense' },
  { id: 'cat_sub', userId: 'usr_01', name: 'Subscriptions & Systems', kind: 'expense' },
];

export const INITIAL_TRANSACTIONS: Transaction[] = [
  // 1. Unlinked Repayment (TRANSFER_IN) - Sophie Moreau paid back, waiting to be linked
  {
    id: 'tx_repay_unlinked_01',
    userId: 'usr_01',
    categoryId: null,
    importBatchId: null,
    type: 'TRANSFER_IN',
    amount: 350.0,
    date: '2026-08-29',
    counterparty: 'Sophie Moreau',
    note: 'Repayment for gallery auction catalogue',
    createdAt: '2026-08-29T14:30:00Z',
  },
  // 2. Lease payment (EXPENSE)
  {
    id: 'tx_exp_01',
    userId: 'usr_01',
    categoryId: 'cat_lease',
    importBatchId: null,
    type: 'EXPENSE',
    amount: 3200.0,
    date: '2026-08-28',
    counterparty: 'Mayfair Properties Ltd',
    note: 'Monthly lease installment',
    createdAt: '2026-08-28T09:00:00Z',
    isRecurring: true,
    recurringFrequency: 'MONTHLY',
  },
  // 3. Provisions & Cellar (EXPENSE)
  {
    id: 'tx_exp_02',
    userId: 'usr_01',
    categoryId: 'cat_groc',
    importBatchId: null,
    type: 'EXPENSE',
    amount: 248.5,
    date: '2026-08-27',
    counterparty: 'Fortnum & Mason',
    note: 'Weekly cellar reserves & specialty teas',
    createdAt: '2026-08-27T17:15:00Z',
  },
  // 4. Dining (EXPENSE)
  {
    id: 'tx_exp_03',
    userId: 'usr_01',
    categoryId: 'cat_dining',
    importBatchId: null,
    type: 'EXPENSE',
    amount: 315.0,
    date: '2026-08-25',
    counterparty: 'Le Gavroche',
    note: 'Dinner with research colleagues',
    createdAt: '2026-08-25T21:40:00Z',
  },
  // 5. Unsettled Temporary Loan (TRANSFER_OUT) to Arthur Vance
  {
    id: 'tx_loan_arthur',
    userId: 'usr_01',
    categoryId: null,
    importBatchId: null,
    type: 'TRANSFER_OUT',
    amount: 850.0,
    date: '2026-08-22',
    counterparty: 'Arthur Vance',
    note: 'Alpine chalet deposit advance (outstanding)',
    createdAt: '2026-08-22T11:20:00Z',
  },
  // 6. Linked Repayment (TRANSFER_IN) from Clara Beauchamp
  {
    id: 'tx_repay_clara',
    userId: 'usr_01',
    categoryId: null,
    importBatchId: null,
    type: 'TRANSFER_IN',
    amount: 250.0,
    date: '2026-08-20',
    counterparty: 'Clara Beauchamp',
    note: 'Partial reimbursement for opera box tickets',
    createdAt: '2026-08-20T16:05:00Z',
  },
  // 7. Travel (EXPENSE)
  {
    id: 'tx_exp_04',
    userId: 'usr_01',
    categoryId: 'cat_travel',
    importBatchId: null,
    type: 'EXPENSE',
    amount: 185.0,
    date: '2026-08-18',
    counterparty: 'Eurostar International',
    note: 'First-class transit to Brussels',
    createdAt: '2026-08-18T08:10:00Z',
  },
  // 8. Advisory Retainer (INCOME)
  {
    id: 'tx_inc_consult',
    userId: 'usr_01',
    categoryId: 'cat_consult',
    importBatchId: null,
    type: 'INCOME',
    amount: 2400.0,
    date: '2026-08-15',
    counterparty: 'Vesper Dynamics AG',
    note: 'Q3 Board Advisory honorarium',
    createdAt: '2026-08-15T10:00:00Z',
  },
  // 9. Fully Settled Repayment (TRANSFER_IN) from Lucian Drake
  {
    id: 'tx_repay_lucian',
    userId: 'usr_01',
    categoryId: null,
    importBatchId: null,
    type: 'TRANSFER_IN',
    amount: 1200.0,
    date: '2026-08-14',
    counterparty: 'Lucian Drake',
    note: 'Wire settlement for audio equipment',
    createdAt: '2026-08-14T15:45:00Z',
  },
  // 10. Partially Settled Loan (TRANSFER_OUT) to Clara Beauchamp ($400 total, $250 repaid)
  {
    id: 'tx_loan_clara',
    userId: 'usr_01',
    categoryId: null,
    importBatchId: null,
    type: 'TRANSFER_OUT',
    amount: 400.0,
    date: '2026-08-12',
    counterparty: 'Clara Beauchamp',
    note: 'Advance for Royal Opera box tier',
    createdAt: '2026-08-12T13:10:00Z',
  },
  // 11. Provisions (EXPENSE)
  {
    id: 'tx_exp_05',
    userId: 'usr_01',
    categoryId: 'cat_groc',
    importBatchId: null,
    type: 'EXPENSE',
    amount: 172.4,
    date: '2026-08-10',
    counterparty: 'Daylesford Organic',
    note: 'Seasonal estate produce',
    createdAt: '2026-08-10T11:45:00Z',
  },
  // 12. Cloud/Infrastructure (EXPENSE)
  {
    id: 'tx_exp_06',
    userId: 'usr_01',
    categoryId: 'cat_sub',
    importBatchId: null,
    type: 'EXPENSE',
    amount: 140.0,
    date: '2026-08-05',
    counterparty: 'Hetzner Dedicated Systems',
    note: 'Private encrypted archival cluster',
    createdAt: '2026-08-05T02:00:00Z',
  },
  // 13. Fully Settled Loan (TRANSFER_OUT) to Lucian Drake
  {
    id: 'tx_loan_lucian',
    userId: 'usr_01',
    categoryId: null,
    importBatchId: null,
    type: 'TRANSFER_OUT',
    amount: 1200.0,
    date: '2026-08-04',
    counterparty: 'Lucian Drake',
    note: 'Emergency gear acquisition loan',
    createdAt: '2026-08-04T09:30:00Z',
  },
  // 14. Monthly Salary (INCOME)
  {
    id: 'tx_inc_salary',
    userId: 'usr_01',
    categoryId: 'cat_sal',
    importBatchId: null,
    type: 'INCOME',
    amount: 8750.0,
    date: '2026-08-01',
    counterparty: 'Acutis Advisory Partners',
    note: 'Direct payroll distribution - August',
    createdAt: '2026-08-01T08:00:00Z',
  },
  // 15. July Salary (INCOME - for historical charting)
  {
    id: 'tx_inc_salary_jul',
    userId: 'usr_01',
    categoryId: 'cat_sal',
    importBatchId: null,
    type: 'INCOME',
    amount: 8750.0,
    date: '2026-07-01',
    counterparty: 'Acutis Advisory Partners',
    note: 'Direct payroll distribution - July',
    createdAt: '2026-07-01T08:00:00Z',
  },
  // 16. July Expenses
  {
    id: 'tx_exp_jul_01',
    userId: 'usr_01',
    categoryId: 'cat_lease',
    importBatchId: null,
    type: 'EXPENSE',
    amount: 3200.0,
    date: '2026-07-02',
    counterparty: 'Mayfair Properties Ltd',
    note: 'Monthly lease installment',
    createdAt: '2026-07-02T09:00:00Z',
  },
  {
    id: 'tx_exp_jul_02',
    userId: 'usr_01',
    categoryId: 'cat_dining',
    importBatchId: null,
    type: 'EXPENSE',
    amount: 640.0,
    date: '2026-07-16',
    counterparty: 'The Connaught Bar',
    note: 'Private client reception',
    createdAt: '2026-07-16T22:00:00Z',
  },
];

export const INITIAL_TRANSFER_LINKS: TransferLink[] = [
  // Clara: $400 out, $250 linked -> $150 remaining outstanding
  {
    id: 'link_clara_01',
    outTransactionId: 'tx_loan_clara',
    inTransactionId: 'tx_repay_clara',
    matchedAmount: 250.0,
    createdAt: '2026-08-20T16:10:00Z',
  },
  // Lucian: $1200 out, $1200 linked -> fully settled
  {
    id: 'link_lucian_01',
    outTransactionId: 'tx_loan_lucian',
    inTransactionId: 'tx_repay_lucian',
    matchedAmount: 1200.0,
    createdAt: '2026-08-14T16:00:00Z',
  },
];

export const INITIAL_IMPORT_BATCHES: ImportBatch[] = [
  {
    id: 'batch_seed_01',
    userId: 'usr_01',
    filename: 'statement_coutts_202608.csv',
    importedAt: '2026-08-01T08:05:00Z',
    rowCount: 2,
  },
];

export const SAMPLE_CSV_CONTENT = `Date,Description,Amount,Counterparty,Type
2026-09-01,Advisory Consultancy Dividend,3400.00,Vesper Dynamics AG,INCOME
2026-09-02,Private Archive Vault Rental,450.00,Swiss Vault Services,EXPENSE
2026-09-02,Temporary loan for transport,180.00,Arthur Vance,TRANSFER_OUT
2026-09-03,Settlement for gallery auction,350.00,Sophie Moreau,TRANSFER_IN`;
