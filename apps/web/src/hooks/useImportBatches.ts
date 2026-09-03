import { useMockData } from '../context/MockDataContext';

export const useImportBatches = () => {
  const { importBatches, importTransactionsBatch } = useMockData();

  return {
    batches: importBatches,
    importBatch: importTransactionsBatch,
    isLoading: false,
    error: null,
  };
};
