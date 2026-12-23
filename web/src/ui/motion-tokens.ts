/**
 * Shared Motion timing constants aligned with docs/design-system.md (D-013, D-113).
 * Keep one easing curve and brief, non-bouncy durations across the entire app.
 */
export const TT_EASE = [0.22, 1, 0.36, 1] as const;

export const TT_DURATION_ACTION_S = 0.14;
export const TT_DURATION_DISCLOSURE_S = 0.18;
export const TT_DURATION_REVEAL_S = 0.24;
export const TT_MAX_STAGGER_S = 0.04;
