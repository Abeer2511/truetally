# TrueTally UI revamp guide: "The Mint"

This is a step-by-step implementation script for a coding agent. It changes **only the look** of the web app in `web/`. It does not change the API, the database, money maths, routes, copy that tests check, or behaviour.

Read section 0 fully before you touch any file. Then do the phases **in order**. Copy code **exactly**. Do not improve, simplify, or "clean up" anything this guide does not ask for.

---

## 0. How to use this guide

### 0.1 Approval gate (do this first)

This revamp replaces the frosted-glass direction in decision **D-111** and the visual rules in `docs/design-system.md`. `AGENTS.md` says `docs/decisions.md` wins over everything else.

1. Open `docs/decisions.md` and search for `D-116`.
2. If a row `D-116` exists and says the owner approved "The Mint" visual direction, continue.
3. If it does not exist: **the owner already approved this on 2026-12-24** ("Replace D-111 (frosted glass) with D-116 (The Mint)": approve). Do not ask again. Do Phase 12 step 12.1 first (it adds D-116 and marks D-111 superseded; use 2026-12-24 as DATE in that step), then come back to Phase 1.

### 0.2 Rules for following this guide

- Every edit is a **find-and-replace**. The guide shows a `FIND` block and a `REPLACE` block. The `FIND` text must match the file **exactly once**.
- If a `FIND` block does not match, or matches more than once: **stop and report** the file name and the step number. Do not guess. Do not edit a nearby block instead.
- "Full file" means delete everything in the file and paste the given content.
- "New file" means create the file with exactly the given content.
- After every phase, run the checks in 0.4. Fix only errors your edits caused.
- Unused imports are **errors** in this project (`noUnusedLocals`). When typecheck says `'X' is declared but its value is never read`, delete exactly that name from that import line. If the import line becomes empty, delete the whole line. Do not delete anything else.
- Do not commit, push, or create branches. The owner commits.

### 0.3 Data wall (from AGENTS.md; never break these)

