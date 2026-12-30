# Feature Specification: Erase a judge's or brewer's personal data on request

**Feature Branch**: `feature/193-erase-personal-data`

**Created**: 2026-12-30

**Status**: Approved

**Input**: GitHub issue #193. A person who asks for their personal data to be erased (GDPR art. 17) must have it removed from every place, and today there is no way to do it.

**Depends on**: #114, #120, #125, #130 and #170 (merged).

## Clarifications

### Session 2026-12-30

- Q: What happens when the person takes part in a competition that has not finished? → A: Before the evaluation everything is erased at once: applications and beers are withdrawn and the judge leaves the tables. Once the evaluation has started, or while the results are not sent, the erasure is refused until the competition finishes, and the screen names the competition.
- Q: What happens to the result sheets that name the judge? → A: The stored sheets and the archive are made again without the name, with the same scores and comments. No email is sent again.
- Q: What is erased when the account is also an organizer's? → A: Only the judge and brewer data and roles. The account stays, because its competitions depend on it.

## User Scenarios & Testing *(mandatory)*

### User Story 81 - Erase my data (Priority: P1)

A judge or a brewer opens "Ajustes", reads what will be erased and what stays, confirms, and is signed out. Nothing that identifies them is left.

**Why this priority**: It is the right that the feature exists for. Without it every request is handled by hand, over many tables.

**Independent Test**: With a person who was a judge with allergies in one competition and a brewer in another, erase the data and search the whole database for their name, email, phone and account id.

**Acceptance Scenarios**:

1. **Given** a judge or brewer, **When** they open "Ajustes", **Then** they can ask for the erasure, and the page says what is erased, what stays without their name, that it cannot be undone and that documents and emails already sent cannot be recalled.
2. **Given** that page, **When** they have not typed the confirmation word, **Then** nothing is erased.
3. **Given** a confirmed erasure, **When** it ends, **Then** they are signed out, a page says that it is done, and they can no longer sign in with that account.
4. **Given** a judge who declared allergies, **When** the data is erased, **Then** the allergies and their consent are deleted from the profile, from every application and from every competition.
5. **Given** a person who appears as a collaborator in someone else's beer, **When** their data is erased, **Then** their email is removed from that beer.
6. **Given** an account that is also an organizer's, **When** its data is erased, **Then** the page has said beforehand that the account stays, the judge and brewer data and roles are gone, and its competitions are untouched.
7. **Given** an erased person, **When** they create an account again with the same email, **Then** they start with nothing filled in and nothing linked to the past.

---

### User Story 82 - Erase while I take part in a competition (Priority: P1)

A person who takes part in a competition that has not finished learns whether they can erase their data now, and what happens to their participation.

**Why this priority**: Erasing somebody in the middle of an evaluation would spoil the results of others. Erasing them before it is normal and must work.

**Independent Test**: Try the erasure with a person who takes part in a competition in each state.

**Acceptance Scenarios**:

1. **Given** a competition whose evaluation has not started, **When** a judge erases their data, **Then** their application is withdrawn, they leave the tables, and beers that were not valid for Best of Show only because of them are valid again.
2. **Given** the same, **When** a brewer erases their data, **Then** their beers are withdrawn, leave the tables and free their places, and a payment that was not completed is cancelled.
3. **Given** beers already paid, **When** the brewer is about to confirm, **Then** the page warns that the money is not returned automatically.
4. **Given** a competition in evaluation where the person is an accepted judge or has a registered beer, **When** they ask for the erasure, **Then** it is refused, nothing changes, and the page names the competition and says to come back when it finishes.
5. **Given** a finished competition whose results are still being produced or sent, **When** the person asks for it, **Then** it is refused in the same way.
6. **Given** a competition in evaluation where their application was rejected or withdrawn, or all their beers were, **When** they ask for the erasure, **Then** that competition does not prevent it.

---

### User Story 83 - Keep the competition valid without the person (Priority: P2)

The organizer still has the scores, results and payments of a competition after one of its people is erased.

**Why this priority**: The erasure must not damage what belongs to others, but the person's own right comes first.

**Independent Test**: In a finished competition erase one of its judges and one of its brewers, then review the monitor, the entries list, the file, the sheets and the archive.

**Acceptance Scenarios**:

1. **Given** a finished competition, **When** one of its judges is erased, **Then** every score, comment, total and mean stays the same, and the judge appears as "Juez anónimo" everywhere.
2. **Given** the same, **When** the sheets and the archive are downloaded afterwards, **Then** they no longer have the judge's name, and no email was sent because of it.
3. **Given** a finished competition, **When** one of its brewers is erased, **Then** their beers keep blind code, category, style, scores and payment status, and appear as from "Participante eliminado" without name, email or any other detail.
4. **Given** a payment of the erased brewer, **When** the organizer opens the list or the file, **Then** amount, date and reference are there, so that it can still be found and returned in Stripe.
5. **Given** an erasure, **When** the audit log is reviewed, **Then** it says that an erasure happened and when, and nothing in it identifies the person.

### Edge Cases

