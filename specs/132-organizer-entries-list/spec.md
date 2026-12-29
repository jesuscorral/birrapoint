# Feature Specification: Organizer entries list with payment status and .xlsx export

**Feature Branch**: `feature/132-organizer-entries-list`

**Created**: 2026-12-29

**Status**: Approved

**Input**: GitHub issue #132, child of #178. Organizers need to see the entries with who has paid and which beers were withdrawn, and export that list.

**Depends on**: #125, #130 and #180 (merged).

## Clarifications

### Session 2026-12-29

- Q: Which beers does the list show? → A: All of them, with filters: also the expired ones, and "to be refunded" as a payment status of its own.
- Q: Does the blind code go in the file, next to the brewer? → A: Yes, in the list and in the file. It is used to label the bottles.
- Q: With filters on, what is exported? → A: Always every entry. The file carries the status columns, so it can be filtered there.

## User Scenarios & Testing *(mandatory)*

### User Story 79 - See every entry with its status and payment (Priority: P1)

The organizer opens the beers step and sees who registered each beer, whether it is still in the competition and whether it is paid. They filter the list to find, for example, what is still unpaid.

**Why this priority**: Today the list has only registered beers and no brewer. The organizer cannot tell who has not paid, who withdrew or whom to refund.

**Independent Test**: In a competition with beers in every status, open the step, check each row and use each filter.

**Acceptance Scenarios**:

1. **Given** beers in several statuses, **When** the organizer opens the step, **Then** each row shows blind code, brewer (name and email), beer, category, style, status and payment status.
2. **Given** a beer of a free competition, **When** the list is shown, **Then** its payment status is "free".
3. **Given** a beer withdrawn after it was paid, **When** the list is shown, **Then** it appears as withdrawn and paid.
4. **Given** a payment that arrived when its beers could no longer be registered, **When** the list is shown, **Then** those beers appear as "to be refunded".
5. **Given** the list, **When** the organizer searches a text or chooses a category, style, status or payment status, **Then** only the rows that meet every filter stay, the number of rows shown is announced, and one action clears the filters.
6. **Given** filters that no beer meets, **When** they are applied, **Then** the step says so, and does not say that there are no beers.
7. **Given** a competition in any state, also finished, **When** the organizer opens the step, **Then** the list is available and nothing in it can be changed.

---

### User Story 80 - Export the entries (Priority: P2)

The organizer downloads the entries as an `.xlsx` file to label bottles, check payments or contact brewers.

**Why this priority**: It is needed for the work outside the application, but the list already answers the questions.

**Independent Test**: Export a competition with beers in several statuses and compare the file with the list.

**Acceptance Scenarios**:

1. **Given** entries, **When** the organizer exports them, **Then** an `.xlsx` file with one row per entry is downloaded, with the brewer, the beer, the status and the payment status.
2. **Given** filters on the list, **When** the organizer exports, **Then** the file still has every entry, and the button says so.
3. **Given** a brewer who wrote a text that starts like a formula, **When** the file is opened, **Then** it is shown as text and nothing is calculated.
4. **Given** a competition without entries, **When** the organizer opens the step, **Then** the export is not offered.
5. **Given** a failure, **When** the export does not arrive, **Then** the step says so and the organizer can try again.

### Edge Cases

- **A beer whose time to pay has ended but that nothing has marked yet**: shown as expired, as the brewer sees it (FR-299).
- **A withdrawn beer whose category was removed**: listed without a category.
- **A payment cancelled before it was charged**: its beers are withdrawn and the payment status is "cancelled".
- **Beers paid together**: each beer is a row with the status of the shared payment.
- **Another organizer's competition**: not found, for the list and for the file.
- **The list cannot be loaded**: the step says so, as today (FR-332).

## Requirements *(mandatory)*

### Functional Requirements

**The list**

- **FR-338**: The beers step MUST list every entry of the competition, whatever its status, with blind code, brewer name and email, beer name, category, style, entry status and payment status. It is read-only.
- **FR-339**: The entry status MUST be one of pending payment, registered, withdrawn or expired. The payment status MUST be one of free, pending, paid, expired, cancelled or to be refunded. Both MUST agree with what the brewer sees at that moment.
- **FR-340**: The organizer MUST be able to filter by text (blind code, brewer, beer), category, style, status and payment status, combined. The result count MUST be announced, and an empty result MUST be told apart from a competition without beers.
- **FR-341**: The step MUST show how many beers are registered, apart from the total. FR-333 stays: it is complete with at least one registered beer.

**The file**

- **FR-342**: The organizer MUST be able to download an `.xlsx` file with every entry, whatever the filters. Columns: blind code, status, payment status, amount for the beer, payment date, payment reference; brewer name, email, phone, date of birth and ACCE member number; beer name, category, style code and name, ABV, brew and bottling dates, malts, hops, yeast, other ingredients, instructions, collaborators and registration date.
- **FR-343**: Dates and numbers MUST be written as such, and every text given by a brewer MUST be written as text, never as a formula.

**Privacy**

- **FR-344**: The list and the file MUST be available only to the organizer of the competition. Any other caller gets the answers used for the rest of its data.
- **FR-345**: No judge-facing payload may change, and the entries offered to tables MUST still be only the registered ones.

**Amended**: FR-332 (the list has every entry and its status, not only the registered ones).

### Key Entities

No new data. The list reads the entry, its participant and its payment.

## Success Criteria *(mandatory)*

### Measurable Outcomes

- **SC-118**: An organizer finds every unpaid beer of a competition with 500 entries in under 15 seconds.
- **SC-119**: The list of 500 entries is answered in under 200 ms (p95), and the file is ready in under 3 seconds.
- **SC-120**: In a test with every status, the list, the file and the brewer's own view agree for 100% of the beers.
- **SC-121**: The beers step has zero automated accessibility violations.

## Assumptions

- The file links each blind code to its brewer. The step says next to the export that it must not reach the judges.
- The column names and statuses of the file are in Spanish, like the screen.
- The amount of a beer is the unit price stored in its payment; it is empty for a free beer.
- The payment reference is the one of Stripe that the organizer already receives by email for refunds (FR-319).
- The file is created on request and not stored.
- Writing `.xlsx` needs a spreadsheet library again, removed with the import; the plan chooses it.

## Out of Scope

- Refunds from the panel (they stay manual in Stripe), changing or adding entries, printing labels, and importing the file back.
