import { useState, useEffect } from 'react';
import { usePrefersReducedMotion } from './usePrefersReducedMotion';

// Ease out cubic
function easeOutCubic(x: number): number {
  return 1 - Math.pow(1 - x, 3);
}

export const useCountUp = (target: number, duration: number = 1100): number => {
  const reducedMotion = usePrefersReducedMotion();
  const [current, setCurrent] = useState<number>(() => (reducedMotion ? target : 0));

  useEffect(() => {
    if (reducedMotion) {
      setCurrent(target);
      return;
    }

    let startTimestamp: number | null = null;
    const startValue = 0;
    let animationFrameId: number;

    const step = (timestamp: number) => {
      if (!startTimestamp) startTimestamp = timestamp;
      const elapsed = timestamp - startTimestamp;
      const progress = Math.min(elapsed / duration, 1);
      const easedProgress = easeOutCubic(progress);
      
      setCurrent(startValue + (target - startValue) * easedProgress);

      if (progress < 1) {
        animationFrameId = window.requestAnimationFrame(step);
      } else {
        setCurrent(target);
      }
    };

    animationFrameId = window.requestAnimationFrame(step);

    return () => {
      if (animationFrameId) {
        window.cancelAnimationFrame(animationFrameId);
      }
    };
  }, [target, duration, reducedMotion]);

  return current;
};

import { CurrencyCode, CURRENCIES, DEFAULT_CURRENCY } from '../types/currency';

export const formatCurrency = (
  amount: number,
  includeSign = false,
  currencyCode: CurrencyCode = DEFAULT_CURRENCY
): string => {
  const isNeg = amount < 0;
  const abs = Math.abs(amount);
  const config = CURRENCIES[currencyCode] || CURRENCIES.INR;
  
  const formatted = new Intl.NumberFormat(config.locale, {
    style: 'currency',
    currency: config.code,
    minimumFractionDigits: 2,
    maximumFractionDigits: 2,
  }).format(abs);

  if (includeSign) {
    if (isNeg) return `-${formatted}`;
    if (amount > 0) return `+${formatted}`;
  }
  return isNeg ? `-${formatted}` : formatted;
};

