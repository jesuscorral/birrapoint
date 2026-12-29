# Feature Specification: Judge applications

**Feature Branch**: `feature/170-judge-applications`

**Created**: 2026-12-25

**Status**: Approved

**Input**: GitHub issue #170, child of #178. Judges apply by themselves from the public page of a competition, and the organizer accepts or rejects them, instead of the organizer creating their accounts.

**Depends on**: #171 and #119 (merged); ADR-0050 (it lives in Organization) and ADR-0051 (account profile with a copy per competition).

**In parallel with**: #120. This issue is merged first. It changes when an entry is not valid for Best of Show; #120 then makes the comparison by account instead of email.

## Clarifications

### Session 2026-12-25

- Q: May a judge apply again to the same competition? → A: Only after withdrawing, while registration is open. A rejection can be changed only by the organizer.

## User Scenarios & Testing *(mandatory)*

### User Story 54 - Apply as a judge (Priority: P1)

A person who pressed "Inscribirme como juez" fills in their judge data and sends the application. In a later competition the form is already filled in.

**Why this priority**: Without applications there is nothing to accept.

**Independent Test**: Apply to one competition, then open the form of another.

**Acceptance Scenarios**:

1. **Given** a judge and a competition with registration open, **When** they send the form, **Then** the application is pending, and their name and email are those of the account.
2. **Given** a judge who applied before, **When** they open the form of another competition, **Then** it shows their last data, and changing it does not alter the earlier application.
3. **Given** a judge with a pending or decided application, **When** they return to the page, **Then** they see its status instead of the form.
4. **Given** a pending application, **When** the judge withdraws it and confirms, **Then** it is withdrawn and the organizer can no longer accept it. While registration is open the judge can send it again.
5. **Given** registration that is not open to judges, **When** they open the page, **Then** they cannot apply and the reason is shown.

---

### User Story 55 - Choose the judges (Priority: P1)

The organizer reviews the applications of their competition and accepts or rejects each one. The judge gets an email.

**Why this priority**: Only accepted judges can taste.

**Independent Test**: Accept one application and reject another. Only the first judge is offered on the table board.

**Acceptance Scenarios**:

1. **Given** pending applications, **When** the organizer opens the judges step, **Then** they see each applicant's data and status.
2. **Given** a pending application, **When** the organizer accepts it, **Then** the judge is offered on the table board, sees the competition in their workspace and gets an email.
3. **Given** a pending application, **When** the organizer rejects it, **Then** the judge is not offered and gets an email.
4. **Given** an accepted judge who sits at no table, **When** the organizer rejects them, **Then** it is allowed. If they sit at one, it is refused and the table is named.
5. **Given** a rejected application, **When** the organizer changes their mind before the evaluation starts, **Then** they can accept it.
6. **Given** a competition in evaluation or later, **When** the organizer tries any decision, **Then** it is refused.

---

### User Story 56 - Keep Best of Show fair (Priority: P2)

An entry whose owner or collaborator is an accepted judge of the competition is marked as not valid for Best of Show, even if that judge sits at no table.

**Why this priority**: It replaces today's rule, which depends on table seats.

**Independent Test**: Accept a judge who owns an entry, check the mark, then reject them and check that it is gone.

**Acceptance Scenarios**:

1. **Given** an entry of a person who applied, **When** they are accepted, **Then** the entry is marked.
2. **Given** a marked entry, **When** its judge is moved back to rejected, **Then** the mark is removed unless another accepted judge owns or collaborated on it.
3. **Given** an accepted judge, **When** an entry of theirs is added later, **Then** it is marked.

### Edge Cases

- **Two applications sent at once by the same person**: one is stored and the other gets a conflict.
- **The judge withdraws while the organizer accepts**: the first one wins and the other sees the current status.
- **The organizer seats a judge while rejecting them**: a rejected judge never stays seated.
- **The evaluation starts with pending applications**: they stay pending and can no longer be accepted; the judge sees that the selection is closed.
- **The decision email cannot be delivered**: the decision stands and the email is retried.
- **A judge added by the organizer the old way applies too**: see Assumptions.

## Requirements *(mandatory)*

### Functional Requirements

**Applying**

- **FR-215**: A signed-in judge MUST be able to apply to a published competition while its registration is open or full (FR-189), with BJCP rank, BJCP ID, preferred category and preferences, all optional. Name and email MUST come from the account.
- **FR-216**: The data MUST be kept on the judge's account, pre-fill the next form, and be copied to each application. Changing the account data MUST NOT change earlier applications.
- **FR-217**: There MUST be at most one application per account and competition. A second one MUST be refused with a conflict, except that a withdrawn application MAY be sent again while registration is open; it becomes pending with the new data. A rejected judge MUST NOT be able to apply again.
- **FR-218**: Judges MUST see all their applications with their status: pending, accepted, rejected or withdrawn.
- **FR-219**: A judge MUST be able to withdraw a pending application, and only that one.

**Deciding**

- **FR-220**: The organizer MUST see the applications of their own competitions with the judge's data, and accept or reject each one until the competition enters evaluation, also after registration closes. Afterwards every decision MUST be refused.
- **FR-221**: A decision MAY be changed, but an accepted judge who sits at a table MUST NOT be rejected.
- **FR-222**: Each decision MUST send the judge one email with the competition and the result, and MUST be recorded in the audit log.
- **FR-223**: The judges step of the wizard MUST show the applications with their status and actions.

**Judging**

- **FR-224**: Only accepted judges MUST be offered on the table board and see the competition in the judge workspace.
- **FR-225** *(amended by FR-326, FR-328)*: A judge who applied MUST be recognised by their account, never by email and without storing anything on their first visit.
- **FR-226**: An entry MUST be marked as not valid for Best of Show when its owner or any collaborator is an accepted judge of the competition, seated or not. It MUST be recalculated when the selection or the entries change.
- **FR-227**: Judge data MUST be visible only to that judge and to the organizer of the competition.
- **FR-228**: The new screens MUST be in Spanish and meet WCAG 2.1 AA: the judge's for mobile first, the organizer's for desktop first.

**Amended**: FR-018 — the mark depends on being an accepted judge, not on a seat, and the "permanent after the first evaluation" clause goes away because the selection is frozen by then. FR-202 — the judge registration page holds the form.

### Key Entities

- **Judge profile**: one per account; BJCP rank, BJCP ID, preferred category, preferences.
- **Judge application**: one per account and competition; a copy of the profile, status, and the dates it was sent and decided.

## Success Criteria *(mandatory)*

### Measurable Outcomes

- **SC-080**: A returning judge applies to a new competition in under 30 seconds.
- **SC-081**: 100% of the judges offered on the table board are accepted, checked by automated tests.
- **SC-082**: The Best of Show mark is right within 1 second of a decision.
- **SC-083**: The new screens have zero automated accessibility violations.

## Assumptions

- Judges the organizer adds the old way (email list, roster) count as accepted until #179 removes that path, and keep being recognised by email. If such a person applies with the same email, the application is linked to the existing judge and stays accepted. In the opposite order (a pending or rejected application exists and the organizer adds its address), the address is skipped with a notice and the organizer decides on the application; a withdrawn application does not count.
- The organizer gets no email per application; they see them in the wizard.
- There is no limit on the number of judges.

## Out of Scope

- Removing the old registration (#179), allergies (#114), erasing personal data (#193).
