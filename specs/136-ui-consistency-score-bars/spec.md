# Feature Specification: Consistent screens and score bars

**Feature Branch**: `feature/136-ui-consistency-score-bars`

**Created**: 2026-12-30

**Status**: Approved

**Input**: GitHub issue #136. The judge's tasting-order screen looks unstyled, other screens do not follow the design system either, and section scores should be entered with a bar that shows its range.

## Clarifications

### Session 2026-12-30

- Q: How does a score bar that the judge has not touched behave? → A: It says "Sin puntuar" and the sheet cannot be sent. A 0 has to be given on purpose.
- Q: Does the discrepancy screen, where a judge adjusts their evaluation, use the same bars? → A: Yes.
- Q: Are the English texts of three organizer screens translated here? → A: Yes.
- Q (planning): The tables board and the messages of the API are also in English. Here too? → A: No, in an issue of their own.

## User Scenarios & Testing *(mandatory)*

### User Story 84 - Score each section with a bar (Priority: P1)

A judge scores each section by moving a bar that shows the lowest and highest score allowed and the current one.

**Why this priority**: Scoring is what a judge does most, on a phone or tablet. Today they type a number and learn the maximum only after a mistake.

**Independent Test**: Open a sheet, score the five sections by touch and by keyboard, send it, and check the stored scores.

**Acceptance Scenarios**:

1. **Given** a new sheet, **When** the judge opens a section, **Then** its bar shows 0 and the maximum of the section (Aroma 12, Appearance 3, Flavor 20, Mouthfeel 5, Overall 10) and says "Sin puntuar".
2. **Given** a bar, **When** the judge moves it, **Then** the current score is shown with its maximum, for example "2/3", and only whole scores within the range can be chosen.
3. **Given** a bar not scored yet, **When** the judge taps its start, or presses Home on the keyboard, **Then** the score is 0 and it no longer says "Sin puntuar".
4. **Given** a section not scored, **When** the judge opens the summary, **Then** it is shown as not scored and the sheet cannot be sent.
5. **Given** a judge without connection, **When** they score and restart the application, **Then** every score is as they left it, and the sections not scored are still not scored.
6. **Given** an open discrepancy, **When** the judge adjusts their evaluation, **Then** the five sections use the same bars and start as not scored, like the empty form of today.

---

### User Story 85 - A tasting-order screen that is clear on a phone or tablet (Priority: P1)

A judge opens a table, sees the order of the samples and what they can do next.

**Why this priority**: Every judge goes through this screen, and today its buttons look like plain text.

**Independent Test**: Open a table before and after fixing the order, on a phone and a tablet, and complete it with touch and with the keyboard.

**Acceptance Scenarios**:

1. **Given** a table whose order is not fixed, **When** a judge opens it, **Then** the samples, the move buttons, "Fijar orden" and "Cerrar mesa" look like the rest of the application, and the main action stands out.
2. **Given** a phone 360 px wide, **When** the screen is shown, **Then** nothing is cut off, the page does not scroll sideways and every button is at least 44 × 44 px.
3. **Given** a fixed order, **When** the screen is shown, **Then** sent, pending consensus, locked and next samples can be told apart without relying on colour.
4. **Given** a table that cannot be closed yet, **When** the judge presses "Cerrar mesa", **Then** the reasons are explained as today (FR-178).

---

### User Story 86 - The same look and language on every screen (Priority: P2)

Organizers and judges see the same buttons, colours, dialogs and language on every screen.

**Why this priority**: It affects trust and learning, but no task is blocked by it.

**Independent Test**: Go through every screen and compare it with the design system.

**Acceptance Scenarios**:

1. **Given** any screen, **When** it is compared with the design system, **Then** its colours, buttons, badges and dialogs are those of the system.
2. **Given** the organizer's dashboard, progress and results screens, **When** they are shown, **Then** every text is in Spanish, including what a screen reader says.
3. **Given** a confirmation dialog, **When** it opens, **Then** it looks and behaves like the others: focus stays inside, and Escape cancels.

### Edge Cases

- **Dragging a sample on a phone**: the move buttons stay as the alternative.
- **Scrolling the sheet over a bar**: scrolling the page with a finger does not change the score.
- **A draft saved before this change**: opens with its scores.
- **A draft with a score out of range**, saved with the number field: the section counts as not scored, so the judge scores it again.
- **Text enlarged to 200%**: the range and the score stay readable.

## Requirements *(mandatory)*

### Functional Requirements

**Score bars**

- **FR-364**: Every section score, on the evaluation sheet and when adjusting an evaluation, MUST be entered with a bar of whole numbers from 0 to the maximum of the section (FR-023), with the look of the intensity bars.
- **FR-365**: The bar MUST always show its minimum, its maximum and the current score as "score/maximum".
- **FR-366**: A section that the judge has not scored MUST say so, MUST NOT count as 0 and MUST block sending. Giving a 0 MUST be possible by touch, mouse and keyboard.
- **FR-367**: The bar MUST work with the keyboard and announce its section, its score and its maximum, or that it is not scored.
- **FR-368**: Drafts, sending without connection and what is stored MUST not change (FR-026, R-08).

**Screens**

- **FR-369**: The tasting-order screen MUST follow the design system and fit from 360 px wide, with targets of at least 44 × 44 px. Its behaviour does not change.
- **FR-370**: Every screen MUST take colours from the design tokens and use the shared buttons, alerts and confirmation dialogs, or the same look where the shared one does not fit. The audit's findings MUST be listed in the pull request, with those left unfixed and why.
- **FR-371**: Every text of the dashboard, progress, results and judge screens, and the generic error of the wizard steps, MUST be in Spanish, including accessible names. The messages that come from the API are excepted.
- **FR-372**: An automated check MUST fail when a component adds a fixed colour or a button without style.

### Key Entities

No new data and no change to the API.

## Success Criteria *(mandatory)*

### Measurable Outcomes

- **SC-127**: A judge scores the five sections in under 30 seconds with touch only.
- **SC-128**: No sheet can be sent with a section that the judge did not score.
- **SC-129**: The audit covers 100% of the screens, and none has a fixed colour or an unstyled button.
- **SC-130**: The judge's screens, the discrepancy screen and the three translated screens have zero automated accessibility violations.

## Assumptions

- The audit already found the main problems: the tasting order, the judge's table list, discrepancies, competition progress and results dispatch use fixed colours and unstyled buttons. The dashboard has two unstyled buttons, and a few other screens have one to five fixed colours.
- Technical names that are not Spanish words stay, such as "ABV" or the names of BJCP styles.
- The translation changes texts that existing end-to-end tests look for. Those tests change only in those texts.
- The optional intensity bars keep their behaviour.
- When adjusting, the judge does not see the scores they sent: the API does not return them, and this change does not touch the API.

## Out of Scope

- Scoring rules, maximums and validation.
- The texts of the tables board and the messages of the API (issue of their own).
- New screens or a new layout for the organizer's screens (progress per judge and beer is #138).
- Debt already listed in the design system: contrast of borders and subtle text, loading the fonts, dark mode.
- The language of the results PDF and of the BJCP catalogue.