- **The account cannot be deleted at that moment**: the rest of the data is erased at once and the deletion of the account is tried again until it works. Meanwhile the account cannot be used to enter new data.
- **The erasure fails halfway**: nothing is erased, the page says so and the person can try again.
- **A competition starts its evaluation while the person confirms**: either the erasure goes first and they are out, or it is refused. Never a judge half removed.
- **A payment arrives after the brewer was erased**: it is left to be returned, and only the organizer is told.
- **The payment page cannot be closed**: the erasure is refused, as cancelling is today, and can be tried again.
- **The results could not be sent and nothing is trying any more**: the competition does not prevent the erasure, and that pending email is dropped.
- **Several erased people in one competition**: each keeps a separate, anonymous identity, so scores do not mix.
- **The result sheets cannot be made again at once**: it is tried again until it works; until then the old sheets are not offered.
- **Data stored on the person's device**: drafts and unsent evaluations are deleted from the device used.
- **Another open session of the person**: it gets no data back and cannot create any.

## Requirements *(mandatory)*

### Functional Requirements

**Asking for it**

- **FR-346**: A person with the judge or brewer role MUST be able to erase their personal data from "Ajustes". An account with neither role MUST NOT be offered it.
- **FR-347**: Before confirming, the page MUST say what is erased, what stays without identifying them, what happens to each competition that has not finished, that it cannot be undone and that what was already sent or downloaded cannot be recalled. It MUST warn about paid beers and about an account that stays.
- **FR-348**: The erasure MUST need an explicit confirmation: typing a given word and pressing a button. Only the person can ask for their own.

**What is erased**

- **FR-349**: The erasure MUST delete the judge and brewer profiles, and remove from every competition the person's name, email, phone, date of birth, ACCE member number, BJCP ID and rank, preferences and account id.
- **FR-350**: Allergies and their consent MUST be deleted from every place, never replaced or hidden.
- **FR-351**: The names, ingredients and instructions of the person's beers and the emails of their collaborators MUST be deleted, and also the person's email wherever they are a collaborator.
- **FR-352**: The Keycloak account MUST be deleted, unless it has the organizer role. In that case only the judge and brewer roles MUST be removed.
- **FR-353**: If the account cannot be deleted at once, it MUST be tried again until it is. From the confirmation on, that account MUST NOT create new data, unless it is an organizer's that stays.
- **FR-354**: The data in our database MUST be erased completely or not at all.

**Competitions that have not finished**

- **FR-355**: The erasure MUST be refused, without any change and naming each competition, while the person is an accepted judge or has a registered beer in a competition in evaluation, or in a finished one whose results are still being produced or sent.
- **FR-356**: In a competition that has not reached the evaluation, the erasure MUST withdraw the person's applications and beers, remove the judge and the beers from the tables, cancel payments not completed, free the places and recalculate Best of Show.

**What stays**

- **FR-357**: Scores, comments, totals, means, discrepancies, table order and closing MUST NOT change. An erased judge MUST appear as "Juez anónimo", and an erased brewer as "Participante eliminado", in every screen, file and document.
- **FR-358**: Payments MUST keep amount, currency, dates, status and provider reference, and nothing that identifies the brewer.
- **FR-359**: The stored result sheets with the judge's name, and the archives that contain them, MUST be made again without it. Until then they MUST NOT be offered. No email MUST be sent.
- **FR-360**: The audit log MUST record each erasure without the erased data. In the earlier records of the person the account id MUST be replaced by an anonymous one. No record is deleted. When the account stays because it is an organizer's, its records keep the id.

**Privacy and documentation**

- **FR-361**: No message, log or realtime event caused by the erasure may contain the erased data.
- **FR-362**: The deployment guides MUST say how long backups keep the data and what to do about erasures after restoring one.
- **FR-363**: The privacy text of the beer form, and the consent text of the allergies, MUST say that the person can erase their data from "Ajustes".

### Key Entities

- **Erasure**: the fact that an account was erased and when, with an anonymous id. It never has the erased data.
- **Anonymous judge or participant**: the row that a competition keeps so that scores and beers stay linked, without anything of the person.

## Success Criteria *(mandatory)*

- **SC-122**: After an erasure, a search of every table for the person's name, email, phone, BJCP ID, ACCE number, allergies and account id finds nothing.
- **SC-123**: Every score, total and mean of a finished competition is the same before and after erasing one of its judges and one of its brewers.
- **SC-124**: A person completes the erasure in under a minute from "Ajustes", with the keyboard alone, and the pages pass WCAG 2.1 AA.
- **SC-125**: The result sheets and archives without the name are available in under 5 minutes for a competition of 100 beers.
- **SC-126**: In 100% of the attempts during an evaluation nothing changes.

## Assumptions

- **It is immediate**: no waiting period and no way back. The typed word protects from a mistake. A person who comes back creates a new account.
- **No confirmation email**: the page says that it is done. An email would need the erased address.
- **Beer texts**: they are deleted because a name or an instruction can identify the brewer. Category, style, blind code and alcohol stay.
- **Judges' comments stay**: they are part of the results. A judge who signed inside a comment is not detected.
- **Payment records** are kept for the organizer's accounting. The brewer's card and receipt data are in Stripe, under the organizer's account, and BirraPoint does not erase them. The page says so.
- **Emails, sheets and files already sent or downloaded** are outside our reach.
- **Backups** keep the data until they expire (the point-in-time recovery window of the database).
- **The privacy and consent texts are provisional**: this feature changes a sentence and their version. The final legal text is still pending, and so is a legal review of what is kept.

## Out of Scope

- Erasing an organizer's account or competitions, and exporting one's own data (GDPR art. 20).
- An organizer or an administrator erasing somebody else.
- Erasing old data automatically after some time.
- Erasing data in Stripe.
