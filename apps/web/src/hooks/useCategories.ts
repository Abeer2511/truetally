import { useMemo } from 'react';
import { useMockData } from '../context/MockDataContext';

export const useCategories = () => {
  const { categories, addCategory, updateCategory, deleteCategory } = useMockData();

  const incomeCategories = useMemo(
    () => categories.filter((c) => c.kind === 'income'),
    [categories]
  );

  const expenseCategories = useMemo(
    () => categories.filter((c) => c.kind === 'expense'),
    [categories]
  );

  const categoryMap = useMemo(() => {
    return new Map(categories.map((c) => [c.id, c]));
  }, [categories]);

  return {
    categories,
    incomeCategories,
    expenseCategories,
    categoryMap,
    addCategory,
    updateCategory,
    deleteCategory,
    isLoading: false,
    error: null,
  };
};
