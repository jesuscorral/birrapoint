# Feature Specification: Remove the .xlsx beer entry import

**Feature Branch**: `feature/180-remove-beer-import`

**Created**: 2026-12-29

**Status**: Approved

**Input**: GitHub issue #180, child of #178. Brewers register their own beers (#120), so the `.xlsx` import by the organizer is removed, with its correction screen and its stored data. The wizard step that held it becomes the list of registered beers.

**Depends on**: #120, #124, #125, #130 and #179 (merged).

## Clarifications

### Session 2026-12-29

- Q: Does the beers step also show the public link, to share it with brewers? → A: Yes, as the judges step does: the link with "Copiar enlace" while the competition is published, and the list below. In a draft it explains that brewers can register once the competition is published.
- Q: What happens to participants without an account, left by an old import? → A: As with judges (FR-329), the upgrade stops with a clear message that asks to reset the database. Every beer belongs to an account.

## User Scenarios & Testing *(mandatory)*

### User Story 77 - See the registered beers and share the link (Priority: P1)

The organizer opens the beers step of the wizard, copies the public link to send it to brewers, and sees which beers are registered.

**Why this priority**: Without the import, it is where the organizer learns how beers arrive and checks which ones they have.

**Independent Test**: Publish a competition, copy the link from the beers step, register two beers with it as a brewer, and see both in the list.

**Acceptance Scenarios**:

1. **Given** a published competition, **When** the organizer opens the beers step, **Then** they see its public link, a button to copy it and the registered beers, and no file upload.
2. **Given** the link, **When** the organizer presses "Copiar enlace", **Then** it is copied and this is announced. If the browser refuses, the link can still be selected and copied by hand.
3. **Given** registered beers, **When** the organizer looks at the list, **Then** each one shows its blind code, name, category and style, with the total, and nothing in it can be changed.
4. **Given** beers waiting for payment, expired or withdrawn, **When** the organizer looks at the list, **Then** they are not in it.
5. **Given** a draft, **When** the organizer opens the step, **Then** it explains that brewers can register once the competition is published, and they can continue to the next step.
6. **Given** a competition in evaluation or finished, **When** the organizer opens the step, **Then** they see the list without the link.

---

### User Story 78 - Nothing left of the import (Priority: P1)

A beer enters a competition only when a brewer registers it from their account.

**Why this priority**: Every path left open keeps a second set of validation rules, participants without an account and data that brewers never confirmed.

**Independent Test**: Look for the removed screens and operations, and run a whole competition with beers that brewers registered.

**Acceptance Scenarios**:

1. **Given** an organizer, **When** they call a removed operation, **Then** it does not exist.
2. **Given** a whole competition, **When** brewers register beers, judges evaluate them and the results are sent, **Then** it works as before.
3. **Given** a brewer who registers a beer, **When** a field is missing, too long, or the style is not allowed in the category, **Then** it is refused as before.
4. **Given** an empty database, **When** the application starts, **Then** it is created without the removed data.

### Edge Cases

- **A database with participants that have no account**: the upgrade stops before changing anything and says how to reset it.
- **An import left half done in an existing database**: it is deleted with the rest of the import data. It never became beers.
- **The list cannot be loaded**: the step says so and does not show an empty list as if there were no beers.
- **A beer arrives after registration closes**: the organizer cannot add it by hand. They extend the registration end date, as with judges.
- **Someone who judges and registers a beer**: the conflict is found by account, as today; collaborators are still compared by email.
- **A seated judge who becomes the owner of a beer of their table**: it can no longer happen, because it needed beers imported without an account. The alert that announced it (from FR-082) is removed. Assembling a table still refuses the conflict (FR-017).
- **Two accounts with the same address in a competition**: the second is refused and never linked to the first.

## Requirements *(mandatory)*

### Functional Requirements

**The beers step**

- **FR-331**: The beers step MUST show the public link of a published competition until the evaluation starts, with an action that copies it and announces the result. In a draft it MUST say that brewers can register once the competition is published.
- **FR-332** *(amended by FR-338: every entry with its status)*: The beers step MUST list the registered beers with blind code, name, category, style and total, read-only and for the organizer only. A failed load MUST be told apart from an empty list.
- **FR-333**: The step MUST count as complete when at least one beer is registered, and MUST never block moving on.

**Removal**

- **FR-334**: The registration by a brewer MUST be the only way to create an entry. Uploading a file, correcting, excluding and revalidating its rows, and consolidating it MUST be removed, with their screens, operations, errors, file format and stored data.
- **FR-335**: Every participant MUST have an account and MUST be recognised only by it. No rule may link a participant to an account by email.
- **FR-336**: The upgrade MUST stop, without changes and with a message that says what to do, if a participant without an account exists. A new or reset database MUST work.
- **FR-337**: What stays MUST behave as before: registration and its limits, payments, "Mis cervezas", tables, conflicts of interest, the Best of Show mark, evaluation and results.

**Retired** (the ids are not reused): User Story 3; FR-009, FR-010, FR-011, FR-054; SC-006; the conflict alert left from FR-082.

**Amended**: FR-005, FR-006 and FR-061 (no import). FR-013 (the blind code is generated at registration). FR-053 (the style must be allowed in the category; checked at registration). FR-060 (no import before the tables step). FR-153 (the smoke journey takes its beers from a brewer). FR-238 (the limits no longer refer to the file). FR-247 and FR-248 (a participant always has an account; only collaborators are compared by email).

### Key Entities

- **Participant**: always tied to an account; created by the brewer's first registration in the competition.
- **Beer entry**: always created by a registration form.
- Removed: beer import and its rows.

## Success Criteria *(mandatory)*

### Measurable Outcomes

- **SC-114**: An organizer gets the link to share in under 10 seconds from the beers step.
- **SC-115**: No screen, operation, error, stored table, setting or dependency of the import remains, checked with a search and with the tests that list endpoints, errors and tables.
- **SC-116**: The complete journeys of the end-to-end suite (tables, order, offline, closing, dashboard, dispatch, discrepancy, removal) pass with beers that brewers registered.
- **SC-117**: The beers step has zero automated accessibility violations.

## Assumptions

- The application is not in production, so no data is migrated and the operations are removed without a deprecation period.
- In a draft, tables can be created but have no beers to seat, because beers arrive after publishing. The same already happens with judges.
- The list shows only registered beers. Brewer, payment status, withdrawn beers, filters and the export belong to #132.
- The spreadsheet library only reads files today. The export of #132 needs to write them, so nothing is kept for it now; the plan confirms it.
- The existing end-to-end tests that got beers from the file are changed on purpose, as the issue asks: their beers are now registered by brewers. What they check stays the same. The tests of the import are deleted.

## Out of Scope

- Entries added by hand by the organizer, the detailed list and the `.xlsx` export (#132), and erasing personal data (#193).
