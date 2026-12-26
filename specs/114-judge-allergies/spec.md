# Feature Specification: Judge allergies and intolerances

**Feature Branch**: `feature/114-judge-allergies`

**Created**: 2026-12-25

**Status**: Approved

**Input**: GitHub issue #114, child of #178. The organizer needs to know which judges have an allergy or intolerance before seating them, because a beer can contain gluten, lactose, nuts or sulphites.

**Depends on**: #170 (merged); ADR-0051 (account profile with a copy per competition, allergies as health data).

**In parallel with**: #130, which does not touch judges.

## Clarifications

### Session 2026-12-25

- Q: Free text or a list? → A: The 14 allergens of Regulation (EU) 1169/2011 as a list, plus a short text for any other.
- Q: Is explicit consent asked for? → A: Yes, its own checkbox, only when something is declared. Its moment and the version of the text are stored.
- Q: Can a judge correct them after applying? → A: Yes, from "Mis solicitudes", until the evaluation starts.

## User Scenarios & Testing *(mandatory)*

### User Story 60 - Declare allergies (Priority: P1)

A judge says on the application form which allergens they react to, knowing why it is asked and who will see it, and can correct it later.

**Why this priority**: Without the data there is nothing to show the organizer.

**Independent Test**: Apply declaring gluten and one other, open the form of a second competition, then change the first application.

**Acceptance Scenarios**:

1. **Given** the application form, **When** the judge reads the question, **Then** they see that it is optional, what it is for and that only the organizer of that competition sees the answer.
2. **Given** a judge who declares something, **When** they send the form without accepting the use of that data, **Then** it is refused next to the checkbox and what they typed is kept.
3. **Given** a judge who declares nothing, **When** they send the form, **Then** no consent is asked for.
4. **Given** a judge who declared allergies before, **When** they open the form of another competition, **Then** their answer is filled in and the consent is not.
5. **Given** a pending or accepted application of a competition that is not being evaluated yet, **When** the judge changes or clears their allergies, **Then** the organizer sees the new answer, and the application keeps its status.
6. **Given** a competition whose evaluation has started, **When** the judge opens the application, **Then** they see what they declared and cannot change it there.

---

### User Story 61 - Seat judges knowing their allergies (Priority: P1)

The organizer sees what each judge declared when choosing judges and when building the tables.

**Why this priority**: It is the purpose of the question.

**Independent Test**: With a judge who declared gluten and another who declared nothing, open the applications review and the table board.

**Acceptance Scenarios**:

1. **Given** an application with allergies, **When** the organizer reviews it, **Then** they see the list and the other text.
2. **Given** the table board, **When** a judge declared something, **Then** the organizer can tell it, seated or not, and read what it is without leaving the board, also with the keyboard.
3. **Given** a judge, **When** they see their table or its other judges, **Then** nothing says that anyone declared an allergy.

### Edge Cases

- **Only the other text is filled in**: it counts as a declaration and needs consent.
- **The judge clears everything**: the consent record of that answer is removed with it.
- **A judge the organizer added the old way, without an application**: nothing is known about them. The board shows no mark, which does not mean that they have no allergies.
- **The judge corrects their allergies while seated**: the seat stays and the board shows the new answer the next time it is loaded.
- **A withdrawn or rejected application**: it cannot be corrected, and the organizer no longer sees its answer. A withdrawn one takes the new answer when it is sent again.
- **The text of the consent changes while the form is open**: the form is refused and asks the judge to read it again.

## Requirements *(mandatory)*

### Functional Requirements

**Declaring**

- **FR-251**: The judge application form MUST offer an optional question "Alergias e intolerancias" with the 14 allergens of Regulation (EU) 1169/2011, any number of them, and a text of up to 200 characters for others.
- **FR-252**: The question MUST explain why it is asked and who can see the answer.
- **FR-253**: Declaring anything MUST need explicit consent, given in its own checkbox that is never ticked beforehand. The moment and the version of the accepted text MUST be stored with the answer.
- **FR-254**: The answer MUST be kept on the judge's account, pre-fill the next form and be copied to the application, and to the competition's judge when accepted, as the rest of the judge data (FR-216).
- **FR-255**: A judge MUST be able to change or clear the answer of a pending or accepted application until the competition enters evaluation. The change MUST reach that application, its judge and the account, and no other competition.

**Showing**

- **FR-256**: The organizer MUST see the declared allergies of each pending or accepted application in the review of their competition. Those of a withdrawn or rejected one MUST NOT reach the organizer, and the review says that they are not shown. They are shown again if the application is sent again or accepted.
- **FR-257**: The table board MUST mark the judges who declared something, seated or not, and let the organizer read what. The mark MUST NOT depend on colour alone.
- **FR-258**: The screens MUST NOT present the absence of a declaration as the absence of allergies.

**Protecting**

- **FR-259**: Only the judge and the organizer of the competition MUST receive the data. No answer or live message to another judge or brewer MAY contain it, nor hint that it exists.
- **FR-260**: The data MUST NOT be written to application logs, the audit log, emails or messages between modules.
- **FR-261**: The new parts MUST be in Spanish and meet WCAG 2.1 AA: the judge's for mobile first, the organizer's for desktop first.

### Key Entities

- **Allergy declaration**: a set of allergens, another text, and the consent (moment and version). Part of the judge profile, of the application and of the competition's judge.

## Success Criteria *(mandatory)*

### Measurable Outcomes

- **SC-089**: The organizer finds out what any judge declared from the table board in under 5 seconds and without leaving it.
- **SC-090**: 100% of the answers and live messages for other judges and brewers are free of allergy data, checked by automated tests.
- **SC-091**: The changed screens have zero automated accessibility violations.

## Assumptions

- The consent text is provisional and versioned. A person must provide the final legal text before production, together with the one of the beer registration.
- The data stays with past competitions until erasing personal data exists (#193). Until then, a request to withdraw the consent of a finished competition is handled by hand.
- The organizer gets no notice when a judge corrects the answer.

## Out of Scope

- Matching allergens against beers: entries only have free-text ingredients, and most beers contain gluten.
- Asking the judges that the organizer adds the old way (removed by #179), and erasing personal data (#193).
