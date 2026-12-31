# Implementation Plan: Spanish texts on the tables board and in error messages

**Branch**: `feature/218-spanish-board-errors` | **Date**: 2026-12-30 | **Spec**: [spec.md](./spec.md)

## Summary

One file of the PWA turns any API error into a message in Spanish, and every screen uses it. The tables board and its dialogs are translated, and the page declares Spanish as its language. Only the PWA changes.

## Technical Context

**Stack**: Angular 20. **New dependencies**: none. **API, contracts, storage, migrations**: no change. `quickstart.md` gets scenarios 87 and 88.

## Constitution Check

| Gate | Status |
|---|---|
| TDD | Pass: Jest first, for the messages, each screen and the automated check |
| Offline (R-08) | Pass: the outbox and what it stores do not change |
| Anonymity (BR-01) | Pass: no new data on judge screens; the API text is no longer shown there |
| Accessibility (VIII) | Pass: page language, accessible names in Spanish, axe |
| Contract-first (X) | Pass: the messages are keyed by the closed catalog of `rest-api.md` |

## Decisions

| # | Decision | Reason |
|---|---|---|
| R-218-1 | `core/api/error-messages.ts` with `errorMessage(error: unknown)`. It replaces the `toGenericApiError` and `errorMessage` copies of 12 components | One place (FR-376); it is next to `ApiError`, and every feature can import it |
| R-218-2 | The messages are a `Record` with every type as a key | The compiler already fails when a known type has no message |
| R-218-3 | Order: type, then no connection (`status` 0), then server failure (5xx), then generic. An error that is not an `ApiError` is generic, not "no connection" | A failure inside the application must not blame the connection |
| R-218-4 | `rate-limited` joins the list of types of the PWA. `invalid-webhook-signature` stays out, as an exception of the check | A person can see the first one and never the second |
| R-218-5 | `fieldMessages(error, messages)` returns the message of each rejected field that the screen has, and whether any other was rejected. Names are compared without case and without index | The API sends `name` or `categories[1].name`. Today a rejected field that the step does not have shows nothing at all |
| R-218-6 | The check of FR-381 is a Jest test. It reads the types from `rest-api.md` and looks in the sources for `.detail`, `.title` or the texts of `errors` of an API error. One exception: `core/offline/sync.service.ts`, which stores the text and does not show it | Runs in the existing gate, like the check of FR-372 |
| R-218-7 | The technical detail is a separate element with `lang="en"`, below the sentence in Spanish | A screen reader changes voice (FR-377) |
| R-218-8 | Accessible names of the board: "Cerveza AB12 — ver detalles", "Juez Ada Lovelace — ver detalles" | Same structure as today, so the E2E files change only in the words |

## Approach

1. **Messages**: `error-messages.ts`, the new type and the check, with the screens still to change as pending.
2. **Screens**: `basics-step`, `categories-step`, `details-step`, `competition-monitor`, `organizer-dashboard`, `discrepancy-alert`, `evaluation-sheet`, `style-reference-panel`, `judge-table-order`, `judge-tables-list`, `results-dispatch`, `table-board`. Messages of their own that say more stay.
3. **Board**: `table-board`, `table-detail-modal`, `beer-token`, `judge-seat`, `mesa-card`, `unassigned-column`.
4. **Language**: `index.html` to `es`; the texts of the guide in `style-reference-panel` to `en`; the two `lang="es"` that are no longer needed go away.

**Who**: the main session implements everything; `docs-keeper` updates the living doc and `design-system.md`; `senior-code-reviewer` reviews. No ADR.

## Test strategy

- **Jest, first and failing**: every type has a message; unknown type, no connection, 5xx, 429; rejected fields; the check; the affected screens and the board.
- **E2E**: one new `us87-spanish-errors-board.spec.ts` in one walk: a repeated table name, the board and its dialogs with axe, an API error and a failed email with simulated answers, the page language.
- The complete E2E suite runs once before the PR, because most specs use the board.

## Changes to existing E2E files (they need your permission)

Only the literal texts of the board change. No step or check is removed. 17 files: `a11y/routes.a11y`, `support/board`, `support/organizer-wizard` and the specs `us5` to `us12`, `us13-dashboard`, `us45`, `us54`, `us57`, `us60` and `us79`.

| Today | After |
|---|---|
| Table management | Gestión de mesas |
| Beer … / Judge … — view details | Cerveza … / Juez … — ver detalles |
| New table name / Add table | Nombre de la mesa / Añadir mesa |
| Beer details / Judge details | Detalles de la cerveza / Detalles del juez |
| Assigned table: … | Mesa asignada: … |
| Conflict of interest / … conflicts with: … | Conflicto de interés / … tiene un conflicto con: … |
| 1 entry flagged Not Valid for BOS. | 1 cerveza deja de ser válida para Best of Show (BOS). |
| Dismiss / Close | Descartar / Cerrar |

The user runs once a script with the exact replacements and can read the difference before the commit.

## Risks

- **A message by field is less exact than the text of the API**, because the API does not say which rule failed. The message names the possible reasons.
- **The page language also changes how the browser hyphenates and offers translation.** Checked by eye on the board and a judge screen.
