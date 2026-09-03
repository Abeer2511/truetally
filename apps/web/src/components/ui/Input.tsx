import React, { InputHTMLAttributes, forwardRef } from 'react';

export interface InputProps extends InputHTMLAttributes<HTMLInputElement> {
  label?: string;
  error?: string;
  hint?: string;
}

export const Input = forwardRef<HTMLInputElement, InputProps>(
  ({ label, error, hint, className = '', id, ...props }, ref) => {
    const inputId = id || (label ? label.toLowerCase().replace(/\s+/g, '-') : undefined);

    return (
      <div className="flex flex-col gap-1.5 w-full text-left">
        {label && (
          <label htmlFor={inputId} className="text-xs font-sans font-medium text-[rgba(236,228,211,0.7)] tracking-wide">
            {label}
          </label>
        )}
        <input
          ref={ref}
          id={inputId}
          className={`bg-[#191612] text-[#ECE4D3] border border-[rgba(236,228,211,0.12)] rounded px-3 py-2 text-sm placeholder-[rgba(236,228,211,0.25)] focus:border-[#C2A468] focus:outline-none focus:ring-1 focus:ring-[#C2A468] transition-colors disabled:opacity-50 ${
            error ? 'border-[#9C5B44] focus:border-[#9C5B44] focus:ring-[#9C5B44]' : ''
          } ${className}`}
          {...props}
        />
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

Input.displayName = 'Input';
