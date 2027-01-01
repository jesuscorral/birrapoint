# Feature Specification: Follow the judging by table, by beer and by judge

**Feature Branch**: `feature/138-organizer-progress`

**Created**: 2026-12-31

**Status**: Draft

**Input**: GitHub issue #138. During the evaluation the organizer only sees how many evaluations each table has. They need to find which table, beer or judge is stuck, and to read what each judge wrote.

## Clarifications

### Session 2026-12-31

- Q: How does the organizer go from the competition to a table and to a judge? → A: Each one is a page with its own address: progress, table, and judge at that table.
- Q: What is shown of each beer? → A: Its blind code and its style. Not its name or its brewer, because judges can be near the screen.
- Q: What happens with a judge removed during the evaluation? → A: They are shown as removed, with their evaluations to read. The progress counts only the active judges and never passes 100%. Today it can.

## User Scenarios & Testing *(mandatory)*

### User Story 89 - See where the judging is stuck (Priority: P1)

An organizer sees at a glance how each table and each beer of the competition is going.

**Why this priority**: It answers the question the organizer has during the whole event: what is missing, and where.

**Independent Test**: With two tables, submit some evaluations and look at the progress of each table and each beer.

**Acceptance Scenarios**:

1. **Given** a competition in evaluation, **When** the organizer opens its progress, **Then** they see each table with its progress and each of its beers with how many of its judges have evaluated it.
2. **Given** that screen open, **When** a judge submits an evaluation, **Then** the table and the beer change without reloading.
3. **Given** a beer with an open discrepancy, **When** the organizer looks at the list, **Then** it says so in words.
4. **Given** a removed judge who had submitted evaluations, **When** the organizer looks at the progress, **Then** those evaluations do not count and no progress passes 100%.
5. **Given** the connection was lost for a while, **When** it comes back, **Then** the screen shows the current data.

---

### User Story 90 - Look inside a table (Priority: P1)

An organizer opens a table and sees who is late and with which beer.

**Why this priority**: Knowing that a table is late is not enough to act; the organizer needs to know who to talk to.

**Independent Test**: At a table with two judges and two beers, submit one evaluation and a discrepancy, and look at both groups.

**Acceptance Scenarios**:

1. **Given** a table, **When** the organizer opens it, **Then** they see each judge with the state of each beer: pending, submitted or waiting for consensus.
2. **Given** the same table, **When** they look by beer, **Then** they see each beer with the state of each judge.
3. **Given** an open discrepancy, **When** they open the table, **Then** they see the beer, the judges involved and their totals.
4. **Given** the table open, **When** a judge submits, adjusts, or closes the table, **Then** it changes without reloading.
5. **Given** a judge removed from the table, **When** they look by judge, **Then** the judge is there, marked as removed.
6. **Given** a table of another organizer, **When** somebody opens its address, **Then** it does not exist for them.

---

### User Story 91 - Read what a judge has written (Priority: P2)

An organizer opens a judge at a table and reads their evaluation of each beer.

**Why this priority**: It helps to solve a discrepancy or a doubt about a judge, but the event can go on without it.

**Independent Test**: Submit a complete sheet with descriptors and feedback, and read it as the organizer.

**Acceptance Scenarios**:

1. **Given** a judge with evaluations, **When** the organizer opens them from the table, **Then** they see for each beer the score and the comment of each section, the total, the descriptors, the feedback and the state.
2. **Given** a beer that the judge has not evaluated yet, **When** they look at it, **Then** it says that it is pending.
3. **Given** the page of the judge, **When** the organizer looks for a way to change something, **Then** there is none.
4. **Given** the page open, **When** the judge submits another evaluation, **Then** it appears without reloading.

### Edge Cases

- **A table without judges or beers**: it says what is missing, with no percentage.
- **The tasting order is not fixed**: the beers are listed by blind code, and the page says that the order is not fixed yet.
- **A judge at several tables**: their page shows only the table it was opened from.
- **An evaluation still being written**: it is not shown; it lives on the judge's device.
- **An evaluation waiting on a device without connection**: pending until it arrives.
- **A judge whose personal data were erased**: they appear as "Juez anónimo".
- **The competition is finished**: the three pages can still be read.
- **The organizer removes a judge while their page is open**: it stays, marked as removed.

## Requirements *(mandatory)*

### Functional Requirements

- **FR-382**: The progress screen MUST list, for each table, its beers with how many of its active judges have submitted an evaluation out of the total, and whether there is an open discrepancy.
- **FR-383**: Every progress of a table or a beer MUST count only the active judges, both in what is expected and in what is done. It MUST be the same number on every screen and in every live message.
- **FR-384**: The organizer MUST be able to open a table and see its progress by judge and by beer, with the state of each evaluation: pending, submitted or waiting for consensus. It MUST show the open discrepancies with the judges involved and their totals.
- **FR-385**: The organizer MUST be able to open a judge of a table and read, for each of its beers, the score and the comment of each section, the total, the descriptors, the feedback, the state and when it was submitted.
- **FR-386**: The three pages MUST only read. Removing a judge stays on the progress screen, as today.
- **FR-387**: The three pages MUST change within 1 second, without reloading, when an evaluation is submitted or adjusted, an order is fixed, a discrepancy is raised or resolved, a table is closed or a judge is removed. They MUST load the current data again when the connection comes back.
- **FR-388**: A judge removed during the evaluation MUST appear marked as removed, with their evaluations to read, and MUST not count in the progress.
- **FR-389**: The three pages and the data they receive MUST identify beers only by blind code and style.
- **FR-390**: Only the organizer of the competition MUST have access. For anybody else, judges included, the pages and their data MUST not exist.
- **FR-391**: Nothing that judges see or receive MUST change.
- **FR-392**: The detail of a beer on the progress screen MUST also show the descriptors and the feedback of each evaluation, as FR-063 asked.
- **FR-393**: Each page MUST have its own address, be usable with the keyboard, and tell every state with words and not only with colour.

### Key Entities

No new data is stored. The pages read tables, their judges and beers, evaluations and discrepancies.

## Success Criteria *(mandatory)*

### Measurable Outcomes

- **SC-134**: From the progress screen, the organizer reaches the name of the judge who is late with one click, and what that judge wrote with two.
- **SC-135**: A submitted evaluation appears on the three pages in less than 1 second.
- **SC-136**: No progress passes 100%, also after removing a judge with evaluations.
- **SC-137**: 95% of the new reads answer in less than 200 ms with 20 tables, 5 judges and 12 beers per table.
- **SC-138**: The three pages have zero automated accessibility violations.

## Assumptions

- Only submitted evaluations are shown, as the issue proposes. Drafts live on the device of the judge.
- The pages are thought for a computer; on a phone they can be read, without a design of their own.
- A judge removed before the evaluation starts leaves no trace, as today.
- The evaluation of a removed judge never opens a discrepancy or keeps one open, as today, so it is not listed in any. It keeps the state it had when the judge was removed.
- The consolidated mean stays as it is and includes the evaluations of removed judges, which are still valid.

## Out of Scope

- Correcting evaluations from these pages.
- Warnings or messages to a judge who is late, and times or averages by judge.
- The name of the beer and its brewer, which stay in the beers step.
