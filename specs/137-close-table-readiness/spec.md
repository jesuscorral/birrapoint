# Feature Specification: Close-table readiness for judges

**Feature Branch**: `feature/137-close-table-readiness`

**Created**: 2026-12-21

**Status**: Draft. Written and implemented without the usual two stops, at the user's request to work unattended; approval happens on the PR.

**Input**: GitHub issue #137. A judge who tries to close a table while other judges still have samples to evaluate gets a `409`, but the error is rendered above the sample list, off screen on a phone, so the click looks like a no-op. The button must stay disabled until every precondition holds and must explain why.

**Baseline**: the specs up to `specs/168-protect-e2e-specs/` (last ids User Story 44, FR-175, SC-063). Ids continue that sequence.

## Clarifications

### Session 2026-12-21 (decided without the user, to be confirmed on the PR)

- Q: Which live signal tells a judge that another judge submitted? → A: A new table-group event, `TableProgressChanged` `{ tableId }`. It says that something changed, not who submitted or which sample. The client re-fetches.
- Q: The close command accepts a table with no fixed order if it has no missing evaluations (no samples, or no active judges). Must readiness say "order not fixed" then? → A: No. Readiness never disagrees with the close command, and the close rules do not change. `order-not-fixed` is reported only together with `evaluations-incomplete`, as its cause.
- Q: When is the button visible? → A: Whenever the table is open and has samples, also before the order is fixed.
- Q: What if readiness cannot be loaded (offline, server error)? → A: The button stays disabled. Activating it says that the state could not be checked and tries again.

## User Scenarios & Testing *(mandatory)*

### User Story 45 - Know why the table cannot be closed (Priority: P1)

As a judge, I see "Cerrar mesa" disabled until the table can really be closed, and tapping it tells me, next to the button, what is missing.

**Independent Test**: Two judges, one table. Judge A finishes and judge B does not. A taps the disabled button and reads the blind codes still missing. B finishes, and A's button becomes enabled without a reload.

**Acceptance Scenarios**:

1. **Given** another active judge has not evaluated samples A03 and A07, **When** I tap "Cerrar mesa", **Then** no confirmation opens, and an alert next to the button names A03 and A07.
2. **Given** an open discrepancy on A05, **When** I tap it, **Then** the alert names A05 and links to "Resolver discrepancias".
3. **Given** several reasons, **When** I tap it, **Then** the alert lists all of them.
4. **Given** the last missing evaluation is submitted by another judge, **When** the event arrives, **Then** the button becomes enabled without a reload.
5. **Given** the button is enabled but the state changed meanwhile, **When** I confirm and the server answers `409`, **Then** its message appears next to the button.
6. **Given** a keyboard or a screen reader, **When** I reach the disabled button, **Then** it has focus, announces itself as disabled, and Enter or Space shows the reasons.

### Edge Cases

- A judge without an active seat at the table gets a plain `404`, like the other endpoints of the workspace.
- A closed table answers `canClose: false` with `table-closed`; the screen already shows it as closed.
- The hub reconnects: events may have been missed, so readiness is fetched again.

## Requirements *(mandatory)*

- **FR-176**: `GET /me/tables/{tableId}/close-readiness` MUST return `{ canClose, reasons: [{ code, blindCodes }] }` to an active judge of the table, computed by the same domain rule as the close command. `canClose` is true exactly when the close command would succeed on the same data.
- **FR-177**: The response and the event MUST carry blind codes only: no entrant fields and no judge identity (FR-019).
- **FR-178**: The judge table screen MUST show "Cerrar mesa" while the table is open and has samples, with `aria-disabled="true"` (focusable and clickable) unless `canClose` is true. Activating it while disabled MUST show a `role="alert"` next to the button with every reason, and MUST NOT open the confirmation.
- **FR-179**: Readiness MUST be fetched again on `TableProgressChanged`, `DiscrepancyRaised`, `DiscrepancyResolved`, `JudgeRemoved`, `TableOrderFixed` and hub reconnection.
- **FR-180**: The API MUST push `TableProgressChanged` `{ tableId }` to `table:{tableId}` after an evaluation submission commits.
- **FR-181**: A `409` from the close command MUST be shown next to the button.

The close rules (FR-032, FR-033) do not change.

## Success Criteria *(mandatory)*

- **SC-064**: In every tested state (missing evaluations, open discrepancy, both, order not fixed, closed, ready), readiness and the close command agree.
- **SC-065**: Another judge's last submission enables the button in 1 s or less without a reload.
- **SC-066**: axe reports no violation on the judge table screen with the button disabled and the reasons shown.

## Assumptions

- Judges added to a table during evaluation do not trigger a refresh. The `409` covers that race.
- Per-judge progress for the organizer is a separate issue.
