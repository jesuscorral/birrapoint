# Feature Specification: Remove judge provisioning by the organizer

**Feature Branch**: `feature/179-remove-judge-provisioning`

**Created**: 2026-12-29

**Status**: Approved

**Input**: GitHub issue #179, child of #178. Judges apply by themselves (#170), so the ways in which the organizer created them are removed: the email list, the `.xlsx` roster, the accounts with temporary passwords and the invitations.

**Depends on**: #170 and #171 (merged). ADR-0054 already says that the email path lasts only until this issue.

## Clarifications

### Session 2026-12-29

- Q: How does the organizer find out how to get judges? → A: The judges step shows the public link of the competition with a button to copy it. While the competition is a draft, it explains that judges can apply once it is published.
- Q: How is a judge added after registration closes? → A: By extending the registration end date, which is already possible until the evaluation starts. It reopens beer registration too. Nothing new is built.
- Q: What happens to judges added by email who never signed in and have no account? → A: The upgrade stops with a clear message that asks to reset the database. Nothing is deleted without notice.

## User Scenarios & Testing *(mandatory)*

### User Story 75 - Get judges by sharing the competition (Priority: P1)

The organizer publishes the competition, copies its public link and sends it to the judges they want. The judges step shows only that link and the applications.

**Why this priority**: It is the only way to get judges once the others are gone.

**Independent Test**: Publish a competition, copy the link from the judges step, apply with it as a new judge, accept the application and seat the judge at a table.

**Acceptance Scenarios**:

1. **Given** a published competition, **When** the organizer opens the judges step, **Then** they see its public link, a button to copy it and the applications, and no upload, email list or notification.
2. **Given** the link, **When** the organizer presses "Copiar enlace", **Then** it is copied and this is announced. If the browser refuses, the link can still be selected and copied by hand.
3. **Given** a draft, **When** the organizer opens the judges step, **Then** it explains that judges can apply once the competition is published, and they can continue to the tables step.
4. **Given** a competition in evaluation or finished, **When** the organizer opens the step, **Then** they see the applications and their status, without the link.
5. **Given** registration that has closed before the evaluation starts, **When** the organizer extends its end date, **Then** a new judge can apply.

---

### User Story 76 - Nothing left of the old path (Priority: P1)

Nobody can create a judge, or an account for somebody else, except through an accepted application.

**Why this priority**: Every path left open keeps accounts created by third parties, temporary passwords and rules that depend on emails.

**Independent Test**: Look for the removed screens, operations and emails, and run a whole competition with judges who applied.

**Acceptance Scenarios**:

1. **Given** an organizer, **When** they call a removed operation or open the old judge management address, **Then** it does not exist.
2. **Given** a signed-in judge without an application, **When** they open their workspace, **Then** they see no competition, whatever their email is.
3. **Given** a whole competition, **When** judges apply, are accepted, evaluate and the results are sent, **Then** it works as before.
4. **Given** an empty database, **When** the application starts, **Then** it is created without the removed data.

### Edge Cases

- **A database with judges that have no account**: the upgrade stops before changing anything and says how to reset it.
- **Judges added the old way who did sign in**: they have an account, so they stay and keep working. Having no application, they are not in the list of the judges step but are still offered on the table board.
- **Messages of the old path still waiting in the queue at the upgrade**: they have no effect.
- **A person whose email matches a judge's but whose account is another**: they are never recognised as that judge.

## Requirements *(mandatory)*

### Functional Requirements

**The judges step**

- **FR-324**: The judges step MUST show the public link of a published competition until the evaluation starts, with an action that copies it and announces the result. In a draft it MUST say that judges can apply once the competition is published.
- **FR-325**: The judges step MUST contain only that and the applications (FR-223). It MUST count as complete when at least one judge is accepted, and MUST never block moving on.

**Removal**

- **FR-326**: An accepted application MUST be the only way to create a judge. Registering by email list, importing a roster, correcting a judge's email, notifying judges and resending an invitation MUST be removed, with their screens, operations, messages, emails, limits and stored data.
- **FR-327**: The application MUST NOT create accounts, set passwords or change the email of an account. In Keycloak it only grants roles (FR-196).
- **FR-328**: Every judge MUST have an account, and MUST be recognised only by it. No rule may match a judge without an account by email.
- **FR-329**: The upgrade MUST stop, without changes and with a message that says what to do, if a judge without an account exists. A new or reset database MUST work.
- **FR-330**: What stays MUST behave as before: applications, the table board, conflicts of interest, the Best of Show mark, evaluation and results.

**Retired** (the ids are not reused): User Stories 4 and 14; FR-003, FR-014, FR-015, FR-055 to FR-059, FR-065 and FR-082; in FR-134, FR-140 and FR-141, the parts about invitations and judge accounts.

**Amended**: FR-005 and FR-060 (no judge registration or import; the tables step follows the judges step). FR-153 (the smoke journey takes its judges from applications). FR-225 (no exception for judges the organizer added).

### Key Entities

- **Judge**: always tied to an account; created when an application is accepted.
- Removed: invitation, roster import and its rows.

## Success Criteria *(mandatory)*

### Measurable Outcomes

- **SC-110**: An organizer gets the link to share in under 10 seconds from the judges step.
- **SC-111**: No screen, operation, message, email, stored table or setting of the removed path remains, checked with a search and with the tests that list endpoints, messages and tables.
- **SC-112**: The complete journeys of the end-to-end suite (order, offline, closing, dashboard, dispatch, discrepancy, removal) pass with judges who applied.
- **SC-113**: The judges step has zero automated accessibility violations.

## Assumptions

- The application is not in production, so no data is migrated and the operations are removed without a deprecation period.
- A password change required in Keycloak itself still works, because Keycloak does it. BirraPoint no longer asks for it, so FR-003 is retired.
- Accounts already created with a temporary password are left as they are in Keycloak.
- The existing end-to-end tests that got judges the old way are changed on purpose, as the issue asks: their judges now apply and are accepted. What they check stays the same. The tests of the removed flows are deleted.
- The conflict check of brewers' beers still uses emails where a beer or a collaborator has no account (FR-248). That does not change.

## Out of Scope

- Removing the `.xlsx` import of beers (#180), erasing personal data (#193), and separate registration dates for judges and beers.
