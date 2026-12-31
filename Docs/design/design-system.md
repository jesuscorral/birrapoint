# BirraPoint · Design System

**Version:** 1.0  
**Palette:** Bottle and copper  
**Last updated:** 31 December 2026

---

## Introduction

The BirraPoint design system is a coherent set of visual components, tokens and principles that ensure consistency, accessibility (WCAG 2.1 AA minimum) and scalability across the platform.

The palette deliberately avoids the amber/brown that is standard in beer apps: bottle-glass green captures the identity without being generic, and copper recalls brewing equipment. The bone neutrals are warm but sober.

### Principles

1. **Never rely on colour alone**: states are never communicated by colour only (e.g. success green and brand green are deliberately separated in saturation).
2. **Typography first**: the hierarchy of size, weight and family (Fraunces vs. Inter) matters more than colour.
3. **Tokens, not hard-coded values**: colours, spacing and radius come from `styles.css`. A Jest check enforces it for colours (see [Automated check](#automated-check)).
4. **Accessible by default**: every control has a touch target of ≥44 px; all text passes WCAG AA (4.5:1 minimum); the focus ring is visible, 3 px, with sufficient contrast.

---

## Source of truth

`src/Birrapoint.Web/src/styles.css` is the source of truth: `--color-bp-*` tokens in `@theme` (Tailwind generates `bg-bp-*`, `text-bp-*`, `border-bp-*`, `ring-bp-*`), `--spacing-*` and `--radius-full` in `:root`, and the global `.sr-only` class. This document lists the values defined there. Contrast ratios are WCAG 2.1 relative-luminance ratios computed from those hex values.

---

## Colour palette

Only the steps listed exist; other steps (e.g. `verde-200`) are not defined.

### Bottle green (verde) — brand and secondary actions

| Token | Hex | RGB | Use | Contrast |
|---|---|---|---|---|
| verde-50 | `#EAF2EE` | 234, 242, 238 | Soft background, hover (secondary button hover) | — |
| verde-100 | `#DFECE5` | 223, 236, 229 | Subtle fill | — |
| verde-400 | `#6FAE91` | 111, 174, 145 | Hover border | — |
| verde-500 | `#3F8768` | 63, 135, 104 | Mid accent | 4.31:1 on white |
| verde-600 | `#2E6B57` | 46, 107, 87 | Secondary button text, brand green | 6.26:1 on white; 5.89:1 on hueso-50 |
| verde-800 | `#17352A` | 23, 53, 42 | Darkest green (dark surfaces) | 12.73:1 with text-on-dark |

### Copper (cobre) — action

| Token | Hex | RGB | Use | Contrast |
|---|---|---|---|---|
| cobre-50 | `#FBF3EC` | 251, 243, 236 | Card background, hover | — |
| cobre-100 | `#F5E0CD` | 245, 224, 205 | Badge, tag, input focus ring | — |
| cobre-300 | `#E2A277` | 226, 162, 119 | Accent on dark green | 6.12:1 on verde-800 |
| cobre-400 | `#D4915F` | 212, 145, 95 | Gradient | — |
| cobre-500 | `#D07A4C` | 208, 122, 76 | Brand copper; decorative / large elements only | 3.20:1 on white |
| cobre-600 | `#B85C33` | 184, 92, 51 | **Primary button**, links | 4.55:1 on white |
| cobre-700 | `#9A4B27` | 154, 75, 39 | Primary button hover / active | 6.16:1 on white |
| cobre-800 | `#6F3318` | 111, 51, 24 | Text on cobre-100 ("full" state of the public pages) | 7.60:1 on cobre-100 |

### Bone neutrals (hueso) — backgrounds

| Token | Hex | RGB | Use |
|---|---|---|---|
| hueso-50 | `#FAF8F3` | 250, 248, 243 | **Page background** |
| hueso-100 | `#F2EDE4` | 242, 237, 228 | Sunken background (disabled inputs, ghost hover) |
| hueso-200 | `#E6DED0` | 230, 222, 208 | Badges, dashboard fills |

### Semantic

**Success (exito)**

| Token | Hex | Contrast |
|---|---|---|
| exito-50 | `#EEF6F0` | — |
| exito-600 | `#2E6B57` | 5.68:1 on exito-50; 5.89:1 on hueso-50 |

**Error / Danger**

| Token | Hex | Contrast |
|---|---|---|
| danger-50 | `#FDF1EF` | — |
| danger-600 | `#A3271F` | 6.63:1 on danger-50; 7.32:1 on white |

**Information (info)**

| Token | Hex | Contrast |
|---|---|---|
| info-50 | `#EEF4F7` | — |
| info-600 | `#2C5F7A` | 6.25:1 on info-50 |

**Warning (aviso)**

| Token | Hex | Contrast |
|---|---|---|
| aviso-50 | `#FDF3E5` | — |
| aviso-500 | `#D9902E` | 2.40:1 on aviso-50 (decorative / large only) |
| aviso-600 | `#B8741C` | 3.44:1 on aviso-50 |

### Alert and badge shades

| Token | Hex | Use | Contrast on its `-50` |
|---|---|---|---|
| danger-200 | `#EFC9C5` | Error alert border | — |
| danger-800 | `#7B1E17` | Error alert text | 9.31:1 |
| exito-200 | `#C6DDD0` | Success alert border | — |
| exito-800 | `#245A3B` | Success alert text | 7.34:1 |
| info-200 | `#C4D8E2` | Info alert border | — |
| info-800 | `#22536B` | Info alert text | 7.51:1 |
| aviso-200 | `#F0D3A8` | Warning border | — |
| aviso-800 | `#7A4A0E` | **Warning text** (aviso-500 and aviso-600 are too light for text) | 6.80:1 |

### Overlays

| Token | Value | Use |
|---|---|---|
| backdrop | `rgba(4, 23, 18, 0.45)` | Behind a dialog |
| focus-halo | `rgba(226, 162, 119, 0.2)` | Halo of a focused field |
| focus-halo-danger | `rgba(163, 39, 31, 0.18)` | Same, with an error |
| mark-highlight | `rgba(255, 255, 255, 0.32)` | Top edge of the brand mark |

### Text and surface

| Token | Hex | Use | Contrast on white |
|---|---|---|---|
| **surface** | `#FFFFFF` | Card / input background | — |
| **text** | `#1F2320` | Body, headings | 15.91:1 |
| **text-muted** | `#5B655F` | Subtitles, labels, captions | 6.05:1 |
| **text-subtle** | `#8A8F8A` | Placeholders, hints (below 4.5:1: not for essential text) | 3.29:1 |
| **text-on-dark** | `#FBFAF6` | Text on dark green | 12.73:1 on verde-800 |
| **text-on-action** | `#FFFFFF` | Text on copper actions | 4.55:1 on cobre-600 |
| **border-strong** | `#C7BFAE` | Control border (input, card); below the 3:1 of WCAG 1.4.11 | 1.83:1 |
| **border** | `#E2DDD3` | Decorative divider | 1.35:1 |

---

## Typography

### Families

- **Fraunces** (serif, display): titles, taglines, headings. Weights: 600, 700.
- **Inter** (sans, ui): body, labels, actions. Weights: 400, 500, 600, 700.

Components set the family locally (e.g. `font-family: 'Fraunces', serif;`). No font files or Google Fonts link are loaded globally yet (see Future changes and debt).

### Scale

No custom scale: components use the Tailwind v4 defaults (`text-xs` 12 px ... `text-4xl` 36 px) with weights 400-700 chosen per component.

**Important rule**: inputs must **never** be below the 16 px browser base, to avoid accidental zoom on iOS.

---

## Spacing

Base-4 system, starting at 0.25 rem. Defined as `--spacing-*` custom properties in `styles.css` (the table names them `space-N` for brevity).

| Token | Px | Rem | Use |
|-------|----|----|-----|
| space-1 | 4 | 0.25 | Minimum gap between inline elements |
| space-2 | 8 | 0.5 | Small gap (between icon and text) |
| space-3 | 12 | 0.75 | Standard gap (radio-label, list item) |
| space-4 | 16 | 1 | **Standard padding** (field, button inner) |
| space-5 | 20 | 1.25 | Card padding, gap between fields |
| space-6 | 24 | 1.5 | Section separation |
| space-8 | 32 | 2 | Significant vertical space |
| space-10 | 40 | 2.5 | Panel side padding |
| space-12 | 48 | 3 | Screen top/bottom padding |
| space-16 | 64 | 4 | Maximum space |

---

## Radius and shadow

No custom tokens except `--radius-full` (9999px). Components use Tailwind defaults: `rounded-md` for buttons, inputs and most controls, and `shadow-sm` / `shadow-md` / `shadow-lg` for elevation.

---

## Components

Components are Angular standalone components under `src/Birrapoint.Web/src/app/shared/components/` (exported from `index.ts`). They consume the tokens through Tailwind utilities (`bg-bp-cobre-600`, `text-bp-text`, ...) and scoped component styles. Variants are inputs, not global CSS classes.

| Component | Selector | Main inputs |
|-----------|----------|-------------|
| Button | `bp-button` | `label`, `variant` (`primary`, `secondary`, `ghost`), `size` (`sm`, `md`, `lg`), `type`, `loading`, `disabled`, `ariaDisabled`, `block`, `ariaLabel`; output `clicked` |
| Text input | `bp-input` | `label`, `type`, `placeholder`, `required`, `hint`, `hasError`, `errorMessage`, `min`, `max` |
| Textarea | `bp-textarea` | see component |
| Checkbox | `bp-checkbox` | `checked`, `disabled` |
| Alert | `bp-alert` | `type` (`error`, `info`, `success`), `title`, `role` (`alert`, `status`) |
| Score bar | `bp-score-slider` | `id`, `label`, `max`, `hasError`, `errorMessage`; form control (`number \| null`) |
| Badge | `bp-badge` | `tone` (`neutral`, `success`, `info`, `warning`, `danger`, `accent`); projected text |
| Confirmation dialog | `bp-confirm-dialog` | `heading`, `message`, `confirmLabel`, `busy`; projected content; outputs `confirmed`, `cancelled` |
| Step actions, top bar, public page | `bp-step-actions`, `bp-topbar`, `bp-public-page` | see components |

Pages inside `bp-page-shell` add `PAGE_STYLES` (`core/layout/bp-page-shell/page.styles.ts`) to their `styles` for titles, the back link (`.page-link`) and cards (`.card`).

Competition and table states are shown with the Spanish labels and badge tones of `shared/competitions/state-labels.ts`, never the raw enum value.

### Button

- **Primary**: copper; normal → hover/active = cobre-600 → cobre-700, white text, font-semibold.
- **Secondary**: white background, `bp-border-strong` border, `bp-verde-600` text; hover background `bp-verde-50`, border `bp-verde-400`.
- **Touch target**: min height 44 px.
- **Focus**: 3 px ring with offset 2 (`focus-visible:ring-3 focus-visible:ring-offset-2`).
- **Disabled**: reduced opacity, no pointer events. `loading` shows a spinner and sets `aria-busy`; the spinner slows under `prefers-reduced-motion`.
- **`ariaDisabled`**: looks and is announced as disabled but keeps focus and clicks, so the screen can explain why the action is not possible yet (e.g. "Cerrar mesa").

```html
<bp-button label="Entrar" variant="primary" (clicked)="signIn()" />
<bp-button label="Cancelar" variant="secondary" />
```

Pass `ariaLabel` when several buttons share the same visible label (one per list row).

### Input

- Min height 44 px, border `bp-border-strong`, hover border `bp-verde-400`, focus border `bp-cobre-500` with a copper ring.
- Error (`hasError`): danger border and `bp-danger-50` background, plus `errorMessage` text (not colour alone).
- Disabled: `bp-hueso-100` background, `cursor-not-allowed`.

```html
<bp-input label="Correo" type="email" placeholder="tu@club.es" [required]="true" />
```

### Alert

Icon (18 px) + content. Variants: `error` (danger-50 / danger-600), `info` (info-50 / info-600), `success` (exito-50 / exito-600). `role="alert"` by default, `status` for non-urgent messages.

```html
<bp-alert type="error" title="No has podido entrar">Revisa tus datos.</bp-alert>
```

### Checkbox

`bp-checkbox` wraps the native checkbox; the label is associated through `for`/`id`.

### Score bar

`bp-score-slider` enters a section score (FR-364 to FR-367) on a native range input, whole numbers from 0 to `max`.

- Shows the score as `score/max`, with 0 and the maximum under the bar.
- `null` means not scored: it says "Sin puntuar" (also in `aria-valuetext`) and never counts as 0.
- A 0 is given by tapping or clicking the bar at its start, or with Home, Page Down or the left or down arrow.
- `touch-action: pan-y`: scrolling the page over the bar does not score.
- Min height 44 px.

### Badge

State of a row or a card. The text must say the state by itself; the tone only adds to it.

### Confirmation dialog

`role="alertdialog"` over `backdrop`. Focus stays inside and Escape cancels. `busy` disables the confirm button while the action runs.

---

## Texts

### Language

- UI text is Spain Spanish, including accessible names and descriptions. `index.html` declares `lang="es"`.
- Text in another language is its own element with its `lang`, so a screen reader changes voice: the BJCP style guide and technical error details use `lang="en"`.

### Error messages

- Take the message from `core/api/error-messages.ts`: `errorMessage(error)`, or `fieldMessages(error, messages)` for rejected fields. It is chosen by the error type, never by the API text.
- Never show the `title`, `detail` or field texts of an API error.
- A screen may show its own message when it can say more (for example, the names of the open tables).
- A rejected field shows its message next to it. If it has no place on the screen, show a general message.
- A technical detail (a failed email) goes below a Spanish sentence, marked `lang="en"`.
- A new error type in `rest-api.md` needs its message. `src/app/error-texts.spec.ts` (Jest, FR-381) checks this and that no screen shows the API text.

---

## Accessibility

### WCAG 2.1 AA — minimum

- **Text contrast**: all text/background pairs ≥ 4.5:1.
- **Components**: border and fill ≥ 3:1 (WCAG 1.4.11, non-text contrast); `border-strong` currently falls short (see debt).
- **Touch target**: ≥ 44 × 44 px in every direction (WCAG 2.5.5).
- **Visible focus**: 3 px ring, contrast ≥ 3:1 with the background.

### Checklist for new components

- [ ] Every input has a `<label>` with `for/id` or an `aria-label`.
- [ ] States (error, disabled) are not communicated **only** by colour: include an icon, text or attribute change.
- [ ] The focus ring is visible, with sufficient contrast.
- [ ] An icon without text uses `aria-label` or `role="img"` + `<title>`.
- [ ] Alerts use `role="alert"` and titles are `<strong>`.
- [ ] Nothing flashes or changes colour outside the user's control (animations honour `prefers-reduced-motion`).

### Automated check

`src/app/design-system.spec.ts` (Jest, FR-372) fails when any file under `src/app` has a fixed colour (hex, `rgb()`, `hsl()` or a common colour name), or a component has a `<button>` with neither a class nor a rule in its styles. The colour exceptions are listed in the test with their reason: the drawings of the welcome page and the logo, and the palette of the categories.

### Validation

Accessibility is checked with Playwright + axe (`npm run e2e:stack` from `src/Birrapoint.Web/`, specs in `e2e/a11y`). The suite is not yet part of CI.

---

## Using the tokens in Angular

Tokens live in `src/Birrapoint.Web/src/styles.css` (`@theme`); Tailwind generates the matching utilities. Prefer the shared `bp-*` components over raw utilities; use utilities only for layout or one-off overrides.

```html
<!-- Preferred: shared component -->
<bp-button label="Guardar" />

<!-- Override or layout: generated utilities -->
<div class="bg-bp-verde-50 border-bp-border-strong text-bp-text">Content</div>
```

---

## Future changes and debt

1. **Contrast gaps**: `text-subtle` (3.29:1), `border-strong` (1.83:1, below the 3:1 non-text floor) and `cobre-500` (3.20:1) are not safe for essential text or control boundaries; `bp-input` relies on them today.
2. **Fonts**: Fraunces and Inter are referenced per component but not loaded globally (no `<link>`/`@font-face`); decide on self-hosting.
3. **Type scale, radius and shadow** are Tailwind defaults, not project tokens.
4. **Password strength meter** is designed but not implemented.
5. **Logo**: should be an SVG with a monochrome option.
6. **Dark mode**: out of scope for the MVP; if it arrives, invert verde ↔ hueso and keep copper.
7. **Animations**: spring timings pending; everything currently uses `duration-150 ease-out`.
8. **Icon set**: undocumented; plan a 50-icon set with 2 px stroke on a 24×24 box.

---

## Changelog

### v1.0 (July 2026)

- Bottle and copper palette defined.
- Tokens in Tailwind v4 `@theme`.
- Base components: button, input, alert, checkbox.
- Accessibility verified (WCAG AA).
