import React, { useEffect, useRef } from 'react';
import { X } from 'lucide-react';

export interface ModalProps {
  isOpen: boolean;
  onClose: () => void;
  title?: string;
  description?: string;
  children: React.ReactNode;
  maxWidth?: 'sm' | 'md' | 'lg' | 'xl';
}

export const Modal: React.FC<ModalProps> = ({
  isOpen,
  onClose,
  title,
  description,
  children,
  maxWidth = 'md',
}) => {
  const modalRef = useRef<HTMLDivElement>(null);

  useEffect(() => {
    const handleKeyDown = (e: KeyboardEvent) => {
      if (e.key === 'Escape' && isOpen) {
        onClose();
      }
    };
    if (isOpen) {
      document.body.style.overflow = 'hidden';
      window.addEventListener('keydown', handleKeyDown);
    }
    return () => {
      document.body.style.overflow = '';
      window.removeEventListener('keydown', handleKeyDown);
    };
  }, [isOpen, onClose]);

  if (!isOpen) return null;

  const maxWidthClass = {
    sm: 'max-w-sm',
    md: 'max-w-md',
    lg: 'max-w-lg',
    xl: 'max-w-2xl',
  }[maxWidth];

  return (
    <div
      className="fixed inset-0 z-50 flex items-center justify-center p-4 sm:p-6 bg-black/75 backdrop-blur-xs transition-opacity duration-200"
      onClick={(e) => {
        if (e.target === e.currentTarget) onClose();
      }}
      role="dialog"
      aria-modal="true"
    >
      <div
        ref={modalRef}
        className={`w-full ${maxWidthClass} bg-[#181511] border border-[rgba(236,228,211,0.12)] rounded shadow-2xl p-6 relative transform transition-all duration-200 scale-100 opacity-100`}
      >
        <div className="flex items-start justify-between pb-4 mb-4 border-b border-[rgba(236,228,211,0.08)]">
          <div>
            {title && (
              <h2 className="font-serif text-xl font-normal text-[#ECE4D3] tracking-tight">
                {title}
              </h2>
            )}
            {description && (
              <p className="text-xs text-[rgba(236,228,211,0.6)] mt-1 font-sans">
                {description}
              </p>
            )}
          </div>
          <button
            onClick={onClose}
            className="text-[rgba(236,228,211,0.5)] hover:text-[#ECE4D3] p-1 rounded hover:bg-[rgba(236,228,211,0.08)] transition-colors"
            aria-label="Close modal"
          >
            <X className="w-4 h-4" />
          </button>
        </div>

        <div className="text-left font-sans">{children}</div>
      </div>
    </div>
  );
};
