# TrueTally design system

**Status:** Approved by owner (2026-12-23) for Stage 6 implementation (`S6-01`–`S6-09`), including the Stage 6 motion and UX refinements below and pinned `motion` `15.0.3` (`D-013`, `D-113`).

## Direction

**Statement-to-ledger workbench.** TrueTally turns a bank statement into a balanced, inspectable ledger and useful spending views. The interface should feel like a modern financial work surface, not a financial-services advertisement.

- Keep the fixed application shell and familiar widget affordances from `docs/architecture.md` §8.
- Put the important measure first, with its period and as-of date visible.
- Keep statement rows, review state, and their ledger disposition visually related wherever those records are shown.
- Use an independently chosen, restrained palette. The supplied screens inspire widget hierarchy and craft, not their colors, brands, layouts, copy, sample values, or claims.
- Before Stage 6, build functional screens rather than polishing them for production (D-092).

## Reference review

The supplied light dashboard is useful for the idea of compact financial widgets and a data-bearing dot grid. Do not copy its greeting, sales panel, repeated-card composition, pill-heavy controls, brand, or sample figures. A dot grid is appropriate only when its marks encode meaningful data.

The savings-goals reference suggests a dedicated goal widget and the possibility of an original mascot moment. Do not copy its brand, financial claims, chatbot copy, sample figures, orange profile, or mascot artwork. Any TrueTally mascot must be original, static until the adviser exists, and never the sole severity signal (D-104).

The dark/glass reference is not a color or component reference. It is a static image, so it does not establish animation behavior. Use the Motion library and the interaction rules below (D-013, D-111, D-113).

## Color

Use a light-only theme (D-110). Color strategy is restrained: neutral surfaces, one deep teal interaction accent, and semantic colors only for states. The reference screenshots do not set the palette.

| Token | Value | Use |
|---|---|---|
| `--background` | `#F4F6F5` | Page background |
| `--card` | `#FFFFFF` | Widgets, menus, and dialogs |
| `--surface-raised` | `#EBF0ED` | Selected rows, inputs, and quiet controls |
| `--foreground` | `#1F2925` | Primary text |
| `--secondary-foreground` | `#58645E` | Body text and secondary labels |
| `--muted-foreground` | `#65726C` | Metadata and captions |
| `--border` | `#D8E0DC` | Dividers and control outlines |
| `--primary` | `#176B5B` | Primary action, focus, and current selection |
| `--primary-hover` | `#13594C` | Primary-action hover |
| `--primary-foreground` | `#FFFFFF` | Text on the primary fill |
| `--primary-soft` | `#E7F1ED` | Quiet selected and active surfaces |
| `--positive` | `#2B6B4E` | Positive state |
| `--positive-soft` | `#EAF3ED` | Positive-state surface |
| `--warning` | `#805510` | Attention state |
| `--warning-soft` | `#F6F0E2` | Attention-state surface |
| `--destructive` | `#A43131` | Error or destructive state |
| `--destructive-soft` | `#F7EAEA` | Error-state surface |
| `--info` | `#2D5F8B` | Informational state |
| `--info-soft` | `#EAF1F7` | Informational-state surface |

Use primary, secondary, and muted text roles; do not create extra near-identical text colors. Status text must meet 4.5:1 contrast on its surface. The proposed primary, secondary, muted, and semantic text colors were checked against their listed surfaces and meet 4.5:1. Keep borders quiet; never rely on a border or color alone to communicate state. Do not add a dark theme, hue gradients, glows, or colored shadows.

## Typography and numbers

- Use the already-installed Geist Variable family for interface text. Do not add a font package for this system.
- Use weights 400 and 500 by default; reserve 600 for rare emphasis.
- Use a compact scale: 12px metadata, 14px secondary text, 14–16px body and navigation, 28–36px page titles, and 28–32px key figures.
- Use sentence case. Avoid tracked uppercase labels, italic emphasis, and negative tracking on small text.
- Apply tabular numerals to amounts, balances, counts, and chart labels. Use one consistent number format within a view.
- Format money with the existing Indian grouping and rupee symbol. API money remains a decimal string; never convert it to JavaScript `number` for arithmetic (D-093).
- Keep all financial figures paired with a period and as-of date. Mark partial months, and keep `Unlabelled ₹X (Y%)` visible on spending views (D-059, D-082).

## Spacing and layout

Use a 4px base grid. Components consume named spacing tokens rather than raw one-off values.

| Token | Value |
|---|---:|
| `--space-1` | 4px |
| `--space-2` | 8px |
| `--space-3` | 12px |
| `--space-4` | 16px |
| `--space-5` | 20px |
| `--space-6` | 24px |
| `--space-8` | 32px |
| `--space-10` | 40px |
| `--space-12` | 48px |
| `--space-16` | 64px |

- Keep the architecture's left navigation, top bar, and page area. Use a 256px desktop sidebar, a 56px top bar, and 24px page padding.
- The sidebar contains Dashboard, Import, Review, Ledger, Accounts, Months, and Health. The top bar contains the month picker, last-import status, and last-backup status.
- Cap the main content width at 1440px. At narrow widths, collapse the sidebar into a keyboard-accessible drawer and stack widgets in reading order.
- Use 36px navigation rows with consistent icon boxes and 4px row gaps. Use 16px between related widgets and 32px between page sections.
- Widget padding is 20px. Controls use 8px internal spacing. Table rows are 44px by default and may use a consistent 36px dense variant.
- The dashboard should have one primary chart at roughly two-thirds of the content width, with a narrower list or review queue beside it. Avoid a wall of equal-sized KPI cards or a second chart competing with the primary one.
- On small screens, simplify dense charts and tables; do not scale desktop content down until it is unreadable.

