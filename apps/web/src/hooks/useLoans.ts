import { useMockData } from '../context/MockDataContext';

export const useLoans = () => {
  const {
    loanSummariesByCounterparty,
    allOpenLoans,
    unlinkedRepayments,
    allSettledLinks,
    linkTransfers,
    unlinkTransfer,
    metrics,
  } = useMockData();

  return {
    loanSummaries: loanSummariesByCounterparty,
    openLoans: allOpenLoans,
    unlinkedRepayments,
    settledLinks: allSettledLinks,
    linkTransfers,
    unlinkTransfer,
    totalOpenLoans: metrics.totalOpenLoans,
    totalUnlinkedRepayments: metrics.unlinkedRepaymentsTotal,
    isLoading: false,
    error: null,
  };
};
