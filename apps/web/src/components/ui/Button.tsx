import React, { ButtonHTMLAttributes, forwardRef } from 'react';

export interface ButtonProps extends ButtonHTMLAttributes<HTMLButtonElement> {
  variant?: 'primary' | 'secondary' | 'ghost' | 'danger';
  size?: 'sm' | 'md' | 'lg';
  fullWidth?: boolean;
}

export const Button = forwardRef<HTMLButtonElement, ButtonProps>(
  ({ variant = 'primary', size = 'md', fullWidth = false, className = '', children, disabled, ...props }, ref) => {
    const baseStyles =
      'inline-flex items-center justify-center font-sans tracking-wide transition-colors cursor-pointer select-none rounded disabled:opacity-40 disabled:cursor-not-allowed focus-visible:outline focus-visible:outline-1 focus-visible:outline-[#C2A468] focus-visible:outline-offset-2';

    const sizeStyles = {
      sm: 'text-xs px-2.5 py-1.5 gap-1.5',
      md: 'text-sm px-3.5 py-2 gap-2',
      lg: 'text-base px-5 py-2.5 gap-2.5',
    }[size];

    const variantStyles = {
      primary:
        'bg-[#C2A468] text-[#15130F] font-medium hover:bg-[#D4BA7B] active:bg-[#AB8F54] border border-[#C2A468]',
      secondary:
        'bg-transparent text-[#ECE4D3] border border-[rgba(236,228,211,0.18)] hover:bg-[rgba(236,228,211,0.06)] hover:border-[rgba(236,228,211,0.3)]',
      ghost:
        'bg-transparent text-[rgba(236,228,211,0.7)] hover:text-[#ECE4D3] hover:bg-[rgba(236,228,211,0.06)] border border-transparent',
      danger:
        'bg-transparent text-[#B87258] border border-[rgba(156,91,68,0.35)] hover:bg-[rgba(156,91,68,0.12)] hover:border-[#9C5B44]',
    }[variant];

    const widthStyle = fullWidth ? 'w-full' : '';

    return (
      <button
        ref={ref}
        className={`${baseStyles} ${sizeStyles} ${variantStyles} ${widthStyle} ${className}`}
        disabled={disabled}
        {...props}
      >
        {children}
      </button>
    );
  }
);

Button.displayName = 'Button';
