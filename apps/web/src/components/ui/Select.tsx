import React, { SelectHTMLAttributes, forwardRef } from 'react';

export interface SelectProps extends SelectHTMLAttributes<HTMLSelectElement> {
  label?: string;
  error?: string;
  hint?: string;
  options?: Array<{ value: string; label: string }>;
}

export const Select = forwardRef<HTMLSelectElement, SelectProps>(
  ({ label, error, hint, options, className = '', id, children, ...props }, ref) => {
    const selectId = id || (label ? label.toLowerCase().replace(/\s+/g, '-') : undefined);

    return (
      <div className="flex flex-col gap-1.5 w-full text-left">
        {label && (
          <label htmlFor={selectId} className="text-xs font-sans font-medium text-[rgba(236,228,211,0.7)] tracking-wide">
            {label}
          </label>
        )}
        <select
          ref={ref}
          id={selectId}
          className={`bg-[#191612] text-[#ECE4D3] border border-[rgba(236,228,211,0.12)] rounded px-3 py-2 text-sm focus:border-[#C2A468] focus:outline-none focus:ring-1 focus:ring-[#C2A468] transition-colors disabled:opacity-50 cursor-pointer ${
            error ? 'border-[#9C5B44]' : ''
          } ${className}`}
          {...props}
        >
          {options
            ? options.map((opt) => (
                <option key={opt.value} value={opt.value} className="bg-[#191612] text-[#ECE4D3]">
                  {opt.label}
                </option>
              ))
            : children}
        </select>
        {hint && !error && (
          <span className="text-xs text-[rgba(236,228,211,0.4)]">{hint}</span>
        )}
        {error && (
          <span className="text-xs text-[#B87258]">{error}</span>
        )}
      </div>
    );
  }
);

Select.displayName = 'Select';