## Shell, widgets, and components

- The unlock screen is the only screen before the owner unlocks the app. It must not reveal financial data.
- Keep navigation quiet and labels task-oriented. Use the existing Lucide icon set at 16px or 18px with a consistent 1.5px stroke; icons inherit their text color.
- Use 8px radii for controls, 12px for widgets, and 16px for dialogs or larger panels. Maintain nested-radius spacing; not every element is a pill.
- A widget has a clear title, the period or scope it describes, its content, and any relevant status. Vary widget size by importance, not decoration.
- Use a small visible source reference when statement rows and ledger entries are related. Keep the relationship understandable without color alone; do not add a new financial operation just to support a visual flourish.
- Tables align dates, descriptions, statuses, and amounts consistently. Right-align amounts and preserve their exact formatted values.
- Buttons, inputs, tabs, and selected states use the color and radius tokens. Provide visible keyboard focus and hover/pressed states that do not shift layout.
- Design loading, empty, error, and partial-data states explicitly. Do not use shimmer, pulsing, or an endless animation as a substitute for status text.
- Use synthetic data for development examples and label it as such. Never present invented financial claims, balances, account names, or transaction data as real.

## Charts

Use modular `@visx` packages as low-level React/SVG primitives and build TrueTally-owned chart components. Add only the modules a chart needs, with exact package pins when implementation adds them; DS-01 adds no dependency (D-114).

The choice follows the current visx README: v4 is the stable line, supports React 18 and 19, and is intentionally low-level and modular. That allows the app to own its widget grammar and use Motion separately. Recharts is a credible MIT-licensed declarative React/SVG alternative, but its higher-level chart composition is less suited to this custom component system. Sources: [visx README](https://github.com/airbnb/visx) and [Recharts README](https://github.com/recharts/recharts), reviewed 2026-12-08.

- Choose chart form by the question: trend for change over time, bars for category comparison, and a short labeled list or a single stacked bar for shares.
- Use one accent to lead a chart; comparison series use neutral steps unless series color has a clear meaning. No rainbow series, decorative sparklines, or chart marks without a data meaning.
- Use a dot-matrix treatment only when each dot represents a defined observation or quantity. It is not a background texture.
- Keep exact money values outside chart-library arithmetic. Use exact fixed-point/domain arithmetic to derive bounded, dimensionless plot coordinates; format tooltips, axes, and totals from exact money strings. Never sum, compare, round, or label financial amounts using JavaScript `number`.
- Give each chart a textual title and summary, an accessible name, and a keyboard-usable way to inspect key values. Provide a compact table or list alternative; color and hover must not be the only way to understand a series.
- Keep chart grid lines and axis labels quiet and readable. Avoid truncated currency values that could be mistaken for exact balances.

## Motion

Use Motion only (`D-013`, pinned `motion` `15.0.3`). Motion should acknowledge an action or explain a state change, not decorate the screen (`D-113`).

- On app or page load, reveal the main content once with a short opacity-and-vertical-offset transition or a `clip-path` mask wipe (`<= 240ms`). Stagger only a small number of primary widgets; keep the total entrance brief.
- For widget subactions, animate selection, filter, and disclosure feedback with short color, opacity, or transform changes. Do not animate layout dimensions or move neighboring amounts.
- **One-shot confirm pulse:** Save, confirm, and copy actions may trigger a single brief confirmation pulse (subtle scale `1 -> 1.03 -> 1` and soft surface shift, `<= 160ms`). Never use looping `animate-pulse` or `animate-ping`.
- **Same-element expansion:** Disclosures, dialogs, and drawers expand/reveal from their anchor so the user's eye never loses the clicked element, without shifting neighboring currency figures.
- **Blur-crossfade icons:** State-changing icons (e.g., Copy -> Check, Lock <-> Unlock) may crossfade with a subtle `2px` blur morph over `140ms`.
- **Edge rubberbanding:** Gentle elastic resistance applies only at scroll or drawer boundaries, never as bouncy springs on buttons or cards.
- **Staged focus:** Active dialogs, drawers, inline editors, and inspected chart bars softly dim surrounding chrome/rows (`--backdrop` or quieted opacity) so the focal element stays loud and clear.
- **Fitts' law, Hick's law, and Doherty threshold:** Keep frequent targets generous with minimal or zero animation on rapid repeated actions (e.g., bulk line labelling); reduce visible choice overload via grouped nav and quiet secondary menus; give instant tactile press/selection feedback with no blank loading flashes during refetches.
- Use one easing curve, `cubic-bezier(0.22, 1, 0.36, 1)`: `120–160ms` for action feedback and confirmation pulses, `160–200ms` for menus, icon morphs, and disclosures, and at most `240ms` for the initial content or mask reveal. Keep any stagger at or below `40ms`.
- Respect `prefers-reduced-motion`: wrap the app in `<MotionConfig reducedMotion="user">`, remove nonessential entrance, blur, mask, and transform effects, and make state changes immediate. Never use looping motion, pulse, parallax, or a glowing status.

## Implementation boundary

`docs/design-system.md` is the source for `web/src/styles/tokens.css`; frontend components consume those tokens rather than raw colors or spacing values. OpenAPI remains the source of API types (D-093). This document specifies the visual system and does not authorize polishing screens before Stage 6 or changing product behavior.