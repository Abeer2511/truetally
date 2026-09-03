import { useMockData } from '../context/MockDataContext';
import { CURRENCIES, CurrencyCode } from '../types/currency';

export const useCurrency = () => {
  const { currency, setCurrency, currencyConfig, formatAmount } = useMockData();

  return {
    currency,
    setCurrency,
    currencyConfig,
    formatAmount,
    currencies: CURRENCIES,
  };
};

export type { CurrencyCode };
