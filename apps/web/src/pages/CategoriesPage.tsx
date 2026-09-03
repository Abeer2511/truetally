import React, { useState } from 'react';
import { useCategories } from '../hooks/useCategories';
import { useTransactions } from '../hooks/useTransactions';
import { Card } from '../components/ui/Card';
import { Button } from '../components/ui/Button';
import { Input } from '../components/ui/Input';
import { Select } from '../components/ui/Select';
import { Modal } from '../components/ui/Modal';
import { Category, CategoryKind } from '../types/models';
import { Plus, Edit2, Trash2 } from 'lucide-react';

export const CategoriesPage: React.FC = () => {
  const { incomeCategories, expenseCategories, addCategory, updateCategory, deleteCategory } =
    useCategories();
  const { rawTransactions } = useTransactions();

  const [modalOpen, setModalOpen] = useState(false);
  const [editingCategory, setEditingCategory] = useState<Category | null>(null);
  const [name, setName] = useState('');
  const [kind, setKind] = useState<CategoryKind>('expense');
  const [error, setError] = useState('');

  const handleOpenAdd = (defaultKind: CategoryKind = 'expense') => {
    setEditingCategory(null);
    setName('');
    setKind(defaultKind);
    setError('');
    setModalOpen(true);
  };

  const handleOpenEdit = (category: Category) => {
    setEditingCategory(category);
    setName(category.name);
    setKind(category.kind);
    setError('');
    setModalOpen(true);
  };

  const handleSubmit = (e: React.FormEvent) => {
    e.preventDefault();
    if (!name.trim()) {
      setError('Category name cannot be empty.');
      return;
    }

    if (editingCategory) {
      updateCategory(editingCategory.id, { name: name.trim(), kind });
    } else {
      addCategory(name.trim(), kind);
    }
    setModalOpen(false);
  };

  const handleDelete = (id: string, catName: string) => {
    if (window.confirm(`Delete category "${catName}"? Linked transactions will become uncategorized.`)) {
      deleteCategory(id);
    }
  };

  // Compute transaction counts per category
  const txCountMap = React.useMemo(() => {
    const map = new Map<string, number>();
    for (const tx of rawTransactions) {
      if (tx.categoryId) {
        map.set(tx.categoryId, (map.get(tx.categoryId) || 0) + 1);
      }
    }
    return map;
  }, [rawTransactions]);

  return (
    <div className="space-y-8 pb-16">
      {/* Header */}
      <div className="flex flex-col sm:flex-row sm:items-center justify-between gap-4 border-b border-[rgba(236,228,211,0.08)] pb-5">
        <div>
          <h2 className="font-serif text-2xl font-normal text-[#ECE4D3] tracking-tight">
            Ledger Categories
          </h2>
          <p className="text-xs text-[rgba(236,228,211,0.5)] mt-1 font-sans">
            User-defined classification tags tagged as income or expense kinds.
          </p>
        </div>
        <Button variant="primary" size="sm" onClick={() => handleOpenAdd('expense')}>
          <Plus className="w-4 h-4 mr-1.5" />
          New Category
        </Button>
      </div>

      <div className="grid grid-cols-1 lg:grid-cols-2 gap-8">
        {/* Income Categories */}
        <Card
          title="Income Kinds"
          subtitle="Taxonomies for inflows & honorariums"
          action={
            <Button variant="ghost" size="sm" onClick={() => handleOpenAdd('income')} className="text-xs">
              <Plus className="w-3.5 h-3.5 mr-1" /> Add Income
            </Button>
          }
          noPadding
        >
          <div className="divide-y divide-[rgba(236,228,211,0.06)] font-sans text-xs">
            {incomeCategories.map((cat: Category) => {
              const count = txCountMap.get(cat.id) || 0;
              return (
                <div
                  key={cat.id}
                  className="px-5 py-3.5 flex items-center justify-between hover:bg-[rgba(236,228,211,0.02)] transition-colors group"
                >
                  <div className="flex items-center gap-3">
                    <span className="w-2 h-2 rounded-full bg-[#5E7A5E]" />
                    <span className="font-medium text-[#ECE4D3]">{cat.name}</span>
                    <span className="text-[10px] text-[rgba(236,228,211,0.4)]">
                      {count} transaction{count === 1 ? '' : 's'}
                    </span>
                  </div>

                  <div className="flex items-center gap-1 opacity-60 group-hover:opacity-100 transition-opacity">
                    <button
                      onClick={() => handleOpenEdit(cat)}
                      title="Edit category"
                      className="p-1 text-[rgba(236,228,211,0.5)] hover:text-[#C2A468] transition-colors"
                    >
                      <Edit2 className="w-3.5 h-3.5" />
                    </button>
                    <button
                      onClick={() => handleDelete(cat.id, cat.name)}
                      title="Delete category"
                      className="p-1 text-[rgba(236,228,211,0.5)] hover:text-[#B87258] transition-colors"
                    >
                      <Trash2 className="w-3.5 h-3.5" />
                    </button>
                  </div>
                </div>
              );
            })}
          </div>
        </Card>

        {/* Expense Categories */}
        <Card
          title="Expense Kinds"
          subtitle="Taxonomies for personal & household outflows"
          action={
            <Button variant="ghost" size="sm" onClick={() => handleOpenAdd('expense')} className="text-xs">
              <Plus className="w-3.5 h-3.5 mr-1" /> Add Expense
            </Button>
          }
          noPadding
        >
          <div className="divide-y divide-[rgba(236,228,211,0.06)] font-sans text-xs">
            {expenseCategories.map((cat: Category) => {
              const count = txCountMap.get(cat.id) || 0;
              return (
                <div
                  key={cat.id}
                  className="px-5 py-3.5 flex items-center justify-between hover:bg-[rgba(236,228,211,0.02)] transition-colors group"
                >
                  <div className="flex items-center gap-3">
                    <span className="w-2 h-2 rounded-full bg-[#9C5B44]" />
                    <span className="font-medium text-[#ECE4D3]">{cat.name}</span>
                    <span className="text-[10px] text-[rgba(236,228,211,0.4)]">
                      {count} transaction{count === 1 ? '' : 's'}
                    </span>
                  </div>

                  <div className="flex items-center gap-1 opacity-60 group-hover:opacity-100 transition-opacity">
                    <button
                      onClick={() => handleOpenEdit(cat)}
                      title="Edit category"
                      className="p-1 text-[rgba(236,228,211,0.5)] hover:text-[#C2A468] transition-colors"
                    >
                      <Edit2 className="w-3.5 h-3.5" />
                    </button>
                    <button
                      onClick={() => handleDelete(cat.id, cat.name)}
                      title="Delete category"
                      className="p-1 text-[rgba(236,228,211,0.5)] hover:text-[#B87258] transition-colors"
                    >
                      <Trash2 className="w-3.5 h-3.5" />
                    </button>
                  </div>
                </div>
              );
            })}
          </div>
        </Card>
      </div>

      {/* Category Modal */}
      <Modal
        isOpen={modalOpen}
        onClose={() => setModalOpen(false)}
        title={editingCategory ? 'Edit Category' : 'Create Category'}
        description="Categories label transactions for periodic reporting and cashflow breakdown."
      >
        <form onSubmit={handleSubmit} className="space-y-4 pt-1">
          <Input
            label="Category Name"
            value={name}
            onChange={(e: React.ChangeEvent<HTMLInputElement>) => setName(e.target.value)}
            placeholder="e.g. Fine Wine & Spirits"
            error={error}
          />

          <Select
            label="Category Classification Kind"
            value={kind}
            onChange={(e: React.ChangeEvent<HTMLSelectElement>) => setKind(e.target.value as CategoryKind)}
            options={[
              { value: 'expense', label: 'Expense Outflow' },
              { value: 'income', label: 'Income Inflow' },
            ]}
          />

          <div className="flex justify-end gap-3 pt-4 border-t border-[rgba(236,228,211,0.08)]">
            <Button type="button" variant="secondary" onClick={() => setModalOpen(false)}>
              Cancel
            </Button>
            <Button type="submit" variant="primary">
              {editingCategory ? 'Save Changes' : 'Create Category'}
            </Button>
          </div>
        </form>
      </Modal>
    </div>
  );
};
