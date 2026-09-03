import React from 'react';

interface CardProps {
  title?: React.ReactNode;
  action?: React.ReactNode;
  subtitle?: string;
  children: React.ReactNode;
  className?: string;
  noPadding?: boolean;
}

export const Card: React.FC<CardProps> = ({
  title,
  action,
  subtitle,
  children,
  className = '',
  noPadding = false,
}) => {
  return (
    <div
      className={`bg-[#171511] border border-[rgba(236,228,211,0.08)] rounded relative ${className}`}
    >
      {(title || action || subtitle) && (
        <div className="flex items-center justify-between px-5 py-3.5 border-b border-[rgba(236,228,211,0.08)]">
          <div>
            {typeof title === 'string' ? (
              <h3 className="font-serif text-base text-[#ECE4D3] font-normal tracking-wide">
                {title}
              </h3>
            ) : (
              title
            )}
            {subtitle && (
              <p className="text-xs text-[rgba(236,228,211,0.5)] mt-0.5 font-sans">{subtitle}</p>
            )}
          </div>
          {action && <div>{action}</div>}
        </div>
      )}
      <div className={noPadding ? '' : 'p-5'}>{children}</div>
    </div>
  );
};
