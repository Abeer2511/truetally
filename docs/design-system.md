# TrueTally design system

**Status:** Approved by owner (2026-12-23) for Stage 6; visual direction replaced by **"The Mint"** (`D-116`, 2026-12-24). Motion rules (`D-013`, `D-113`) are unchanged.

## Direction

**Statement-to-ledger workbench.** TrueTally turns a bank statement into a balanced, inspectable ledger and useful spending views. The interface should feel like a modern financial work surface, not a financial-services advertisement.

- Keep the fixed application shell and familiar widget affordances from `docs/architecture.md` §8.
- Put the important measure first, with its period and as-of date visible.
- Keep statement rows, review state, and their ledger disposition visually related wherever those records are shown.
- Use an independently chosen, restrained palette. The supplied screens inspire widget hierarchy and craft, not their colors, brands, layouts, copy, sample values, or claims.
- Before Stage 6, build functional screens rather than polishing them for production (D-092).

## Reference review

The owner liked the dark "Portfolio value" card on the Investments page. "The Mint" (`D-116`) turns that card into a system borrowed from banknote printing and bank ledgers: paper for normal work, one dark engraved note ("vault") per page for the key figure. Do not copy reference brands, sample figures or claims. A dot or note grid is used only where each mark means a quantity (1 note = 2% of income).

## Color

Light only (`D-110`). Paper surfaces, ink text, note-green accent. Values live in `web/src/styles/tokens.css`.

| Token | Value | Use |
|---|---|---|
| `--background` | `#E9EEEA` | Pale sage desk behind the paper |
| `--card` | `#FFFFFF` | Paper cards, tables, dialogs |
| `--surface-raised` | `#F2F5F2` | Hover rows, secondary controls |
| `--surface-sunken` | `#E1E8E3` | Tracks, static loading bars |
| `--sidebar` | `#F6F8F6` | Sidebar paper |
| `--foreground` | `#0E1A16` | Primary ink |
| `--secondary-foreground` | `#3A4A43` | Body text, labels |
| `--muted-foreground` | `#5A6B64` | Captions, metadata |
| `--border` | `#C9D4CE` | Card and control outlines |
| `--border-strong` | `#7E918A` | Input outlines (`--input`) |
| `--rule` | `#DFE6E1` | Printed row and cell rules |
| `--primary` | `#0B6B4F` | Note green: primary action, active nav, Need |
| `--primary-soft` | `#DCEFE5` | Selected rows and quiet active surfaces |
| `--vault` | `#0B1F19` | The one dark engraved panel per page |
| `--vault-raised` | `#143128` | Chips and controls on a vault |
| `--vault-border` | `#23463A` | Hairlines on a vault |
| `--vault-foreground` | `#EEF5F1` | Figures and headings on a vault |
| `--vault-muted` | `#9FB8AD` | Captions on a vault |
| `--vault-accent` | `#5EE6A8` | Mint: rosette, highlight series, active dot |
| `--vault-foil` | `#E2C275` | Gold foil: band and serial only, never meaning |
| `--vault-deficit` | `#FFA38F` | Negative figures on a vault |
| `--chart-need` | `#0B6B4F` | Need |
| `--chart-want` | `#5E9E82` | Want |
| `--chart-savings` | `#B08A2E` | Savings |
| `--chart-unclassified` | `#A3B0AA` | Unlabelled |
| `--positive` | `#137A4B` | Gains, success |
| `--warning` | `#8F5A00` | Attention, Unlabelled state |
| `--destructive` | `#B3261E` | Loss, negative net worth, errors |
| `--info` | `#1F5FA8` | Information |

Rules:

- One vault per page at most. Never put `vault-*` colours on paper, or paper text colours on a vault.
- The guilloche rosette appears only on a vault and in the sidebar brand mark.
- Red means something is actually wrong. Liabilities are shown in ink with a red dot, not in red text.
- No dark theme, glass, blur, glow, neon or purple. Shadows are soft and neutral (`--shadow-paper`, `--shadow-lifted`, `--shadow-vault`).
- Status text meets 4.5:1 contrast on its surface. Never rely on colour alone.

## Typography and numbers

- Use the already-installed Geist Variable family for interface text. Do not add a font package for this system.
- Use weights 400 and 500 by default; reserve 600 for rare emphasis.
- Use a compact scale: 12px metadata, 14px secondary text, 14–16px body and navigation, 24px page titles, 28px figures, 40px hero figures, and 56px for the one vault figure (`--text-banknote`).
- Big money figures use `MoneyFigure`: tabular digits, slight negative tracking, a small raised ₹, quieter paise and a true minus sign. Use it only for headline figures, not table cells.
- Use sentence case. Avoid italic emphasis and negative tracking on small text. Tracked uppercase is allowed only for the vault serial and the "closed" stamp.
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

- Keep the architecture's left navigation, top bar, and page area. Use a 240px sticky desktop sidebar, a 56px top bar, and 24px page padding. The app is used on one laptop; design for about 1366 × 768 first.
- The sidebar contains Dashboard, Import, Review, Ledger, Accounts, Months, and Health. The top bar contains the month picker, last-import status, and last-backup status.
- Cap the main content width at 1360px. At narrow widths, collapse the sidebar into a keyboard-accessible drawer and stack widgets in reading order.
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
- The vault (`VaultCard`, or `tt-vault` + `VaultEngraving`) holds one page's key figure: Unlock, Dashboard (net cashflow), Net worth, and the Investments "Portfolio value" chart. Everything else is paper (`tt-paper`).
- Tables and strips separate rows and cells with thin printed rules (`border-rule`, `divide-rule`) rather than boxes.
- A closed month shows a rotated "closed" ink stamp (`tt-stamp`) that lands once (scale 1.6 → 1, 240ms, none with reduced motion).

## Charts

Use modular `@visx` packages as low-level React/SVG primitives and build TrueTally-owned chart components. Add only the modules a chart needs, with exact package pins when implementation adds them; DS-01 adds no dependency (D-114).

The choice follows the current visx README: v4 is the stable line, supports React 18 and 19, and is intentionally low-level and modular. That allows the app to own its widget grammar and use Motion separately. Recharts is a credible MIT-licensed declarative React/SVG alternative, but its higher-level chart composition is less suited to this custom component system. Sources: [visx README](https://github.com/airbnb/visx) and [Recharts README](https://github.com/recharts/recharts), reviewed 2026-12-08.

- Choose chart form by the question: trend or portfolio trajectory for change over time (`AreaClosed` / `LinePath` with vertical inspection crosshair and value callout), bars for category comparison, and segmented arc/donut rings (`Pie` / `Arc` with centered total and dot legend) or stacked bars for shares.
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