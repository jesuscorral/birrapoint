# Implementation Plan: Consistent screens and score bars

**Branch**: `feature/136-ui-consistency-score-bars` | **Date**: 2026-12-30 | **Spec**: [spec.md](./spec.md)

## Summary

A shared score bar replaces the number fields of the evaluation sheet and of the discrepancy adjustment. The screens that do not follow the design system move to its tokens and shared components, and three organizer screens are translated. Only the PWA changes.

## Technical Context

**Stack**: Angular 20, Tailwind. **New dependencies**: none. **API, contracts, storage, migrations**: no change. `quickstart.md` gets scenarios 84 to 86.

## Constitution Check

| Gate | Status |
|---|---|
| TDD | Pass: Jest first, for the bar, the shared components and the style check |
| Offline (R-08, FR-026) | Pass: same form controls and draft; `offline-sync` audit before the PR |
| Anonymity (BR-01) | Pass: no new data on judge screens |
| Scoring (invariant 6) | Pass: maximums and validators stay; the server still validates |
| Accessibility (VIII) | Pass: native range control, 44 px targets, axe |
| Performance (IX) | Pass: no dependency; `build:budget` |

## Decisions

| # | Decision | Reason |
|---|---|---|
| R-136-1 | `bp-score-slider`: a native `input type="range"` that is a form control, in `shared/components/` | Two features use it. The native control brings touch, keyboard and screen reader support, and the existing tests can still fill it by its label "Puntuación" |
| R-136-2 | No score is `null` in the form, as today. The bar is drawn empty with "Sin puntuar", and `aria-valuetext` says so | A range input always has a value, so the control keeps the difference (FR-366) |
| R-136-3 | A tap, Home or the arrow towards 0 on a bar at its start gives a 0 | The browser sends no change event when the value stays the same |
| R-136-4 | `touch-action: pan-y` on the bar | A finger that scrolls the page does not change the score |
| R-136-5 | A draft score out of range is loaded as not scored | The bar cannot show it, and the sheet could not be sent |
| R-136-6 | New `bp-badge`; `bp-confirm-dialog` gets a busy state and `bp-button` an `aria-disabled` state | They replace five copies of the same styles. "Cerrar mesa" must keep focus while it explains itself (FR-178) |
| R-136-7 | New tokens for the text and border of alerts, the backdrop of dialogs and text on copper | The same fixed values are repeated in more than ten files |
| R-136-8 | The check of FR-372 is a Jest test that reads the components. Exceptions are a short list with its reason (the drawing of the welcome page) | It runs in the existing gate, locally and in CI |
| R-136-9 | One map of competition and table states to Spanish in `shared/`, used by organizer and judge screens | Judges also see the raw English state in their list |

## Change to the approved spec

FR-371 asked for every text in Spanish. The tables board and the messages of the API are also in English, and changing them would make this change much bigger. The user agreed to leave both for an issue of their own.

## Approach

1. **Shared**: tokens in `styles.css`; `bp-score-slider`, `bp-badge`, changes to `bp-button` and `bp-confirm-dialog`; state labels.
2. **Judge**: `evaluation-sheet`, `discrepancy-alert`, `judge-table-order`, `judge-tables-list`, `style-reference-panel`.
3. **Organizer**: `organizer-dashboard`, `competition-monitor`, `results-dispatch` (look and texts).
4. **Fixed colours only**: wizard and four of its steps, `user-settings`, `beer-token`, `judge-seat`, `table-board`, `table-detail-modal`, `bp-alert`, `bp-input`, `bp-textarea`, `bp-topbar`, `keycloak-handoff`, `welcome`.

**Who**: the main session implements everything; `docs-keeper` updates `design-system.md` and the living doc; `senior-code-reviewer` reviews. No ADR.

## Test strategy

- **Jest, first and failing**: the bar (not scored, 0 by tap and by key, range, screen reader text, disabled), sheet and discrepancy with it, draft out of range, shared components, translated texts, the style check.
- **E2E**: one new `us84-judge-screens.spec.ts` for US84 and US85, in one walk on a phone: score by keyboard and touch, a 0, a section not scored, the draft after a reload (without connection: `us7-offline`), 360 px without sideways scroll, targets of 44 px, axe.
- **By eye**: every judge screen at 360, 768 and 1280 px, and the three organizer screens at 1280 px, with captures before and after.
- **SC-127** is measured once and the result goes in the PR.
- The complete E2E suite runs once before the PR, because texts used by most specs change.

## Changes to existing E2E files (they need your permission)

Only the literal texts change: button and dialog names, and state names. No step or check is removed.

Up to 23 files: `a11y/routes.a11y`, `paid-competition-journey`, `support/judges`, `support/organizer-wizard`, and the specs `us1`, `us7` to `us13`, `us45`, `us46`, `us49`, `us54`, `us57`, `us60`, `us62`, `us68`, `us72`, `us75` and `us77`. For example, "Start evaluation" becomes "Iniciar evaluación" and "InEvaluation" becomes "En evaluación".

The user runs once a script with the exact replacements and can read the difference before the commit.

## Risks

- **A range bar is less precise than typing**, above all Flavor (0 to 20) on a phone: about 14 px per point at 360 px. The large score next to the bar and the arrow keys help; checked by hand on a phone size.
- **Many files change at once.** The changes of look are separate commits from the bar and from the translation.