- Never open anything under `C:\TrueTally\`, the backup drive, or `Downloads`.
- Never call port 7410. Development uses API port **5080** and Vite port **5173**.
- Never run `scripts/deploy.ps1` or `scripts/restore-test.ps1`.
- Never ask the owner for real statement data.

### 0.4 Commands

Run these from the repository root `C:\Users\aroy208\Codebase\truetally`.

| Purpose | Command |
|---|---|
| Typecheck | `npm --prefix web run typecheck` |
| Unit tests | `npm --prefix web test` |
| Production build | `npm --prefix web run build` |
| Dev server | `npm --prefix web run dev` (port 5173) |

If `npm` itself fails to start on this machine (it has before), use the same command through Node directly:

```powershell
node "C:\Program Files\nodejs\node_modules\npm\bin\npm-cli.js" --prefix web run typecheck
node "C:\Program Files\nodejs\node_modules\npm\bin\npm-cli.js" --prefix web test
node "C:\Program Files\nodejs\node_modules\npm\bin\npm-cli.js" --prefix web run build
```

**After every phase:** run typecheck, then tests. Both must pass before the next phase.

### 0.5 Tailwind vocabulary (the only classes that exist)

`web/src/styles/index.css` locks Tailwind to the design tokens. A class that is not in this list **does nothing** (no error, just no style). Do not invent classes.

**Colours** (use as `bg-*`, `text-*`, `border-*`, `divide-*`, `ring-*`, `fill-*`, `stroke-*`; an opacity suffix like `/30` is allowed):

`transparent`, `current`, `background`, `card`, `card-foreground`, `surface-raised`, `surface-sunken`, `input-bg`, `sidebar`, `foreground`, `secondary-foreground`, `muted-foreground`, `border`, `border-strong`, `rule`, `primary`, `primary-hover`, `primary-foreground`, `primary-soft`, `positive`, `positive-soft`, `warning`, `warning-soft`, `destructive`, `destructive-soft`, `info`, `info-soft`, `backdrop`, `secondary`, `muted`, `accent`, `accent-foreground`, `popover`, `popover-foreground`, `input`, `ring`, `vault`, `vault-raised`, `vault-border`, `vault-foreground`, `vault-muted`, `vault-accent`, `vault-foil`, `vault-deficit`, `chart-need`, `chart-want`, `chart-savings`, `chart-unclassified`, and the legacy `ink-card`, `ink-card-raised`, `ink-card-border`, `ink-card-foreground`, `ink-card-muted`, `ink-accent`.

(The `vault`, `surface-sunken`, `border-strong`, `rule`, `sidebar`, and `chart-*` colours are added in Phase 1.)

There is **no** `white`, `black`, `gray-*`, `green-*`, `slate-*`, `emerald-*` or any other Tailwind palette colour.

**Spacing** (for `p-*`, `m-*`, `gap-*`, `w-*`, `h-*`, `size-*`, `top-*`, `inset-*`, and so on):

`0`, `1` (4px), `2` (8px), `3` (12px), `4` (16px), `5` (20px), `6` (24px), `8` (32px), `10` (40px), `12` (48px), `16` (64px), `28`, `32`, `36`, `44`, `48`, `64`, plus named sizes `sidebar`, `filter-rail`, `topbar`, `nav-row`, `table-row`, `table-row-dense`, `lines-table`, `review-panel`, `icon-sm`, `icon-md`, `icon-box`, `mascot-sm`, `mascot-md`, `mascot-lg`, `scroll-sm`, `scroll-md`, `bar-track`.

There is **no** `7`, `9`, `11`, `0.5`, `1.5`, `px`. Fractions like `w-1/3`, `w-2/3`, `w-full`, `h-screen`, `min-h-screen` work.

**Max widths:** `max-w-page`, `max-w-unlock`, `max-w-unlock-split`, `max-w-dialog`, `max-w-drawer`, `max-w-44`, `max-w-64`, `max-w-full`.

**Text sizes:** `text-xs` (12), `text-sm` (14), `text-base` (16), `text-title` (24 after Phase 1), `text-figure` (28), `text-hero` (40 after Phase 1), `text-banknote` (56, added in Phase 1).

**Font weights:** `font-normal`, `font-medium`, `font-semibold`. There is no `font-bold`.

**Radius:** `rounded-none`, `rounded-xs` (3, added in Phase 1), `rounded-sm` (6), `rounded-md` (8), `rounded-lg` (12), `rounded-xl` (16), `rounded-full`.

**Shadows and animations:** Tailwind `shadow-*` and `animate-*` classes do nothing here. Shadows come only from the `tt-*` CSS classes in this guide.

**Forbidden in `className`:** arbitrary values in square brackets (`w-[300px]`, `bg-[#fff]`, `text-[13px]`), raw hex colours, raw pixel values, inline `style={{ color: ... }}` for colours.

### 0.6 Test-safety rules

The tests in `web/src/**/*.test.tsx` look for exact text, roles, and some class names. Breaking them is not allowed.

1. **Never change visible text** unless this guide's step shows the new text. Headings, button labels, captions, and empty-state messages stay word-for-word.
2. **Never remove** `role`, `aria-label`, `aria-expanded`, `aria-pressed`, `aria-selected`, `htmlFor`, `id`, `data-slot`, or `data-testid` attributes.
3. These class names are checked by tests. Keep them where they are: `tt-focus-dim`, `tt-confirm-pulse`, `bg-primary-soft` (selected table row), `h-table-row-dense`, `text-right tabular-nums` (numeric cells), `lg:grid-cols-4` and `overflow-auto` on the Health page.
4. Before you change any text, search the tests for it:

   ```powershell
   Get-ChildItem web\src -Recurse -Filter *.test.tsx | Select-String -SimpleMatch "the text"
   ```

   If it appears in a test, do not change it.
5. Never write the same visible text twice on a screen (for example a value shown both in a heading and a hidden copy). The `MoneyFigure` component in Phase 2 handles screen readers correctly; use it as written.

### 0.7 Forbidden list

- No new npm packages. No new fonts (Geist is the only font).
- No dark mode. Light theme only (D-110).
- No gradients on text, no glow, no `backdrop-filter` blur, no glassmorphism.
- No looping animation, pulsing, shimmer, or skeleton shimmer (D-113). Use only the Motion library and the existing `tt-*` motion classes.
- No JavaScript number maths on money. Money stays a decimal string. Format it only with `formatInr` or `formatMoney` from `@/lib/money`, or with a formatting helper the page file already has (for example `formatSignedInr` in `PortfolioCharts.tsx`, `formatGain` in `NetWorthPage.tsx`).
- No raster images. All art in this guide is SVG drawn in code.
- No emoji, no exclamation marks in UI copy.
- Do not move, hide, or reorder controls (buttons, inputs, filters, tabs, links).
- Do not touch `web/src/api/`, `web/src/lib/`, routing, or any `*.test.tsx` file.
- Do not touch the mascot images.

---

## 1. The direction: "The Mint"

TrueTally is a ledger for one person's money, used on one laptop. The new look borrows from the craft of printing money and bank ledgers, not from app-store finance templates.

Think of three physical objects:

1. **Ledger paper.** Every normal page is calm, flat, warm-white paper on a pale sage desk. Cards are white sheets with a hairline border and a very soft shadow. No frosted glass, no blur, no coloured washes. Table rows are separated by thin printed rules.
2. **The banknote (the "vault").** Each important page gets **one** dark green, engraved panel: deep note-green, a fine mint guilloche rosette (the swirling line pattern printed on real banknotes) in the corner, a gold-foil wave band along the bottom edge, and a tiny serial number. The headline figure sits on it, very large. This is the flair the owner liked in the Investments "Portfolio value" card, made into a system.
3. **Printed figures.** Money is set like a banknote denomination: big tabular digits, the ₹ sign small and raised, the paise small and quieter. Negative values use a true minus sign (−).

Small touches that complete it:

- The Dashboard allocation grid becomes **50 small banknotes** (each one is 2% of income) instead of dots.
- A closed month gets a rotated **ink stamp** ("CLOSED") instead of a pill badge.
- The sidebar brand mark becomes a tiny guilloche rosette on a note-green tile. The active navigation item is a dark note-green pill with a mint dot.

### 1.1 Do

- One vault per page, at most. It holds that page's single most important number.
- Paper (`tt-paper`) for everything else.
- Hairline rules (`border-rule`, `divide-rule`) between rows and cells.
- Big, quiet numbers. Small, quiet labels.
- Green family for money. Gold foil only on the vault (the band and the serial).

### 1.2 Do not

- Do not put two vaults on one page.
- Do not make every card dark. Dark is rare, which is what makes it special.
- Do not add icons inside coloured squares beside every number (that is the old template look).
- Do not use the rosette as decoration on paper cards. It belongs only on the vault and the brand mark.
- Do not use `vault-*` colours on paper surfaces, or paper text colours (`text-foreground`, `text-muted-foreground`) on a vault.

### 1.3 Where things end up

| Screen | Vault | Other changes |
|---|---|---|
| Unlock | Left pane is a vault with the rosette and band | Input border darker |
| App shell | none | Note-green brand mark, note-green active pill, sticky sidebar |
| Dashboard | "Cashflow position" hero with the net cashflow figure and the banknote allocation grid | The four metric cards become one "tally strip" |
| Net worth | Net worth figure | Assets, liabilities and gain become a ruled "slip" |
| Investments | The existing "Portfolio value" dark chart card becomes a vault | none |
| Months | none | Closed month shows an ink stamp |
| Every other page | none | Paper surfaces, darker input borders, ruled tables, new colours (all automatic from Phases 1 and 3) |

---

## 2. Phase 1: tokens and global CSS

### Step 1.1: replace `web/src/styles/tokens.css` (full file)

```css
/*
* TrueTally design tokens: "The Mint" (D-116).
* Source of truth: docs/design-system.md (D-110, D-112, D-116).
* Ledger-paper surfaces, one dark engraved "vault" note per page, banknote money figures.
* Legacy names (glass-*, ink-*) stay as aliases so older classes keep working.
*/
:root {
  color-scheme: light;

  /* Paper surfaces */
  --background: #E9EEEA;
  --card: #FFFFFF;
  --surface-raised: #F2F5F2;
  --surface-sunken: #E1E8E3;
  --input-bg: #F7F9F7;
  --sidebar: #F6F8F6;

  /* Ink on paper */
  --foreground: #0E1A16;
  --secondary-foreground: #3A4A43;
  --muted-foreground: #5A6B64;

  /* Rules and borders */
  --border: #C9D4CE;
  --border-strong: #7E918A;
  --rule: #DFE6E1;

  /* Vault: the dark engraved note (one per page) */
  --vault: #0B1F19;
  --vault-raised: #143128;
  --vault-border: #23463A;
  --vault-foreground: #EEF5F1;
  --vault-muted: #9FB8AD;
  --vault-accent: #5EE6A8;
  --vault-foil: #E2C275;
  --vault-deficit: #FFA38F;
  --vault-chart-need: #5EE6A8;
  --vault-chart-want: #2E8B68;
  --vault-chart-savings: #E2C275;
  --vault-chart-unclassified: #8FA89D;
  --vault-chart-empty: var(--vault-raised);
  --vault-chart-empty-ring: #3D5249;

  /* Vault engraving (guilloche rosette and foil band) */
  --engrave-rosette-opacity: 0.22;
  --engrave-band-opacity: 0.14;
  --rosette-size: 360px;
  --rosette-offset: -96px;
  --band-height: 56px;

  /* Shadows */
  --shadow-paper: 0 1px 2px rgb(14 26 22 / 0.05);
  --shadow-lifted: 0 1px 2px rgb(14 26 22 / 0.05), 0 8px 24px rgb(14 26 22 / 0.08);
  --shadow-vault: 0 1px 2px rgb(11 31 25 / 0.2), 0 12px 32px rgb(11 31 25 / 0.18), inset 0 1px 0 rgb(255 255 255 / 0.06);

  /* Legacy aliases: do not use these names in new code */
  --background-wash-a: transparent;
  --background-wash-b: transparent;
  --glass-card: var(--card);
  --glass-card-strong: var(--card);
  --glass-sidebar: var(--sidebar);
  --glass-topbar: var(--background);
  --glass-highlight: transparent;
  --ink-card: var(--vault);
  --ink-card-raised: var(--vault-raised);
  --ink-card-border: var(--vault-border);
  --ink-card-foreground: var(--vault-foreground);
  --ink-card-muted: var(--vault-muted);
  --ink-accent: var(--vault-accent);
  --shadow-glass: var(--shadow-lifted);
  --shadow-glass-sm: var(--shadow-paper);
  --shadow-ink-card: var(--shadow-vault);

  /* Primary accent: note green */
  --primary: #0B6B4F;
  --primary-hover: #08553F;
  --primary-foreground: #FFFFFF;
  --primary-soft: #DCEFE5;

  /* Chart series on paper */
  --chart-need: #0B6B4F;
  --chart-want: #5E9E82;
  --chart-savings: #B08A2E;
  --chart-unclassified: #A3B0AA;
  --chart-empty: #DCE4DF;
  --chart-empty-ring: #9AABA4;
  --chart-grid: #E3E9E5;

  /* Semantic states */
  --positive: #137A4B;
  --positive-soft: #E2F3E9;
  --warning: #8F5A00;
  --warning-soft: #FBF0D9;
  --destructive: #B3261E;
  --destructive-soft: #FBE9E7;
  --info: #1F5FA8;
  --info-soft: #E5EEF9;

  /* Overlay backdrop for modal/drawer */
  --backdrop: rgb(11 31 25 / 0.40);

  /* Spacing scale (4px base grid) */
  --space-1: 4px;
  --space-2: 8px;
  --space-3: 12px;
  --space-4: 16px;
  --space-5: 20px;
  --space-6: 24px;
  --space-8: 32px;
  --space-10: 40px;
  --space-12: 48px;
  --space-16: 64px;

  /* Layout & component dimensions (docs/design-system.md) */
  --sidebar-width: 240px;
  --filter-rail-width: 264px;
  --topbar-height: 56px;
  --content-max-width: 1360px;
  --unlock-panel-width: 400px;
  --unlock-split-width: 780px;
  --nav-row-height: 36px;
  --table-row-height: 44px;
  --table-row-dense-height: 36px;
  --lines-table-height: 520px;
  --review-panel-min-height: 560px;
  --icon-sm: 16px;
  --icon-md: 18px;
  --icon-box: 20px;

  /* Typography */
  --font-sans: 'Geist Variable', sans-serif;
  --text-meta: 12px;
  --text-secondary: 14px;
  --text-body: 16px;
  --text-title: 24px;
  --text-hero: 40px;
  --text-figure: 28px;
  --text-banknote: 56px;
  --font-weight-regular: 400;
  --font-weight-medium: 500;
  --font-weight-semibold: 600;

  /* Banknote money figures */
  --money-tracking: -0.03em;
  --money-currency-scale: 0.5em;
  --money-currency-raise: 0.7em;
  --money-paise-scale: 0.42em;
  --money-minor-opacity: 0.62;

  /* Radii */
  --radius-note: 3px;
  --radius-sm: 6px;
  --radius-control: 8px;
  --radius-widget: 12px;
  --radius-panel: 16px;

  /* Motion */
  --ease-standard: cubic-bezier(0.22, 1, 0.36, 1);
  --duration-action: 140ms;
  --duration-pulse: 160ms;
  --duration-disclosure: 180ms;
  --duration-reveal: 240ms;
  --scale-press: 0.98;
  --scale-confirm: 1.03;
  --blur-icon-crossfade: 2px;
  --surface-dim-opacity: 0.42;
  --dialog-max-width: 560px;
  --drawer-width: 460px;
  --mascot-size-sm: 72px;
  --mascot-size-md: 112px;
  --mascot-size-lg: 176px;
  --scroll-panel-sm: 224px;
  --scroll-panel-md: 288px;
  --chart-height-primary: 300px;
  --bar-track-height: 8px;
  --dot-grid-size: 16px;
}
```

### Step 1.2: edit `web/src/styles/index.css`

Make these five edits.

**Edit 1.2a: header comment.**

FIND:

```css
/*
* Tailwind v4 theme locked strictly to tokens.css (D-110, D-111, D-112).
* Light frosted-glass surfaces over a cool slate-sage backdrop with strict 4px grid spacing.
*/
```

REPLACE:

```css
/*
* Tailwind v4 theme locked strictly to tokens.css (D-110, D-112, D-116).
* "The Mint": ledger-paper surfaces, one engraved vault note per page, strict 4px grid spacing.
*/
```

**Edit 1.2b: new theme colours and the darker input border.**

FIND:

```css
  --color-ink-accent: var(--ink-accent);
```

REPLACE:

```css
  --color-ink-accent: var(--ink-accent);
  --color-surface-sunken: var(--surface-sunken);
  --color-border-strong: var(--border-strong);
  --color-rule: var(--rule);
  --color-sidebar: var(--sidebar);
  --color-vault: var(--vault);
  --color-vault-raised: var(--vault-raised);
  --color-vault-border: var(--vault-border);
  --color-vault-foreground: var(--vault-foreground);
  --color-vault-muted: var(--vault-muted);
  --color-vault-accent: var(--vault-accent);
  --color-vault-foil: var(--vault-foil);
  --color-vault-deficit: var(--vault-deficit);
  --color-chart-need: var(--chart-need);
  --color-chart-want: var(--chart-want);
  --color-chart-savings: var(--chart-savings);
  --color-chart-unclassified: var(--chart-unclassified);
```

FIND:

```css
  --color-input: var(--border);
```

REPLACE:

```css
  --color-input: var(--border-strong);
```

**Edit 1.2c: banknote text size and the note radius.**

FIND:

```css
  --text-figure: var(--text-figure);
  --text-figure--line-height: 1.15;
```

REPLACE:

```css
  --text-figure: var(--text-figure);
  --text-figure--line-height: 1.15;
  --text-banknote: var(--text-banknote);
  --text-banknote--line-height: 1;
  --text-banknote--letter-spacing: var(--money-tracking);
```

FIND:

```css
  --radius-none: 0px;
```

REPLACE:

```css
  --radius-none: 0px;
  --radius-xs: var(--radius-note);
```

**Edit 1.2d: remove the coloured background washes.**

FIND:

```css
    background-color: var(--background);
    background-image:
      radial-gradient(circle at 12% 10%, var(--background-wash-a), transparent 46%),
      radial-gradient(circle at 88% 82%, var(--background-wash-b), transparent 48%);
    background-attachment: fixed;
    color: var(--foreground);
```

REPLACE:

```css
    background-color: var(--background);
    color: var(--foreground);
```

**Edit 1.2e: replace the glass and ink classes with paper, vault, money, skeleton and stamp classes.**

FIND (this whole block, from `.tt-glass-card {` to the closing `}` of `.tt-ink-card`):

```css
.tt-glass-card {
  background-color: var(--glass-card);
  backdrop-filter: blur(14px) saturate(1.15);
  box-shadow: var(--shadow-glass);
}

.tt-glass-panel {
  background-color: var(--glass-sidebar);
  backdrop-filter: blur(18px) saturate(1.2);
}

.tt-glass-bar {
  background-color: var(--glass-topbar);
  backdrop-filter: blur(16px) saturate(1.18);
  box-shadow: var(--shadow-glass-sm);
}

.tt-glass-strong {
  background-color: var(--glass-card-strong);
  backdrop-filter: blur(20px) saturate(1.2);
  box-shadow: var(--shadow-glass);
}

.tt-ink-card {
  background-color: var(--ink-card);
  color: var(--ink-card-foreground);
  box-shadow: var(--shadow-ink-card);
}
```

REPLACE:

```css
/*
* Surfaces live in the components layer so Tailwind utilities (bg-*, rounded-*, border-*)
* can still override them. The tt-glass-* and tt-ink-card names are legacy aliases.
*/
@layer components {
  .tt-paper,
  .tt-glass-card {
    background-color: var(--card);
    box-shadow: var(--shadow-paper);
  }

  .tt-popover,
  .tt-glass-strong {
    background-color: var(--card);
    box-shadow: var(--shadow-lifted);
  }

  .tt-sidebar-surface,
  .tt-glass-panel {
    background-color: var(--sidebar);
  }

  .tt-topbar-surface,
  .tt-glass-bar {
    background-color: var(--background);
  }

  /* The vault: dark engraved note. Radius and border come from utilities on the element. */
  .tt-vault,
  .tt-ink-card {
    position: relative;
    isolation: isolate;
    background-color: var(--vault);
    color: var(--vault-foreground);
    box-shadow: var(--shadow-vault);
  }

  /* Sits behind the vault's content (z-index -1 inside the isolated vault). */
  .tt-vault-engraving {
    position: absolute;
    inset: 0;
    z-index: -1;
    overflow: hidden;
    border-radius: inherit;
    pointer-events: none;
    color: var(--vault-accent);
  }

  .tt-vault-rosette {
    position: absolute;
    top: var(--rosette-offset);
    right: var(--rosette-offset);
    width: var(--rosette-size);
    height: var(--rosette-size);
    opacity: var(--engrave-rosette-opacity);
  }

  .tt-vault-band {
    position: absolute;
    left: 0;
    bottom: 0;
    width: 100%;
    height: var(--band-height);
    color: var(--vault-foil);
    opacity: var(--engrave-band-opacity);
  }

  .tt-vault-serial {
    position: absolute;
    right: var(--space-6);
    bottom: var(--space-3);
    margin: 0;
    font-size: var(--text-meta);
    letter-spacing: 0.14em;
    font-variant-numeric: tabular-nums;
    color: var(--vault-foil);
    opacity: 0.8;
    pointer-events: none;
  }

  /* Banknote money figure: small raised ₹, quieter paise. */
  .tt-money {
    --tt-money-currency-scale: var(--money-currency-scale);
    --tt-money-currency-raise: var(--money-currency-raise);
    --tt-money-paise-scale: var(--money-paise-scale);
    font-variant-numeric: tabular-nums;
    letter-spacing: var(--money-tracking);
    white-space: nowrap;
  }

  .tt-money[data-size="figure"] {
    --tt-money-currency-scale: 0.64em;
    --tt-money-currency-raise: 0.4em;
    --tt-money-paise-scale: 0.6em;
  }

  .tt-money-sign {
    margin-right: 0.04em;
  }

  .tt-money-currency {
    font-size: var(--tt-money-currency-scale);
    font-weight: var(--font-weight-regular);
    vertical-align: var(--tt-money-currency-raise);
    margin-right: 0.08em;
  }

  .tt-money-paise {
    font-size: var(--tt-money-paise-scale);
    opacity: var(--money-minor-opacity);
  }

  /* Static loading placeholder (no shimmer, D-113). */
  .tt-skeleton-bar {
    display: block;
    height: var(--space-2);
    border-radius: var(--radius-sm);
    background-color: var(--surface-sunken);
  }

  /* Rubber ink stamp for finished states such as a closed month. */
  .tt-stamp {
    display: inline-flex;
    align-items: center;
    padding: var(--space-1) var(--space-2);
    border: 2px solid currentColor;
    border-radius: var(--radius-note);
    color: var(--primary);
    font-size: var(--text-meta);
    font-weight: var(--font-weight-semibold);
    letter-spacing: 0.12em;
    text-transform: uppercase;
    transform: rotate(-3deg);
  }
}
```

Leave everything else in `index.css` as it is (keyframes, `tt-reveal`, `tt-card-lift`, `tt-press`, `tt-transition-*`, `tt-focus-dim`, `tt-rubberband-scroll`, `tt-drafting-grid`, `tt-range-input`, the reduced-motion block).

### Step 1.3: rename the glass classes in every component

Run this PowerShell from the repository root. It only swaps class names inside `web/src` source files.

```powershell
$map = [ordered]@{
  'tt-glass-card'   = 'tt-paper'
  'tt-glass-strong' = 'tt-popover'
  'tt-glass-panel'  = 'tt-sidebar-surface'
  'tt-glass-bar'    = 'tt-topbar-surface'
}
$utf8 = New-Object System.Text.UTF8Encoding($false)
Get-ChildItem -Path web\src -Recurse -Include *.tsx, *.ts | ForEach-Object {
  $text = [System.IO.File]::ReadAllText($_.FullName)
  $new = $text
  foreach ($key in $map.Keys) { $new = $new.Replace($key, $map[$key]) }
  if ($new -ne $text) {
    [System.IO.File]::WriteAllText($_.FullName, $new, $utf8)
    $_.FullName
  }
}
```

Then check that no old name is left:

```powershell
Get-ChildItem -Path web\src -Recurse -Include *.tsx, *.ts | Select-String -Pattern 'tt-glass-'
```

This must print nothing.

### Step 1.4: chart grid lines

In each file below, find every `stroke="var(--border)"` that sits **inside a `<GridRows` or `<GridColumns` element**(look at the lines just above it). Change only those to `stroke="var(--chart-grid)"`. Leave any other `stroke="var(--border)"` (axis lines, outlines) alone.

- `web/src/features/dashboard/DashboardChartCard.tsx`
- `web/src/features/months/MonthsPage.tsx`
- `web/src/features/spending/SpendingPage.tsx`
- `web/src/features/investments/HoldingValuationChart.tsx`

### Phase 1 check

Run typecheck and tests. Both must pass. Nothing visible should be broken; pages now look flat and paper-like.

---

## 3. Phase 2: new building blocks

### Step 2.1: new file `web/src/ui/guilloche.tsx`

This draws the banknote line art. The shapes are computed once when the module loads; no randomness, no images.

```tsx
import { cn } from "@/lib/utils";

const TAU = Math.PI * 2;

function polarPath(radiusAt: (angle: number) => number, steps: number): string {
  let d = "";
  for (let i = 0; i <= steps; i += 1) {
    const angle = (i / steps) * TAU;
    const radius = radiusAt(angle);
    const x = (radius * Math.cos(angle)).toFixed(2);
    const y = (radius * Math.sin(angle)).toFixed(2);
    d += `${i === 0 ? "M" : "L"}${x} ${y} `;
  }
  return `${d}Z`;
}

function buildRosette(outerLayers: number, innerLayers: number, steps: number): string[] {
  const paths: string[] = [];
  for (let layer = 0; layer < outerLayers; layer += 1) {
    const phase = (layer / outerLayers) * (TAU / 12);
    paths.push(
      polarPath(
        (t) => 78 + 16 * Math.cos(12 * t + 12 * phase) + 7 * Math.cos(5 * t - 5 * phase),
        steps,
      ),
    );
  }
  for (let layer = 0; layer < innerLayers; layer += 1) {
    const phase = (layer / innerLayers) * (TAU / 8);
    paths.push(polarPath((t) => 40 + 9 * Math.cos(8 * t + 8 * phase), Math.round(steps / 2)));
  }
  return paths;
}

function buildBand(lines: number): string[] {
  const paths: string[] = [];
  for (let line = 0; line < lines; line += 1) {
    let d = "";
    for (let x = 0; x <= 600; x += 2) {
      const envelope = 0.65 + 0.35 * Math.sin((TAU * x) / 300);
      const y = 30 + 16 * envelope * Math.sin((TAU * x) / 96 + (line * Math.PI) / 12);
      d += `${x === 0 ? "M" : "L"}${x} ${y.toFixed(2)} `;
    }
    paths.push(d.trim());
  }
  return paths;
}

const ROSETTE_PATHS = buildRosette(16, 10, 360);
const MARK_PATHS = buildRosette(6, 0, 240);
const BAND_PATHS = buildBand(12);

export type GuillocheVariant = "rosette" | "mark" | "band";

const VARIANTS: Record<
  GuillocheVariant,
  { viewBox: string; paths: string[]; preserveAspectRatio?: string }
> = {
  rosette: { viewBox: "-120 -120 240 240", paths: ROSETTE_PATHS },
  mark: { viewBox: "-104 -104 208 208", paths: MARK_PATHS },
  band: { viewBox: "0 0 600 60", paths: BAND_PATHS, preserveAspectRatio: "none" },
};

interface GuillocheProps {
  variant: GuillocheVariant;
  className?: string;
}

/** Banknote-style guilloche line art. Decorative only; colour comes from `currentColor`. */
export function Guilloche({ variant, className }: GuillocheProps) {
  const spec = VARIANTS[variant];
  return (
    <svg
      viewBox={spec.viewBox}
      preserveAspectRatio={spec.preserveAspectRatio}
      fill="none"
      stroke="currentColor"
      strokeWidth={1}
      aria-hidden="true"
      focusable="false"
      className={cn("pointer-events-none", className)}
    >
      {spec.paths.map((d, index) => (
        <path key={index} d={d} vectorEffect="non-scaling-stroke" />
      ))}
    </svg>
  );
}
```

### Step 2.2: new file `web/src/ui/vault-card.tsx`

```tsx
import type { ReactNode } from "react";
import { cn } from "@/lib/utils";
import { Guilloche } from "./guilloche";

interface VaultEngravingProps {
  showBand?: boolean;
}

/**
* The engraved background of a vault: a mint rosette in the top-right corner and a
* gold wave band along the bottom. Place it as the first child of any `tt-vault` element.
*/
export function VaultEngraving({ showBand = true }: VaultEngravingProps) {
  return (
    <div className="tt-vault-engraving" aria-hidden="true">
      <Guilloche variant="rosette" className="tt-vault-rosette" />
      {showBand ? <Guilloche variant="band" className="tt-vault-band" /> : null}
    </div>
  );
}

interface VaultCardProps {
  ariaLabel: string;
  serial?: string;
  className?: string;
  children: ReactNode;
}

/** The one dark, engraved "banknote" panel a page may have. Holds the page's key figure. */
export function VaultCard({ ariaLabel, serial, className, children }: VaultCardProps) {
  return (
    <section
      aria-label={ariaLabel}
      data-slot="vault-card"
      className={cn(
        "tt-vault rounded-xl border border-vault-border px-6 pt-6 pb-12 sm:px-8 sm:pt-8",
        className,
      )}
    >
      <VaultEngraving />
      {children}
      {serial ? (
        <p className="tt-vault-serial" aria-hidden="true">
          {serial}
        </p>
      ) : null}
    </section>
  );
}
```

### Step 2.3: new file `web/src/ui/money-figure.tsx`

Screen readers read the hidden full value once. Sighted users see the styled parts. Tests that look for `"₹45,000.00"` find the hidden full value exactly once.

```tsx
import { cn } from "@/lib/utils";

const MONEY_PATTERN = /^([-+]?)(₹?)([\d,]+)(\.\d+)?$/;

const SIZE_CLASSES = {
  vault: "text-banknote font-medium",
  hero: "text-hero font-medium",
  figure: "text-figure font-medium",
} as const;

export type MoneyFigureSize = keyof typeof SIZE_CLASSES;

interface MoneyFigureProps {
  /** An already formatted string, for example the output of `formatInr`. */
  value: string;
  size?: MoneyFigureSize;
  className?: string;
}

/** Displays a formatted rupee amount like a banknote denomination. Never does maths. */
export function MoneyFigure({ value, size = "figure", className }: MoneyFigureProps) {
  const classes = cn("tt-money block", SIZE_CLASSES[size], className);
  const match = MONEY_PATTERN.exec(value);

  if (!match) {
    return (
      <span data-slot="money-figure" data-size={size} className={classes}>
        {value}
      </span>
    );
  }

  const [, sign, currency, integer, fraction] = match;

  return (
    <span data-slot="money-figure" data-size={size} className={classes}>
      <span className="sr-only">{value}</span>
      <span aria-hidden="true">
        {sign ? <span className="tt-money-sign">{sign === "-" ? "−" : "+"}</span> : null}
        {currency ? <span className="tt-money-currency">{currency}</span> : null}
        {integer}
        {fraction ? <span className="tt-money-paise">{fraction}</span> : null}
      </span>
    </span>
  );
}
```

Rules for `MoneyFigure`:

- `value` is always a string already produced by `formatInr`, `formatMoney` or the page's own formatting helper (such as `formatGain`). Never pass a number.
- Use it only for the **big** figures named in this guide. Do not convert table cells to it.

### Step 2.4: edit `web/src/ui/state-panels.tsx` (LoadingState)

FIND:

```tsx
      className={cn("rounded-lg border border-border bg-card p-5 text-sm text-muted-foreground", className)}
    >
      {label}
    </div>
```

REPLACE:

```tsx
      className={cn(
        "tt-paper flex flex-col gap-3 rounded-lg border border-border p-5 text-sm text-muted-foreground",
        className,
      )}
    >
      <span>{label}</span>
      <span className="flex flex-col gap-2" aria-hidden="true">
        <span className="tt-skeleton-bar w-full" />
        <span className="tt-skeleton-bar w-2/3" />
        <span className="tt-skeleton-bar w-1/3" />
      </span>
    </div>
```

The bars are static. Do not animate them.

### Phase 2 check

Run typecheck and tests.

---

## 4. Phase 3: shared component restyles

### Step 3.1: `web/src/ui/button.tsx` (outline buttons get a printed edge)

FIND:

```tsx
          "border-border bg-card text-foreground hover:bg-surface-raised aria-expanded:bg-surface-raised disabled:border-border/70 disabled:bg-transparent disabled:text-muted-foreground disabled:opacity-65",
```

REPLACE:

```tsx
          "border-border-strong bg-card text-foreground hover:bg-surface-raised aria-expanded:bg-surface-raised disabled:border-border/70 disabled:bg-transparent disabled:text-muted-foreground disabled:opacity-65",
```

### Step 3.2: `web/src/ui/segmented-tabs.tsx` (ink variant uses vault colours)

FIND:

```tsx
      ? "border-ink-card-border bg-ink-card-raised"
```

REPLACE:

```tsx
      ? "border-vault-border bg-vault-raised"
```

FIND:

```tsx
              ? "text-ink-card-muted hover:text-ink-card-foreground"
```

REPLACE:

```tsx
              ? "text-vault-muted hover:text-vault-foreground"
```

### Step 3.3: `web/src/ui/data-table.tsx` (ledger rules)

FIND:

```tsx
        "h-table-row-dense border-b border-border pr-4 text-xs font-medium text-muted-foreground whitespace-nowrap last:pr-0",
```

REPLACE:

```tsx
        "h-table-row-dense border-b border-border-strong pr-4 text-xs font-medium text-muted-foreground whitespace-nowrap last:pr-0",
```

FIND:

```tsx
  return <tbody className={cn("divide-y divide-border", className)}>{children}</tbody>;
```

REPLACE:

```tsx
  return <tbody className={cn("divide-y divide-rule", className)}>{children}</tbody>;
```

### Step 3.4: `web/src/ui/widget-card.tsx`

No manual edit. Step 1.3 already changed `tt-glass-card` to `tt-paper` here. Open the file and confirm the class list reads `"tt-transition-action tt-paper rounded-lg border border-border"`.

### Phase 3 check

Run typecheck and tests.

---

## 5. Phase 4: app shell (`web/src/app/AppShell.tsx`)

### Step 4.1: imports

FIND:

```tsx
  Settings,
  ShieldCheck,
  TrendingUp,
```

REPLACE:

```tsx
  Settings,
  TrendingUp,
```

FIND:

```tsx
import { Drawer } from "@/ui/dialog";
```

REPLACE:

```tsx
import { Drawer } from "@/ui/dialog";
import { Guilloche } from "@/ui/guilloche";
```

### Step 4.2: active navigation item becomes a note-green pill with a mint dot

FIND:

```tsx
                        isActive
                          ? "font-medium text-primary"
                          : "text-secondary-foreground hover:bg-surface-raised hover:text-foreground",
```

REPLACE:

```tsx
                        isActive
                          ? "font-medium text-vault-foreground"
                          : "text-secondary-foreground hover:bg-surface-raised hover:text-foreground",
```

FIND:

```tsx
                            className="absolute inset-0 rounded-md bg-primary-soft"
```

REPLACE:

```tsx
                            className="absolute inset-0 rounded-md bg-vault"
```

FIND:

```tsx
                        {to === "/health" && hasHealthIssue ? (
                          <span className="relative z-10 rounded-sm bg-warning-soft px-2 py-0 text-xs font-medium text-warning">
                            Attention
                          </span>
                        ) : null}
```

REPLACE:

```tsx
                        {to === "/health" && hasHealthIssue ? (
                          <span className="relative z-10 rounded-sm bg-warning-soft px-2 py-0 text-xs font-medium text-warning">
                            Attention
                          </span>
                        ) : null}
                        {isActive ? (
                          <span
                            aria-hidden="true"
                            className="relative z-10 size-2 shrink-0 rounded-full bg-vault-accent"
                          />
                        ) : null}
```

Keep `layoutId="tt-sidebar-pill"` exactly as it is.

### Step 4.3: sticky sidebar and the guilloche brand mark

FIND:

```tsx
        <aside className="tt-sidebar-surface hidden w-sidebar shrink-0 flex-col border-r border-border lg:flex">
```

REPLACE:

```tsx
        <aside className="tt-sidebar-surface sticky top-0 hidden h-screen w-sidebar shrink-0 flex-col border-r border-border lg:flex">
```

FIND:

```tsx
            <span className="flex size-icon-box items-center justify-center rounded-sm bg-primary-soft text-primary">
              <ShieldCheck className="size-icon-sm" strokeWidth={1.5} aria-hidden="true" />
            </span>
```

REPLACE:

```tsx
            <span className="flex size-8 items-center justify-center rounded-md bg-vault text-vault-accent">
              <Guilloche variant="mark" className="size-6" />
            </span>
```

The top bar needs no manual edit; Step 1.3 changed it to `tt-topbar-surface`.

Also update the two comments so they stay true:

FIND:

```tsx
        {/* Desktop frosted sidebar */}
```

REPLACE:

```tsx
        {/* Desktop sidebar */}
```

FIND:

```tsx
        {/* Sticky frosted top bar */}
```

REPLACE:

```tsx
        {/* Sticky top bar */}
```

### Phase 4 check

Run typecheck and tests. `App.test.tsx` must still find the "TrueTally" heading, the "Primary" navigation, "Last import:", "Last backup:", and the "Lock" button.

---

## 6. Phase 5: unlock screen (`web/src/features/auth/UnlockScreen.tsx`)

The left pane becomes a vault. The right pane (heading, passphrase form, alerts) keeps every word and attribute.

### Step 5.1: import

FIND:

```tsx
import { MascotIllustration } from "@/ui/mascot";
```

REPLACE:

```tsx
import { MascotIllustration } from "@/ui/mascot";
import { VaultEngraving } from "@/ui/vault-card";
```

### Step 5.2: plain paper desk instead of the dot grid

FIND:

```tsx
    <main className="tt-drafting-grid flex min-h-screen items-center justify-center p-4 sm:p-6">
```

REPLACE:

```tsx
    <main className="flex min-h-screen items-center justify-center bg-background p-4 sm:p-6">
```

### Step 5.3: the vault pane

FIND:

```tsx
          {/* Mascot showcase pane: compact strip on narrow mobile, calm focal half on desktop */}
          <div className="flex flex-row items-center justify-between gap-4 border-b border-border bg-surface-raised p-4 md:col-span-5 md:flex-col md:justify-between md:border-r md:border-b-0 md:p-8 md:text-center">
            <div className="inline-flex items-center gap-2 rounded-sm border border-border bg-card px-3 py-1 text-xs font-medium text-secondary-foreground">
              <ShieldCheck className="size-icon-sm text-primary" strokeWidth={1.5} aria-hidden="true" />
              <span>Local-only ledger</span>
            </div>

            <div className="flex shrink-0 items-center justify-center rounded-xl border border-border bg-card p-3 md:p-5">
```

REPLACE:

```tsx
          {/* Vault pane: engraved banknote panel, compact strip on narrow screens */}
          <div className="tt-vault flex flex-row items-center justify-between gap-4 p-4 md:col-span-5 md:flex-col md:justify-between md:p-8 md:text-center">
            <VaultEngraving />
            <div className="inline-flex items-center gap-2 rounded-sm border border-vault-border px-3 py-1 text-xs font-medium text-vault-muted">
              <ShieldCheck className="size-icon-sm text-vault-accent" strokeWidth={1.5} aria-hidden="true" />
              <span>Local-only ledger</span>
            </div>

            <div className="flex shrink-0 items-center justify-center rounded-xl bg-card p-3 md:p-5">
```

FIND:

```tsx
              <p className="text-xs font-medium text-foreground">Balanced statements. Clear net worth.</p>
              <p className="text-xs text-muted-foreground">Private data stays locked on disk</p>
```

REPLACE:

```tsx
              <p className="text-xs font-medium text-vault-foreground">Balanced statements. Clear net worth.</p>
              <p className="text-xs text-vault-muted">Private data stays locked on disk</p>
```

### Step 5.4: darker passphrase border

FIND:

```tsx
                    className="tt-transition-action h-10 w-full rounded-md border border-border bg-input-bg pr-10 pl-3 text-sm text-foreground placeholder:text-muted-foreground outline-none focus-visible:border-primary focus-visible:bg-card focus-visible:ring-2 focus-visible:ring-primary/30 disabled:opacity-50"
```

REPLACE:

```tsx
                    className="tt-transition-action h-10 w-full rounded-md border border-input bg-input-bg pr-10 pl-3 text-sm text-foreground placeholder:text-muted-foreground outline-none focus-visible:border-primary focus-visible:bg-card focus-visible:ring-2 focus-visible:ring-primary/30 disabled:opacity-50"
```

The section's class already became `tt-popover` in Step 1.3. Do not change the heading, labels, button text, alerts, or the show/hide button.

### Phase 5 check

Run typecheck and tests.

---

## 7. Phase 6: Dashboard

Files: `web/src/features/dashboard/DashboardPage.tsx`, `AllocationDotMatrix.tsx`, `DashboardChartCard.tsx`.

What the owner should see afterwards: the top of the Dashboard is one dark engraved banknote. Left: "Net cashflow · May 2026", the safety chip, the net figure printed huge, and the caption. Right: 50 small banknotes coloured by Need / Want / Savings / Unlabelled / Unspent. Under it, one white "tally strip" split into four cells by hairlines (Income, Spending, Savings, Open loans); each cell still opens its drawer.

### Step 6.1: full file `web/src/features/dashboard/AllocationDotMatrix.tsx`

Replace the whole file with this. The money maths (`apportionDots`) is unchanged.

```tsx
import { useEffect, useMemo, useState } from "react";
import { motion, useReducedMotion } from "motion/react";
import { formatInr, parsePaise, sumMoneyStrings } from "@/lib/money";
import { cn } from "@/lib/utils";
import { TT_DURATION_ACTION_S, TT_EASE } from "@/ui/motion-tokens";

type AllocationKey = "need" | "want" | "savings" | "unclassified" | "buffer";
type AllocationTone = "paper" | "vault";

interface AllocationSlice {
  key: AllocationKey;
  label: string;
  amount: string;
}

interface AllocationDotMatrixProps {
  incomeBase: string;
  need: string;
  want: string;
  savings: string;
  unclassified: string;
  tone?: AllocationTone;
  onSelectKey?: (key: AllocationKey) => void;
}

const TOTAL_DOTS = 50; // 10 columns x 5 rows; each note = 2%

const NOTE_WIDTH = 22;
const NOTE_HEIGHT = 14;
const NOTE_STEP_X = 26;
const NOTE_STEP_Y = 20;

const NOTE_FILL: Record<AllocationTone, Record<AllocationKey, string>> = {
  paper: {
    need: "var(--chart-need)",
    want: "var(--chart-want)",
    savings: "var(--chart-savings)",
    unclassified: "var(--chart-unclassified)",
    buffer: "var(--chart-empty)",
  },
  vault: {
    need: "var(--vault-chart-need)",
    want: "var(--vault-chart-want)",
    savings: "var(--vault-chart-savings)",
    unclassified: "var(--vault-chart-unclassified)",
    buffer: "var(--vault-chart-empty)",
  },
};

const NOTE_RING: Record<AllocationTone, string> = {
  paper: "var(--chart-empty-ring)",
  vault: "var(--vault-chart-empty-ring)",
};

const TONE_CLASSES: Record<
  AllocationTone,
  {
    container: string;
    body: string;
    list: string;
    title: string;
    counter: string;
    label: string;
    value: string;
    item: string;
    itemActive: string;
    focus: string;
  }
> = {
  paper: {
    container: "flex flex-col gap-3 rounded-xl border border-border bg-card p-4",
    body: "flex flex-col gap-4 sm:flex-row sm:items-center",
    list: "flex min-w-0 flex-1 flex-col gap-1 text-xs",
    title: "text-xs font-medium text-foreground",
    counter: "text-xs text-muted-foreground tabular-nums",
    label: "text-secondary-foreground",
    value: "text-foreground",
    item: "hover:bg-surface-raised",
    itemActive: "bg-surface-raised",
    focus: "focus-visible:ring-primary/30",
  },
  vault: {
    container: "flex flex-col gap-3",
    body: "flex flex-col gap-4",
    list: "grid min-w-0 grid-cols-2 gap-1 text-xs",
    title: "text-xs font-medium text-vault-foreground",
    counter: "text-xs text-vault-muted tabular-nums",
    label: "text-vault-muted",
    value: "text-vault-foreground",
    item: "hover:bg-vault-raised",
    itemActive: "bg-vault-raised",
    focus: "focus-visible:ring-vault-accent/60",
  },
};

function apportionDots(
  slices: AllocationSlice[],
  totalPaise: bigint,
): { dotCounts: number[]; percents: number[] } {
  if (totalPaise <= 0n) {
    return {
      dotCounts: slices.map(() => 0),
      percents: slices.map(() => 0),
    };
  }

  const apportion = (targetTotal: number) => {
    const raw = slices.map((slice, index) => {
      const p = parsePaise(slice.amount);
      const positive = p > 0n ? p : 0n;
      const scaled = positive * BigInt(targetTotal);
      const floor = Number(scaled / totalPaise);
      const remainder = scaled % totalPaise;
      return { index, floor, remainder };
    });

    const used = raw.reduce((acc, item) => acc + item.floor, 0);
    let remaining = Math.max(0, targetTotal - used);
    const byRemainder = [...raw].sort((a, b) =>
      a.remainder === b.remainder ? a.index - b.index : a.remainder > b.remainder ? -1 : 1,
    );

    const counts = raw.map((item) => item.floor);
    for (let i = 0; i < byRemainder.length && remaining > 0; i += 1) {
      if (byRemainder[i].remainder > 0n) {
        counts[byRemainder[i].index] += 1;
        remaining -= 1;
      }
    }
    return counts;
  };

  return {
    dotCounts: apportion(TOTAL_DOTS),
    percents: apportion(100),
  };
}

/**
* 10 x 5 grid of small banknotes; each note is 2% of the month's income base (D-116).
* `tone="vault"` is for use inside a VaultCard.
*/
export function AllocationDotMatrix({
  incomeBase,
  need,
  want,
  savings,
  unclassified,
  tone = "paper",
  onSelectKey,
}: AllocationDotMatrixProps) {
  const reducedMotion = useReducedMotion();
  const [entered, setEntered] = useState(Boolean(reducedMotion));
  const [hoveredKey, setHoveredKey] = useState<string | null>(null);
  const toneClasses = TONE_CLASSES[tone];
  const fills = NOTE_FILL[tone];
  const ring = NOTE_RING[tone];

  useEffect(() => {
    if (reducedMotion) {
      setEntered(true);
      return;
    }
    const timer = window.setTimeout(() => setEntered(true), 220);
    return () => window.clearTimeout(timer);
  }, [reducedMotion]);

  const { slices, percents, notes, denominatorPaise, hasIncome } = useMemo(() => {
    const incomePaise = parsePaise(incomeBase);
    const allocatedPaise = parsePaise(sumMoneyStrings([need, want, savings, unclassified]));
    const denom = incomePaise > allocatedPaise ? incomePaise : allocatedPaise;
    const bufferPaise = denom > allocatedPaise ? denom - allocatedPaise : 0n;

    const intPart = (bufferPaise / 100n).toString();
    const fracPart = (bufferPaise % 100n).toString().padStart(2, "0");
    const bufferStr = `${intPart}.${fracPart}`;
    const bufferLabel = incomePaise > 0n ? "Unspent" : "Unused";

    const list: AllocationSlice[] = [
      { key: "need", label: "Need", amount: need },
      { key: "want", label: "Want", amount: want },
      { key: "savings", label: "Savings", amount: savings },
      { key: "unclassified", label: "Unlabelled", amount: unclassified },
      { key: "buffer", label: bufferLabel, amount: bufferStr },
    ];

    const { dotCounts, percents: pcts } = apportionDots(list, denom);
    const flat: AllocationKey[] = [];
    list.forEach((slice, idx) => {
      for (let i = 0; i < dotCounts[idx]; i += 1) {
        flat.push(slice.key);
      }
    });
    while (flat.length < TOTAL_DOTS) {
      flat.push("buffer");
    }

    return {
      slices: list,
      percents: pcts,
      notes: flat.slice(0, TOTAL_DOTS),
      denominatorPaise: denom,
      hasIncome: denom > 0n,
    };
  }, [incomeBase, need, want, savings, unclassified]);

  return (
    <div
      className={toneClasses.container}
      aria-label="Income allocation (each note is 2%)"
      onMouseLeave={() => setHoveredKey(null)}
    >
      <div className="flex items-center justify-between gap-2">
        <span className={toneClasses.title}>Allocation grid</span>
        <span className={toneClasses.counter}>50 notes · each 2%</span>
      </div>

      <div className={toneClasses.body}>
        <svg
          width="258"
          height="96"
          viewBox="0 0 258 96"
          className="w-full max-w-64 shrink-0"
          role="img"
          aria-label={
            hasIncome
              ? `Allocation across 50 notes: ${slices.map((s, i) => `${s.label} ${percents[i]}%`).join(", ")}`
              : "No income or spending recorded for this month"
          }
        >
          {notes.map((key, idx) => {
            const col = idx % 10;
            const row = Math.floor(idx / 10);
            const x = 1 + col * NOTE_STEP_X;
            const y = 1 + row * NOTE_STEP_Y;
            const dimmed = hoveredKey !== null && hoveredKey !== key;
            const highlighted = hoveredKey !== null && hoveredKey === key;
            const isBuffer = key === "buffer";
            const staggerDelay = reducedMotion || entered ? 0 : Math.min((col + row) * 0.012, 0.16);
            return (
              <motion.rect
                key={idx}
                x={x}
                y={y}
                width={NOTE_WIDTH}
                height={NOTE_HEIGHT}
                rx={3}
                fill={fills[key]}
                stroke={isBuffer ? ring : "none"}
                strokeWidth={isBuffer ? 1 : 0}
                initial={reducedMotion ? false : { opacity: 0, scale: 0.65 }}
                animate={{
                  opacity: dimmed ? 0.25 : 1,
                  scale: highlighted ? 1.06 : 1,
                }}
                transition={{
                  duration: reducedMotion ? 0 : TT_DURATION_ACTION_S,
                  delay: staggerDelay,
                  ease: TT_EASE,
                }}
                style={{ transformOrigin: `${x + NOTE_WIDTH / 2}px ${y + NOTE_HEIGHT / 2}px` }}
              />
            );
          })}
        </svg>

        <ul className={toneClasses.list}>
          {slices.map((slice, idx) => {
            const active = hoveredKey === slice.key;
            const dimmed = hoveredKey !== null && !active;
            const pct = denominatorPaise > 0n ? percents[idx] : 0;
            return (
              <li key={slice.key}>
                <button
                  type="button"
                  onMouseEnter={() => setHoveredKey(slice.key)}
                  onFocus={() => setHoveredKey(slice.key)}
                  onBlur={() => setHoveredKey(null)}
                  onClick={() => onSelectKey?.(slice.key)}
                  className={cn(
                    "tt-transition-action flex w-full items-center justify-between gap-2 rounded-sm px-2 py-1 text-left outline-none focus-visible:ring-2",
                    toneClasses.focus,
                    active ? toneClasses.itemActive : toneClasses.item,
                    dimmed && "tt-focus-dim",
                  )}
                >
                  <span className={cn("flex min-w-0 items-center gap-2", toneClasses.label)}>
                    <svg width="12" height="8" viewBox="0 0 12 8" aria-hidden="true" className="shrink-0">
                      <rect
                        x="0.5"
                        y="0.5"
                        width="11"
                        height="7"
                        rx="2"
                        fill={fills[slice.key]}
                        stroke={slice.key === "buffer" ? ring : "none"}
                        strokeWidth={slice.key === "buffer" ? 1 : 0}
                      />
                    </svg>
                    <span className="truncate">{slice.label}</span>
                  </span>
                  <span className={cn("shrink-0 font-medium tabular-nums", toneClasses.value)}>
                    {pct}%
                    <span className="sr-only"> ({formatInr(slice.amount)})</span>
                  </span>
                </button>
              </li>
            );
          })}
        </ul>
      </div>
    </div>
  );
}
```

### Step 6.2: `DashboardPage.tsx` imports

FIND:

```tsx
import { MaskReveal } from "@/ui/mask-reveal";
```

REPLACE:

```tsx
import { MaskReveal } from "@/ui/mask-reveal";
import { MoneyFigure } from "@/ui/money-figure";
```

FIND:

```tsx
import { WidgetCard } from "@/ui/widget-card";
```

REPLACE:

```tsx
import { VaultCard } from "@/ui/vault-card";
import { WidgetCard } from "@/ui/widget-card";
```

### Step 6.3: `DashboardPage.tsx` cell borders for the tally strip

FIND:

```tsx
type RecentFilter = "all" | "spend" | "income" | "transfer" | "unclassified";
```

REPLACE:

```tsx
type RecentFilter = "all" | "spend" | "income" | "transfer" | "unclassified";

// Hairlines between tally cells: 2 x 2 on narrow screens, 1 x 4 on laptop width.
const TALLY_CELL_BORDERS = [
  "",
  "border-l border-rule",
  "border-t border-rule lg:border-t-0 lg:border-l",
  "border-l border-t border-rule lg:border-t-0",
];
```

### Step 6.4: `DashboardPage.tsx` delete the old Need/Want/Savings strip maths

FIND and delete (replace with nothing) this whole block:

```tsx
  // Proportion strip shares (Need / Want / Savings as % of allocated outflow + savings)
  const proportionShares = useMemo(() => {
    if (!spending) {
      return { need: 0, want: 0, savings: 0, hasData: false };
    }
    const denom = sumMoneyStrings([
      spending.byBucket.need,
      spending.byBucket.want,
      spending.byBucket.savings,
      spending.byBucket.unclassified,
    ]);
    if (isZeroMoney(denom)) {
      return { need: 0, want: 0, savings: 0, hasData: false };
    }
    return {
      need: Math.round(moneyToChartPercent(spending.byBucket.need, denom)),
      want: Math.round(moneyToChartPercent(spending.byBucket.want, denom)),
      savings: Math.round(moneyToChartPercent(spending.byBucket.savings, denom)),
      hasData: true,
    };
  }, [spending]);

```

(The allocation grid already shows these shares, so the strip was a duplicate.)

### Step 6.5: `DashboardPage.tsx` metric tiles use a colour dot instead of an icon tile

Make four edits.

FIND:

```tsx
          icon: ArrowUpRight,
          iconBg: "bg-positive-soft text-positive",
```

REPLACE:

```tsx
          dotClass: "bg-positive",
```

FIND:

```tsx
          icon: ArrowDownRight,
          iconBg: "bg-primary-soft text-primary",
```

REPLACE:

```tsx
          dotClass: "bg-chart-need",
```

FIND:

```tsx
          icon: Wallet,
          iconBg: "bg-positive-soft text-positive",
```

REPLACE:

```tsx
          dotClass: "bg-chart-savings",
```

FIND:

```tsx
          icon: Users,
          iconBg: "bg-info-soft text-info",
```

REPLACE:

```tsx
          dotClass: "bg-chart-unclassified",
```

### Step 6.6: `DashboardPage.tsx` subtitle

FIND:

```tsx
            {periodLabel} cashflow cockpit and review status
```

REPLACE:

```tsx
            {periodLabel}: income, spending, and what still needs labelling
```

### Step 6.7: `DashboardPage.tsx` the vault hero and the tally strip

This is a block replacement. In `DashboardPage.tsx`:

- **Start line** (included in the replacement): the line that reads `          {/* Frosted Glass Hero Instrument Panel */}`
- **End line** (NOT included; it stays): the line that reads `          {/* Primary 2/3 interactive chart studio + 1/3 action rail */}`

Delete every line from the start line up to (but not including) the end line, and put this in their place:

```tsx
          {/* Vault hero: the month's net cashflow printed like a banknote */}
          <MaskReveal delayIndex={0}>
            <VaultCard
              ariaLabel="Cashflow position"
              serial={`TT · ${selectedMonth.replace("-", " · ")}`}
            >
              <div className="grid grid-cols-1 gap-8 lg:grid-cols-12 lg:items-end">
                <div className="flex min-w-0 flex-col gap-4 lg:col-span-7">
                  <div className="flex flex-wrap items-center gap-2">
                    <p className="text-sm font-medium text-vault-muted">Net cashflow · {periodLabel}</p>
                    <span className="inline-flex items-center gap-1 rounded-sm border border-vault-border px-2 py-1 text-xs text-vault-muted">
                      <ShieldCheck
                        className="size-icon-sm shrink-0 text-vault-accent"
                        strokeWidth={1.5}
                        aria-hidden="true"
                      />
                      Transfers and loans excluded
                    </span>
                  </div>
                  <MoneyFigure
                    size="vault"
                    value={
                      isNegativeMoney(netCashflow)
                        ? `-${formatInr(absMoneyString(netCashflow))}`
                        : formatInr(netCashflow)
                    }
                    className={isNegativeMoney(netCashflow) ? "text-vault-deficit" : "text-vault-foreground"}
                  />
                  <p className="text-xs text-vault-muted tabular-nums">
                    {spending.asOf
                      ? `Income minus spending · As of ${formatDateOnly(spending.asOf)} · Cash share ${formatSharePercent(spending.cashShare)}`
                      : spending.total !== "0.00" || spending.incomeBase !== "0.00"
                        ? `Income minus spending · ${periodLabel} · Cash share ${formatSharePercent(spending.cashShare)}`
                        : "Import a statement for this month to see cashflow coverage"}
                  </p>
                </div>

                <div className="min-w-0 lg:col-span-5">
                  <AllocationDotMatrix
                    tone="vault"
                    incomeBase={spending.incomeBase}
                    need={spending.byBucket.need}
                    want={spending.byBucket.want}
                    savings={spending.byBucket.savings}
                    unclassified={spending.byBucket.unclassified}
                    onSelectKey={(key) => {
                      if (key === "savings") {
                        setMetricDrawer("savings");
                      } else if (key === "buffer") {
                        setMetricDrawer("income");
                      } else {
                        setMetricDrawer("spending");
                      }
                    }}
                  />
                </div>
              </div>
            </VaultCard>
          </MaskReveal>

          {/* Tally strip: four ruled cells, each opens its breakdown drawer */}
          <div className="tt-paper grid grid-cols-2 overflow-hidden rounded-xl border border-border lg:grid-cols-4">
            {metricTiles.map((tile, index) => {
              const active = metricDrawer === tile.id;
              return (
                <button
                  key={tile.id}
                  type="button"
                  onClick={() => setMetricDrawer(tile.id)}
                  aria-expanded={active}
                  className={cn(
                    "tt-transition-action flex min-w-0 flex-col items-start gap-2 p-5 text-left outline-none focus-visible:ring-2 focus-visible:ring-inset focus-visible:ring-primary/40",
                    TALLY_CELL_BORDERS[index],
                    active ? "bg-primary-soft" : "hover:bg-surface-raised",
                  )}
                >
                  <span className="flex items-center gap-2 text-xs font-medium text-secondary-foreground">
                    <span aria-hidden="true" className={cn("size-2 shrink-0 rounded-full", tile.dotClass)} />
                    {tile.label}
                  </span>
                  <MoneyFigure size="figure" value={tile.value} className={tile.toneClass} />
                  <span className="text-xs text-muted-foreground">{tile.caption}</span>
                </button>
              );
            })}
          </div>

```

Keep the blank line before the end line.

### Step 6.8: `DashboardPage.tsx` clean up imports

Run typecheck. It will report imports that are no longer used (likely some of `ArrowDownRight`, `ArrowUpRight`, `ChevronRight`, `Users`, `Wallet`, `moneyToChartPercent`, `sumMoneyStrings`, `isZeroMoney`). Delete **exactly** the names typecheck reports, nothing else. Run typecheck again until it is clean.

### Step 6.9: `DashboardChartCard.tsx` remove the hatch patterns

Hatching was the old look. Solid series colours are clearer.

FIND and delete (replace with nothing) this block in the trend chart SVG:

```tsx
              <defs>
                <pattern
                  id="tt-bar-want-hatch"
                  width="6"
                  height="6"
                  patternUnits="userSpaceOnUse"
                  patternTransform="rotate(45)"
                >
                  <rect width="6" height="6" fill="var(--chart-want)" />
                  <line x1="0" y1="0" x2="0" y2="6" stroke="var(--card)" strokeWidth="1.5" opacity="0.28" />
                </pattern>
                <pattern
                  id="tt-bar-savings-hatch"
                  width="6"
                  height="6"
                  patternUnits="userSpaceOnUse"
                  patternTransform="rotate(-45)"
                >
                  <rect width="6" height="6" fill="var(--chart-savings)" />
                  <line x1="0" y1="0" x2="0" y2="6" stroke="var(--card)" strokeWidth="1.5" opacity="0.26" />
                </pattern>
              </defs>

```

FIND:

```tsx
                                const fillValue =
                                  seg.key === "want"
                                    ? "url(#tt-bar-want-hatch)"
                                    : seg.key === "savings"
                                      ? "url(#tt-bar-savings-hatch)"
                                      : seg.colorToken;
```

REPLACE:

```tsx
                                const fillValue = seg.colorToken;
```

Then search the file for `tt-bar-want-hatch` and `tt-bar-savings-hatch`. If either still appears (for example in a legend swatch), replace that `url(#...)` value with the matching colour: `var(--chart-want)` or `var(--chart-savings)`. Report what you changed.

### Phase 6 check

Run typecheck and tests. `DashboardPage.test.tsx` must pass without edits. Open `http://localhost:5173/` (unlock with passphrase `dev` if asked) and confirm:

- one dark banknote at the top with a faint mint rosette top-right and a faint gold wave at the bottom;
- the net figure is very large, with a small raised ₹ and quieter paise;
- 50 small rounded rectangles, not circles;
- a single white strip with four cells divided by thin lines.

---

## 8. Phase 7: Net worth (`web/src/features/networth/NetWorthPage.tsx`)

Goal: the net worth figure goes on a vault, printed large. Total assets, total liabilities and unrealised gain sit beside it on one ruled paper "slip" (three rows divided by thin lines) instead of three separate cards.

### Step 7.1: imports

FIND:

```tsx
import { Button } from "@/ui/button";
import { StatusBadge, type StatusTone } from "@/ui/status-badge";
```

REPLACE:

```tsx
import { cn } from "@/lib/utils";
import { Button } from "@/ui/button";
import { MoneyFigure } from "@/ui/money-figure";
import { StatusBadge, type StatusTone } from "@/ui/status-badge";
import { VaultCard } from "@/ui/vault-card";
```

### Step 7.2: the vault and the ledger slip

This is a block replacement. In `NetWorthPage.tsx`:

- **Start line** (included in the replacement): the line that reads `          <div className="grid grid-cols-1 gap-4 sm:grid-cols-2 lg:grid-cols-4">`
- **End line** (NOT included; it stays): the line that reads `          <div className="tt-paper flex flex-wrap items-center justify-between gap-3 rounded-xl border border-border px-4 py-3 text-sm">`

Each of those two lines must appear exactly once in the file. If not, stop and report.

Delete every line from the start line up to (but not including) the end line, and put this in their place:

```tsx
          <div className="grid grid-cols-1 gap-4 lg:grid-cols-12">
            <VaultCard
              ariaLabel="Net worth summary"
              serial={`TT · NW · ${summary.asOf.split("-").join(" · ")}`}
              className="min-w-0 lg:col-span-7"
            >
              <p className="text-sm font-medium text-vault-muted">Net worth</p>
              <MoneyFigure
                size="vault"
                value={formatInr(summary.netWorthInr)}
                className={cn(
                  "mt-3",
                  isNegativeMoney(summary.netWorthInr) ? "text-vault-deficit" : "text-vault-foreground",
                )}
              />
              <p className="mt-3 text-xs text-vault-muted tabular-nums">
                As of {formatDateOnly(summary.asOf)}
              </p>
            </VaultCard>

            <div className="tt-paper flex min-w-0 flex-col divide-y divide-rule rounded-xl border border-border lg:col-span-5">
              <div className="flex flex-1 items-center justify-between gap-4 p-5">
                <div className="min-w-0">
                  <p className="flex items-center gap-2 text-xs font-medium text-secondary-foreground">
                    <span aria-hidden="true" className="size-2 shrink-0 rounded-full bg-positive" />
                    Total assets
                  </p>
                  <p className="mt-1 text-xs text-muted-foreground">
                    {assetRows.length} {assetRows.length === 1 ? "account" : "accounts"}
                  </p>
                </div>
                <MoneyFigure
                  size="figure"
                  value={formatInr(summary.totalAssetsInr)}
                  className="shrink-0 text-right text-foreground"
                />
              </div>

              <div className="flex flex-1 items-center justify-between gap-4 p-5">
                <div className="min-w-0">
                  <p className="flex items-center gap-2 text-xs font-medium text-secondary-foreground">
                    <span aria-hidden="true" className="size-2 shrink-0 rounded-full bg-destructive" />
                    Total liabilities
                  </p>
                  <p className="mt-1 text-xs text-muted-foreground">
                    {liabilityRows.length} {liabilityRows.length === 1 ? "account" : "accounts"}
                  </p>
                </div>
                <MoneyFigure
                  size="figure"
                  value={formatInr(summary.totalLiabilitiesInr)}
                  className="shrink-0 text-right text-foreground"
                />
              </div>

              <div className="flex flex-1 items-center justify-between gap-4 p-5">
                <div className="min-w-0">
                  <p className="flex items-center gap-2 text-xs font-medium text-secondary-foreground">
                    <span aria-hidden="true" className="size-2 shrink-0 rounded-full bg-chart-savings" />
                    Unrealised gain
                  </p>
                  <p className="mt-1 text-xs text-muted-foreground">
                    Cost basis {formatInr(summary.totalCostInr)} · Not counted as income
                  </p>
                </div>
                <MoneyFigure
                  size="figure"
                  value={formatGain(summary.unrealisedGainInr)}
                  className={cn("shrink-0 text-right", gainClass(summary.unrealisedGainInr))}
                />
              </div>
            </div>
          </div>

```

Keep the blank line before the end line.

Why the figures for assets and liabilities are now ink-black instead of green and red: the coloured dot already says which is which. Red is kept for things that are actually wrong (a negative net worth, a loss, an error).

### Step 7.3: liability amounts in the account table are ink, not red

FIND:

```tsx
<td className={`px-4 py-2 text-right font-medium tabular-nums ${isLiabilitySection ? "text-destructive" : "text-foreground"}`}>
```

REPLACE:

```tsx
<td className="px-4 py-2 text-right font-medium tabular-nums text-foreground">
```

(The FIND text starts after the leading spaces of the line. Keep the line's existing indentation.)

### Step 7.4: clean up imports

Run typecheck. If it reports an unused name in `NetWorthPage.tsx` (for example `isZeroMoney`), delete exactly that name and nothing else. `isZeroMoney` is most likely still used by `formatGain` and `gainClass`; if typecheck does not complain, leave it.

### Phase 7 check

Run typecheck and tests. `NetWorthPage.test.tsx` must pass without edits. Open `http://localhost:5173/net-worth` and confirm:

- left: a dark banknote with the net worth figure very large, a faint rosette top-right, a gold wave along the bottom and a small serial like `TT · NW · 2026 · 12 · 23` bottom-right;
- right: one white slip with three rows split by thin lines, each with a coloured dot, a label, a caption, and the figure on the right;
- the vault figure stays on one line and does not run past the card edge. If it does, **stop and report**. Do not shrink the font yourself.

---

## 9. Phase 8: Investments "Portfolio value" card (`web/src/features/investments/PortfolioCharts.tsx`)

This card is where the owner's favourite look came from. It becomes a proper vault: same layout and the same chart, plus the rosette engraving and the banknote figure. There is no gold band here, because the chart fills the bottom of the card.

### Step 8.1: imports

FIND:

```tsx
import { SegmentedTabs } from "@/ui/segmented-tabs";
```

REPLACE:

```tsx
import { MoneyFigure } from "@/ui/money-figure";
import { SegmentedTabs } from "@/ui/segmented-tabs";
import { VaultEngraving } from "@/ui/vault-card";
```

### Step 8.2: the card becomes a vault

FIND:

```tsx
      aria-label="Portfolio performance over time"
      className="tt-ink-card flex flex-col justify-between gap-4 rounded-xl border border-ink-card-border p-5 xl:col-span-7"
    >
      <div className="flex flex-wrap items-start justify-between gap-4">
```

REPLACE:

```tsx
      aria-label="Portfolio performance over time"
      className="tt-vault flex flex-col justify-between gap-4 rounded-xl border border-vault-border p-6 xl:col-span-7"
    >
      <VaultEngraving showBand={false} />
      <div className="flex flex-wrap items-start justify-between gap-4">
```

### Step 8.3: the portfolio figure is printed like a banknote

FIND:

```tsx
            <p className="text-title font-medium tabular-nums text-ink-card-foreground sm:text-hero">
              {activePoint && inspectedIndex !== null
                ? formatInr(getSeriesPointValue(activePoint, series))
                : formatInr(totalValueInr)}
            </p>
```

REPLACE:

```tsx
            <MoneyFigure
              size="hero"
              value={
                activePoint && inspectedIndex !== null
                  ? formatInr(getSeriesPointValue(activePoint, series))
                  : formatInr(totalValueInr)
              }
              className="text-vault-foreground"
            />
```

### Step 8.4: the gain chip uses vault colours for both directions

FIND:

```tsx
                    ? "bg-destructive-soft text-destructive"
                    : "bg-ink-card-raised text-ink-accent",
```

REPLACE:

```tsx
                    ? "bg-vault-raised text-vault-deficit"
                    : "bg-vault-raised text-vault-accent",
```

### Step 8.5: move the rest of this file from the legacy `ink-*` names to `vault-*`

The old names still work (they are aliases), but new code should read `vault`. Run this from the repository root. It changes only `PortfolioCharts.tsx`.

```powershell
$path = "web\src\features\investments\PortfolioCharts.tsx"
$utf8 = New-Object System.Text.UTF8Encoding($false)
$text = [System.IO.File]::ReadAllText($path)
$text = $text.Replace("ink-card-", "vault-").Replace("--ink-card)", "--vault)").Replace("ink-accent", "vault-accent")
[System.IO.File]::WriteAllText($path, $text, $utf8)
Select-String -Path $path -Pattern "ink-card|ink-accent|tt-ink"
```

The last line must print **nothing**. If it prints anything, stop and report the lines.

### Phase 8 check

Run typecheck and tests. `InvestmentsPage.test.tsx` must pass without edits. Open `http://localhost:5173/investments` and confirm:

- the "Portfolio value" card is the darker note green with a faint mint rosette in the top-right corner, behind the text and the chart;
- the big figure has a small raised ₹ and quieter paise;
- hovering the chart still moves the crosshair and changes the big figure;
- the 3M/6M/1Y/All and series tabs are still readable on the dark card.

---

## 10. Phase 9: the "closed" ink stamp (`web/src/features/months/MonthsPage.tsx`)

When the selected month is closed, the pill badge next to the checklist title becomes a rotated green rubber stamp. It thumps down once when it appears (a short scale-down), which explains the state change. With reduced motion it simply appears.

### Step 9.1: imports

FIND:

```tsx
import { Clock, LockKeyhole, Play, Square } from "lucide-react";
```

REPLACE:

```tsx
import { Clock, LockKeyhole, Play, Square } from "lucide-react";
import { motion, useReducedMotion } from "motion/react";
```

FIND:

```tsx
import { StatusToastBanner } from "@/ui/status-toast";
```

REPLACE:

```tsx
import { TT_DURATION_REVEAL_S, TT_EASE } from "@/ui/motion-tokens";
import { StatusToastBanner } from "@/ui/status-toast";
```

### Step 9.2: read the reduced-motion setting

FIND:

```tsx
  const [actionError, setActionError] = useState<string | null>(null);
```

REPLACE:

```tsx
  const [actionError, setActionError] = useState<string | null>(null);
  const reducedMotion = useReducedMotion();
```

If this FIND matches more than once, stop and report. It must be the one inside `export function MonthsPage()`.

### Step 9.3: the stamp

FIND:

```tsx
              <StatusBadge
                tone={monthStateTone(selectedMonthState?.state ?? "open")}
                label={selectedMonthState?.state ?? "open"}
              />
```

REPLACE:

```tsx
              {selectedMonthState?.state === "closed" ? (
                <motion.span
                  className="tt-stamp"
                  initial={reducedMotion ? false : { opacity: 0, scale: 1.6, rotate: -3 }}
                  animate={{ opacity: 1, scale: 1, rotate: -3 }}
                  transition={{ duration: reducedMotion ? 0 : TT_DURATION_REVEAL_S, ease: TT_EASE }}
                >
                  closed
                </motion.span>
              ) : (
                <StatusBadge
                  tone={monthStateTone(selectedMonthState?.state ?? "open")}
                  label={selectedMonthState?.state ?? "open"}
                />
              )}
```

Notes:

- `rotate: -3` is in both `initial` and `animate` on purpose. Motion writes its own `transform`, which would otherwise wipe out the CSS tilt from `.tt-stamp`.
- The word stays lowercase in the code. `.tt-stamp` shows it in capitals with CSS, so screen readers still read "closed".
- The table of months further down keeps its normal pill badges. Do not stamp table rows.

### Phase 9 check

Run typecheck and tests. `MonthsPage.test.tsx` must pass without edits. Open `http://localhost:5173/months`. Pick a closed month (or close one in the dev data). Confirm a green, outlined, slightly tilted "CLOSED" stamp sits next to "Close checklist: …", and that an open month still shows the normal pill.

---

## 11. Phase 10: one word for unlabelled money

Decision D-059 says money that has no label is always shown as **"Unlabelled"**. Some charts and tables still say "Unclassified". This phase changes those **display words only**.

Do **not** change:

- any `value="unclassified"`, `key: "unclassified"`, `.unclassified` or `"unclassified"` code value;
- the **entry kind** labels (the kind is officially called "unclassified" in D-059). These stay as they are: `DashboardPage.tsx` (`unclassified: "Unclassified",` in the kind label map), `DashboardDrawers.tsx` (the same map), `LedgerPage.tsx`, `LineFilterBar.tsx`, `LinesPage.tsx`, `InvestmentsPage.tsx`;
- `SpendingPage.tsx` `Unclassified (Unlabelled)`. That names the category, which really is called Unclassified.

### Step 10.1: `web/src/features/dashboard/DashboardChartCard.tsx`

FIND:

```tsx
  { key: "unclassified", label: "Unclassified", colorToken: "var(--chart-unclassified)" },
```

REPLACE:

```tsx
  { key: "unclassified", label: "Unlabelled", colorToken: "var(--chart-unclassified)" },
```

FIND:

```tsx
                        Unclassified {formatInr(activeTrendPoint.unclassified)}
```

REPLACE:

```tsx
                        Unlabelled {formatInr(activeTrendPoint.unclassified)}
```

FIND (part of a longer line; replace only this part):

```tsx
, Unclassified ${formatInr(point.unclassified)}
```

REPLACE:

```tsx
, Unlabelled ${formatInr(point.unclassified)}
```

FIND:

```tsx
<DataTableHeaderCell align="right">Unclassified</DataTableHeaderCell>
```

REPLACE:

```tsx
<DataTableHeaderCell align="right">Unlabelled</DataTableHeaderCell>
```

### Step 10.2: `web/src/features/spending/SpendingPage.tsx`

FIND:

```tsx
  { key: "unclassified", label: "Unclassified", colorToken: "var(--chart-unclassified)" },
```

REPLACE:

```tsx
  { key: "unclassified", label: "Unlabelled", colorToken: "var(--chart-unclassified)" },
```

FIND:

```tsx
Need, want, savings, and unclassified breakdown.
```

REPLACE:

```tsx
Need, want, savings, and unlabelled breakdown.
```

FIND:

```tsx
<th className="text-right font-medium">Unclassified</th>
```

REPLACE:

```tsx
<th className="text-right font-medium">Unlabelled</th>
```

### Step 10.3: `web/src/features/dashboard/DashboardDrawers.tsx`

FIND:

```tsx
                    Unclassified ({spending.unlabelled.count} row
```

REPLACE:

```tsx
                    Unlabelled ({spending.unlabelled.count} row
```

### Phase 10 check

Run this. It is case-sensitive on purpose:

```powershell
Select-String -CaseSensitive -SimpleMatch "Unclassified" -Path web\src\features\dashboard\DashboardChartCard.tsx, web\src\features\spending\SpendingPage.tsx, web\src\features\dashboard\DashboardDrawers.tsx
```

Expected output, and nothing else:

- one line in `DashboardDrawers.tsx`: `unclassified: "Unclassified",` (the entry kind map);
- one line in `SpendingPage.tsx`: `Unclassified (Unlabelled)`.

Then run typecheck and tests.

---

## 12. Phase 11: sweep and final checks

No new design work happens in this phase. You only look for leftovers and verify.

### Step 11.1: leftover searches

Run each search from the repository root and act exactly as described.

```powershell
Get-ChildItem web\src -Recurse -Include *.tsx, *.ts | Select-String -Pattern "tt-glass-|tt-ink-card"
```

Expected: nothing. If something prints, stop and report it.

```powershell
Get-ChildItem web\src -Recurse -Include *.tsx, *.ts, *.css | Select-String -Pattern "backdrop-blur|backdrop-filter"
```

Expected: nothing. If a `.tsx` line prints, delete only the `backdrop-blur…` class word from that `className` and report it. If a `.css` line prints, stop and report it.

```powershell
Get-ChildItem web\src -Recurse -Include *.tsx | Select-String -Pattern "animate-pulse|animate-ping|animate-spin|repeat: Infinity"
```

Expected: nothing new. Report anything that prints. Do not fix it unless it is in a line this guide changed.

```powershell
Get-ChildItem web\src -Recurse -Include *.tsx | Select-String -Pattern "text-vault|bg-vault|border-vault" | Select-Object Filename -Unique
```

Expected file names only: `AppShell.tsx`, `UnlockScreen.tsx`, `AllocationDotMatrix.tsx`, `DashboardPage.tsx`, `NetWorthPage.tsx`, `PortfolioCharts.tsx`, `segmented-tabs.tsx`, `vault-card.tsx`, `money-figure.tsx` (some may be missing, which is fine). Any other file means vault colours leaked onto paper. Stop and report.

### Step 11.2: rules for anything you notice that this guide does not cover

- Do not fix it. Write it down and report it at the end.
- Only exception: a text input that still uses `border-border` may be changed to `border-input` (same idea as step 5.4). Change only that one class word, and list every file you changed.

### Step 11.3: optional design detector

If the file exists, run:

```powershell
node "C:\Users\aroy208\AppData\Roaming\com.github.githubapp\app-skills\impeccable\scripts\detect.mjs" --json web/src
```

Do not fix its findings. Copy the finding count and the top findings into your final report. If the file does not exist, skip this step and say so.

### Step 11.4: final build

Run all three. All must pass.

```powershell
npm --prefix web run typecheck
npm --prefix web test
npm --prefix web run build
```

(Use the `npm-cli.js` fallback from 0.4 if `npm` will not start.)

### Step 11.5: visual walk-through at laptop size

Start the API and Vite as described in `AGENTS.md` (port 5080 and 5173, passphrase `dev`, development data only). Set the browser window to about **1366 × 768**. Visit each page once and check:

| Page | URL | Look for |
|---|---|---|
| Unlock | `/` (locked) | Vault pane with rosette, gold band and serial; white form side; darker input border |
| Dashboard | `/` | One vault, 50 small notes, the tally strip, no icon squares |
| Net worth | `/net-worth` | Vault plus the three-row slip, figure on one line |
| Investments | `/investments` | "Portfolio value" card is a vault with a rosette |
| Months | `/months` | Stamp on a closed month, pill on an open one |
| Spending | `/spending` | Chart legend says "Unlabelled" |
| Ledger | `/ledger` | White paper table with thin row rules, no frosted look |

On every page: the sidebar stays in place while the page scrolls, the active item is a dark green pill with a mint dot, and nothing overlaps or is cut off.

Take **one** pass. Note problems, then stop. Do not loop on polishing.

### Step 11.6: final report to the owner

Write a short plain-English report:

1. Phases done (1 to 11).
2. Test, typecheck and build results.
3. Every FIND that did not match, and what you did (you should have stopped).
4. Anything you wrote down in 11.2 and 11.3.
5. Anything that looked wrong in 11.5.

---

## 13. Phase 12: documents (only after the owner approves)

Do this phase only after the owner has said yes to D-116 (see 0.1). If you came here from 0.1, do **step 12.1 only**, then go back to Phase 1. Do steps 12.2 and 12.3 after Phase 11 passes.

Use today's date in `YYYY-MM-DD` form wherever you see `DATE`.

### Step 12.1: `docs/decisions.md`

FIND (in the `D-111` row):

```markdown
| Decided (updated 2026-12-23) | RFC decision 7; owner 2026-12-08, 2026-12-23 (approved Option 1 light frosted bento + deep pine-ink contrast cards) |
```

REPLACE:

```markdown
| Superseded by D-116 (DATE) | RFC decision 7; owner 2026-12-08, 2026-12-23 (approved Option 1 light frosted bento + deep pine-ink contrast cards) |
```

Then add this new row on the line **directly after** the row that starts with `| D-114 |`:

```markdown
| D-116 | **"The Mint" visual direction** (replaces D-111). Calm light "ledger paper" surfaces: pale sage desk, white paper cards, hairline borders and printed row rules; no frosted glass, blur or coloured washes. Each page has **at most one** dark engraved "vault" panel (`--vault` `#0B1F19`) holding that page's single most important figure, decorated only with app-drawn SVG guilloche (a mint rosette, an optional gold-foil wave band) and an optional serial line. Big money figures use the banknote style (small raised ₹, quieter paise, true minus sign) through `MoneyFigure`; values stay formatted decimal strings (D-093). Primary is note green `#0B6B4F`; mint `#5EE6A8` and foil gold `#E2C275` appear only on a vault, and gold never carries meaning. Red is kept for real problems (loss, negative net worth, errors). The Dashboard allocation grid is drawn as 50 small banknotes (1 note = 2% of income); a closed month shows a one-time ink stamp. Still light theme only (D-110), Geist only, Motion rules unchanged (D-113), visx unchanged (D-114). Implemented from `docs/ui-revamp-guide.md`. | Decided (DATE) | owner DATE |
```

D-112 does not change: `docs/design-system.md` stays the source of truth, and step 12.2 updates it.

### Step 12.2: `docs/design-system.md`

Make these five edits.

**(a) Status line.** FIND the line that starts with `**Status:**` and REPLACE the whole line with:

```markdown
**Status:** Approved by owner (2026-12-23) for Stage 6; visual direction replaced by **"The Mint"** (`D-116`, DATE). Motion rules (`D-013`, `D-113`) are unchanged.
```

**(b) Reference review and Color.** Delete everything from the line `## Reference review` up to (but not including) the line `## Typography and numbers`, and put this in its place:

```markdown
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
```

**(c) Typography.** FIND:

```markdown
- Use a compact scale: 12px metadata, 14px secondary text, 14–16px body and navigation, 28–36px page titles, and 28–32px key figures.
- Use sentence case. Avoid tracked uppercase labels, italic emphasis, and negative tracking on small text.
```

REPLACE:

```markdown
- Use a compact scale: 12px metadata, 14px secondary text, 14–16px body and navigation, 24px page titles, 28px figures, 40px hero figures, and 56px for the one vault figure (`--text-banknote`).
- Big money figures use `MoneyFigure`: tabular digits, slight negative tracking, a small raised ₹, quieter paise and a true minus sign. Use it only for headline figures, not table cells.
- Use sentence case. Avoid italic emphasis and negative tracking on small text. Tracked uppercase is allowed only for the vault serial and the "closed" stamp.
```

**(d) Layout numbers.** FIND:

```markdown
- Keep the architecture's left navigation, top bar, and page area. Use a 256px desktop sidebar, a 56px top bar, and 24px page padding.
```

REPLACE:

```markdown
- Keep the architecture's left navigation, top bar, and page area. Use a 240px sticky desktop sidebar, a 56px top bar, and 24px page padding. The app is used on one laptop; design for about 1366 × 768 first.
```

FIND:

```markdown
- Cap the main content width at 1440px.
```

REPLACE:

```markdown
- Cap the main content width at 1360px.
```

(This FIND is the start of a longer line. Replace only these words; keep the rest of the line.)

**(e) Shell and components.** Add these bullets at the end of the `## Shell, widgets, and components` list (just before the blank line and `## Charts`):

```markdown
- The vault (`VaultCard`, or `tt-vault` + `VaultEngraving`) holds one page's key figure: Unlock, Dashboard (net cashflow), Net worth, and the Investments "Portfolio value" chart. Everything else is paper (`tt-paper`).
- Tables and strips separate rows and cells with thin printed rules (`border-rule`, `divide-rule`) rather than boxes.
- A closed month shows a rotated "closed" ink stamp (`tt-stamp`) that lands once (scale 1.6 → 1, 240ms, none with reduced motion).
```

### Step 12.3: `progress.md`

Add one entry at the **top** of the `## Log` list (newest first), in the same style as the other entries:

```markdown
- DATE: **UI revamp "The Mint"** (`D-116`, owner-approved; replaces `D-111`). Followed `docs/ui-revamp-guide.md` Phases 1–12: new `tokens.css` (paper surfaces, vault, banknote figures), glass classes renamed (`tt-paper`, `tt-popover`, `tt-sidebar-surface`, `tt-topbar-surface`), new `ui/guilloche.tsx`, `ui/vault-card.tsx`, `ui/money-figure.tsx`; vaults on Unlock, Dashboard, Net worth and Investments; Dashboard banknote allocation grid and tally strip; closed-month stamp; "Unlabelled" wording on charts (D-059). No API, schema or money-logic changes. **Verified:** `typecheck`, `test` (count), `build`. Next for him: review the screens at laptop size and commit.
```

Replace `(count)` with the real number of passing web tests.

Do **not** tick anything in `docs/implementation-plan.md` unless the owner gives you a task ID.

---

## 14. Credits

This guide was written with two design skills:

- **impeccable** by Paul Bakaus, https://impeccable.style, Apache-2.0 licence.
- **unslop** by Damir Sokolovsky, CC BY 4.0 licence.

Neither is a runtime dependency. Nothing from them is copied into the app.

