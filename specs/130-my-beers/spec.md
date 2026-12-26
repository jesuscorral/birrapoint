# Feature Specification: Mis cervezas

**Feature Branch**: `feature/130-my-beers`

**Created**: 2026-12-25

**Status**: Approved

**Input**: GitHub issue #130, child of #178. A brewer sees the beers they registered and corrects, adds or withdraws them while there is still time.

**Depends on**: #120 (merged); ADR-0051 and ADR-0052 (states of an entry).

**In parallel with**: #114, which does not touch beers.

## User Scenarios & Testing *(mandatory)*

### User Story 62 - See my beers (Priority: P1)

A brewer opens "Mis cervezas" and finds every beer they registered, by competition, with its status and whether it can still be changed.

**Why this priority**: Today the page is empty and a brewer has no way to check what they sent.

**Independent Test**: Register beers in two competitions and open the page.

**Acceptance Scenarios**:

1. **Given** a brewer with beers in two competitions, **When** they open the page, **Then** they see both competitions with their beers, category, style and status, and no blind code.
2. **Given** a beer that can no longer be changed, **When** they look at it, **Then** they see all its data and the reason.
3. **Given** a brewer without beers, **When** they open the page, **Then** they are told so and offered the published competitions.
4. **Given** a beer of another brewer, **When** they try to reach it, **Then** the answer is the same as for one that does not exist.

---

### User Story 63 - Correct or add a beer (Priority: P1)

A brewer fixes a mistake or adds another beer without asking the organizer.

**Why this priority**: Mistakes are common, and today only the organizer can correct them.

**Independent Test**: Change the style and a collaborator of a beer, then add another from the same page.

**Acceptance Scenarios**:

1. **Given** a beer that can be changed, **When** the brewer edits it with the same form they registered it with, **Then** the change is saved under the same rules and the blind code stays the same.
2. **Given** wrong data, **When** they save, **Then** nothing changes, each problem is shown next to its field and what they typed is kept.
3. **Given** the same beer open in two tabs, **When** the second one saves after the first, **Then** it is refused, nothing is overwritten and the brewer can load the current data.
4. **Given** places left, **When** the brewer adds beers from the page, **Then** they reach the registration form with their details filled in.
5. **Given** a collaborator who is an accepted judge, **When** the brewer adds or removes them, **Then** the Best of Show mark follows.

---

### User Story 64 - Withdraw a beer (Priority: P2)

A brewer who will not send a beer takes it out of the competition.

**Why this priority**: It frees places and avoids waiting for bottles that never arrive, but it is less frequent.

**Independent Test**: Fill a competition, withdraw one beer and register another in its place.

**Acceptance Scenarios**:

1. **Given** a beer that can be changed, **When** the brewer withdraws it and confirms, **Then** it stays on their page as withdrawn and cannot be changed or recovered.
2. **Given** a withdrawn beer, **When** the organizer looks at the entries, builds tables or publishes results, **Then** it is not there, and its place is free.
3. **Given** a beer already at a tasting table, **When** the brewer tries to edit or withdraw it, **Then** it is refused with that reason.

### Edge Cases

- **The organizer seats the beer while the brewer edits or withdraws it**: a beer never ends up both withdrawn and at a table; the one who comes second is told.
- **The registration closes while the form is open**: the change is refused with the reason and what was typed is kept.
- **The competition is full**: beers can still be corrected and withdrawn, not added.
- **The organizer removed the category while the brewer was editing**: the change is refused next to the field.
- **A category that only has withdrawn beers**: the organizer can remove it.
- **All the beers of a brewer are withdrawn**: they can register again, within the limits.
- **Withdraw pressed twice**: the second time changes nothing and is not an error.
- **Beers the organizer imported**: they appear once the brewer's account is linked to them (FR-247), and follow the same rules.

## Requirements *(mandatory)*

### Functional Requirements

**Seeing**

- **FR-262**: "Mis cervezas" MUST list the beers of the signed-in brewer grouped by competition, the most recent first, each with name, category, style, status and whether it can be changed, and if not, why.
- **FR-263**: A brewer MUST be able to see all the data they gave for a beer, also when it can no longer be changed.
- **FR-264**: Brewers MUST reach only the beers of their own account. Any other beer MUST answer as if it did not exist.
- **FR-265**: No answer to a brewer MAY contain a blind code, a table, a judge or the Best of Show mark. Being at a table is told only as "ya está asignada a una mesa".

**Changing**

- **FR-266**: Editing and withdrawing MUST be possible only while the competition is `Active`, its registration window is open and the beer is not at a tasting table. Otherwise it MUST be refused with the reason.
- **FR-267**: Every field of the beer MUST be editable under the rules of the registration (FR-237, FR-238), including the collaborators. The email, the competition and the blind code MUST NOT change.
- **FR-268**: A change based on data that is no longer current MUST be refused without overwriting anything.
- **FR-269**: Beers MUST be added with the registration form (FR-235), within the limits of the competition and the brewer.
- **FR-270**: Changing the collaborators MUST recalculate the Best of Show mark (FR-226). It cannot leave a judge seated with their own beer, because a beer at a table cannot be edited (FR-266).

**Withdrawing**

- **FR-271**: Withdrawing MUST ask for confirmation, saying that it cannot be undone, and MUST be final. The data MUST be kept.
- **FR-272**: A withdrawn beer MUST count neither for the entry limit nor for the brewer's 10 beers, and MUST NOT appear in the organizer's list, tables, judging, results or public counts.
- **FR-273**: A beer MUST never be both withdrawn and at a table, even with simultaneous actions.

**All**

- **FR-274**: Every edit and withdrawal MUST be recorded in the audit log with the brewer as author and without personal data of collaborators.
- **FR-275**: The page MUST be in Spanish, for mobile first, and meet WCAG 2.1 AA.

### Key Entities

- **Beer entry**: its status gains "withdrawn" (ADR-0052); it gains a version for detecting concurrent changes.

## Success Criteria *(mandatory)*

### Measurable Outcomes

- **SC-092**: A brewer corrects a mistake in a registered beer in under one minute from the page.
- **SC-093**: 100% of the attempts to change a beer outside the allowed moment, or of another brewer, are refused, checked by automated tests.
- **SC-094**: With simultaneous attempts to seat and withdraw the same beers, none ends up in both states.
- **SC-095**: The page has zero automated accessibility violations and is usable at 360 px wide.

## Assumptions

- The issue names a "read-only page after the window": the whole page stays available after the competition ends.
- The brewer's own details (name, phone) are changed with the registration form, as today.
- No email is sent when a beer is edited or withdrawn; the page shows the result.
- Until #132, the organizer does not see which beers were withdrawn.

## Out of Scope

- Payment status, paying again and expired entries (#124, #125); the organizer's list of withdrawn beers and the export (#132); erasing personal data (#193); changing the account email.
