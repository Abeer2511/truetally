import React from 'react';
import { Modal } from './Modal';
import { Button } from './Button';
import { useCurrency } from '../../hooks/useCurrency';
import { AlertTriangle, Trash2 } from 'lucide-react';

interface DeleteConfirmModalProps {
  isOpen: boolean;
  onClose: () => void;
  onConfirm: () => void;
  title?: string;
  itemCount?: number;
  totalAmount?: number;
  counterparty?: string;
  isBatch?: boolean;
}

export const DeleteConfirmModal: React.FC<DeleteConfirmModalProps> = ({
  isOpen,
  onClose,
  onConfirm,
  title,
  itemCount = 1,
  totalAmount,
  counterparty,
  isBatch = false,
}) => {
  const { formatAmount } = useCurrency();

  return (
    <Modal
      isOpen={isOpen}
      onClose={onClose}
      title={title || (isBatch ? `Delete ${itemCount} Ledger Entries` : 'Remove Ledger Entry')}
      maxWidth="sm"
    >
      <div className="space-y-4 pt-1 font-sans text-xs">
        <div className="p-3.5 rounded bg-[rgba(156,91,68,0.1)] border border-[rgba(156,91,68,0.25)] flex items-start gap-3">
          <div className="p-2 rounded bg-[rgba(156,91,68,0.2)] text-[#B87258] shrink-0">
            <AlertTriangle className="w-4 h-4" />
          </div>
          <div className="space-y-1">
            <p className="font-medium text-[#ECE4D3] text-sm">
              {isBatch
                ? `Confirm mass deletion of ${itemCount} transactions?`
                : `Remove entry for ${counterparty || 'this party'}?`}
            </p>
            <p className="text-[rgba(236,228,211,0.6)] leading-relaxed">
              {isBatch ? (
                <>
                  You are about to permanently delete <strong className="text-[#ECE4D3]">{itemCount} selected transactions</strong>
                  {totalAmount !== undefined && (
                    <> totaling <strong className="text-[#ECE4D3] font-mono">{formatAmount(totalAmount)}</strong></>
                  )}.
                </>
              ) : (
                'This record will be permanently deleted from your private ledger.'
              )}
            </p>
            <p className="text-[11px] text-[#C2A468] pt-1">
              Note: Any interpersonal transfer links linked to these entries will be automatically reconciled and unlinked.
            </p>
          </div>
        </div>

        {/* Footer Actions */}
        <div className="flex items-center justify-end gap-3 pt-3 border-t border-[rgba(236,228,211,0.08)]">
          <Button type="button" variant="secondary" onClick={onClose} size="sm">
            Cancel
          </Button>
          <button
            type="button"
            onClick={() => {
              onConfirm();
              onClose();
            }}
            className="inline-flex items-center gap-1.5 px-4 py-2 rounded bg-[#9C5B44] text-[#ECE4D3] hover:bg-[#B87258] active:bg-[#854B37] font-medium transition-colors shadow-sm cursor-pointer text-xs"
          >
            <Trash2 className="w-3.5 h-3.5" />
            {isBatch ? `Delete ${itemCount} Entries` : 'Confirm Delete'}
          </button>
        </div>
      </div>
    </Modal>
  );
};
