# Feature Specification: Brewer registers beers

**Feature Branch**: `feature/120-brewer-entries`

**Created**: 2026-12-25

**Status**: Approved

**Input**: GitHub issue #120, child of #178. Brewers register their own beers from the public page of a competition, instead of the organizer importing a spreadsheet. Only free competitions; payment is #124.

**Depends on**: #171 and #119 (merged); ADR-0050 (it lives in Organization) and ADR-0051 (account profile with a copy per competition).

**In parallel with**: #170, which is merged first and sets the rule for Best of Show. This issue makes that rule and the conflict of interest compare accounts.

## Clarifications

### Session 2026-12-25

- Q: May a brewer send more than one form in the same competition? → A: Yes, up to 10 beers in total per brewer and competition.
- Q: Does the form ask for collaborators? → A: Yes, optional emails per beer, so that the conflict of interest covers them. The issue did not ask for it.

## User Scenarios & Testing *(mandatory)*

### User Story 57 - Register beers (Priority: P1)

A person who pressed "Inscribir cervezas" gives their details and one or more beers, accepts the privacy text and gets a confirmation on screen and by email.

**Why this priority**: It is the source of entries that replaces the import.

**Independent Test**: Register two beers in a free competition and see both in the organizer's list, ready for a table.

**Acceptance Scenarios**:

1. **Given** a brewer and a competition with registration open, **When** they send the form with two valid beers and accept the privacy text, **Then** both are registered, each with a blind code the brewer never sees, and they get one email that lists them.
2. **Given** a category, **When** the brewer chooses the style, **Then** only the styles allowed in that category are offered.
3. **Given** missing or wrong data, **When** the brewer sends the form, **Then** nothing is registered, each problem is shown next to its field and what they typed is kept.
4. **Given** a form without the privacy text accepted, **When** it is sent, **Then** it is refused.
5. **Given** fewer free places than beers in the form, **When** it is sent, **Then** none is registered and the brewer is told how many places are left.
6. **Given** a brewer with 8 beers in the competition, **When** they send a form with 3 more, **Then** none is registered and they are told that they can add 2.

---

### User Story 58 - Register again without retyping (Priority: P2)

A brewer who took part before finds their details filled in.

**Why this priority**: It saves time but is not needed for the first entry.

**Independent Test**: Register in one competition, then open the form of another.

**Acceptance Scenarios**:

1. **Given** a brewer who registered before, **When** they open the form of another competition, **Then** their details are filled in and the beers are empty.
2. **Given** they change their details there, **When** they send the form, **Then** the earlier competition keeps the old ones.

---

### User Story 59 - Keep brewers away from their own beers (Priority: P1)

A judge can never be seated at a table with a beer they registered, whatever email they used.

**Why this priority**: It protects the integrity of the competition.

**Independent Test**: Register a beer and be accepted as a judge with the same account, then try to seat that judge with that beer.

**Acceptance Scenarios**:

1. **Given** an account that is both a brewer and a judge of a competition, **When** the organizer seats the judge with one of their own beers, **Then** it is refused as today.
3. **Given** a beer that names a judge's email as collaborator, **When** the organizer seats that judge with it, **Then** it is refused.
2. **Given** the same account with another email since then, **When** the check runs, **Then** the result is the same.

### Edge Cases

- **A collaborator's email is the brewer's own, or repeated**: it is stored once or ignored, without an error.
- **Two brewers compete for the last place**: only one gets it.
- **The registration closes or the organizer changes a category while the form is open**: the form is refused with the reason, and what was typed is kept.
- **The form is sent twice** (double press, or a retry after losing the connection): the beers are registered once.
- **The email cannot be delivered**: the registration stands and the email is retried.
- **A brewer already imported by the organizer with the same email**: see Assumptions.
- **A competition with a price** does not exist yet; #124 adds it.

## Requirements *(mandatory)*

### Functional Requirements

**Form**

- **FR-235**: A signed-in brewer MUST be able to register beers in a published competition while its registration is open (FR-189).
- **FR-236**: The form MUST ask once for the full name (required) and, optionally, ACCE member number, date of birth and phone. The email MUST come from the account.
- **FR-237**: One form MUST take from 1 to 10 beers. Each needs a name, a competition category, a BJCP style allowed in it and the alcohol content; brewing date, bottling date, malts, hops, yeast, other ingredients, instructions and the emails of collaborators are optional. A brewer MAY send more forms, up to 10 beers in total per competition.
- **FR-238** *(amended by FR-334)*: The limits MUST be defined once and applied by both the form and the server.
- **FR-239**: The brewer MUST accept the privacy text. The moment and the version of the text MUST be stored.

**Registering**

- **FR-240**: Either all the beers of a form are registered or none.
- **FR-241**: The entry limit MUST NOT be exceeded, even with simultaneous forms.
- **FR-242**: Each beer MUST become an ordinary entry with a new blind code, so that tables, judging and results work unchanged.
- **FR-243**: Sending the same form again MUST NOT register the beers twice.
- **FR-244**: The brewer MUST get one confirmation email that lists the registered beers.
- **FR-245**: Neither the answers nor the email MAY contain blind codes. No judge may receive brewer data or the beer name.

**Categories**

- **FR-250**: Changing the categories of a competition MUST keep the beers already registered. Removing a category or a style that has beers MUST be refused, naming it.

**Account**

- **FR-246**: The brewer's details MUST be kept on the account, pre-fill the next form and be copied to each competition. Changing them MUST NOT change other competitions.
- **FR-247** *(amended by FR-335)*: There MUST be one participant per account and competition.
- **FR-248** *(amended by FR-335)*: Conflict of interest (FR-017) and Best of Show (FR-226) MUST compare the accounts of the judge and the brewer. Collaborators are compared by email.
- **FR-249**: The form MUST be in Spanish, for mobile first, and meet WCAG 2.1 AA.

**Amended**: FR-202 — the beer registration page holds the form.

### Key Entities

- **Brewer profile**: one per account; full name, ACCE member number, date of birth, phone.
- **Participant**: gains the account and the consent (moment and version).
- **Beer entry**: gains a status; here only "registered" (ADR-0052).

## Success Criteria *(mandatory)*

### Measurable Outcomes

- **SC-085**: A new brewer registers one beer in under 3 minutes, and a returning one in under 2.
- **SC-086**: With 20 simultaneous forms for the last 5 places, exactly 5 beers are registered.
- **SC-087**: 100% of the answers to brewers and judges are free of blind codes and brewer data respectively, checked by automated tests.
- **SC-088**: The form has zero automated accessibility violations and is usable at 360 px wide.

## Assumptions

- The import stays until #180. If a brewer's email already belongs to an imported participant of that competition, the form links that participant to the account and updates it.
- The privacy text is provisional and versioned. A person must provide the final legal text before production.
- Viewing, editing and withdrawing are #130, so for now a mistake is corrected by the organizer.

## Out of Scope

- Payment (#124), "Mis cervezas" (#130), removing the import (#180), erasing personal data (#193).
