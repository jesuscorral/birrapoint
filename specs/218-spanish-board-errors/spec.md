# Feature Specification: Spanish texts on the tables board and in error messages

**Feature Branch**: `feature/218-spanish-board-errors`

**Created**: 2026-12-30

**Status**: Approved

**Input**: GitHub issue #218. The application is in Spanish, but the tables board and the error messages that come from the API are still in English.

## Clarifications

### Session 2026-12-30

- Q: The results screen shows the technical error of an email that failed, in English and without a type. What does the organizer see? → A: A sentence in Spanish and, below it, the technical detail marked as English.
- Q: The page declares itself in English, so a screen reader reads everything with an English voice. Is it fixed here? → A: Yes. The BJCP style guide, which is in English, is marked as English.

## User Scenarios & Testing *(mandatory)*

### User Story 87 - Error messages that people understand (Priority: P1)

An organizer or a judge whose action fails reads in Spanish what happened and what they can do.

**Why this priority**: An error is when people most need to understand the screen, and judges see some of them during the event.

**Independent Test**: Make each type of error happen and read the message on the screen.

**Acceptance Scenarios**:

1. **Given** any type of the error catalog that a person can see, **When** the API answers with it, **Then** the screen shows its message in Spanish, whatever text the API sends.
2. **Given** an answer with an unknown type or without one, **When** it arrives, **Then** the screen shows a generic message in Spanish.
3. **Given** no connection, **When** an action fails, **Then** the message says to check the connection.
4. **Given** a screen that already explains an error with its own data, for example the tables still open, **When** that error happens, **Then** it still says the same.
5. **Given** the API rejects a field of the competition form, **When** the organizer sees it, **Then** the message next to the field is in Spanish and says what to check.
6. **Given** a table with the name of another one, **When** the organizer creates it, **Then** the message says that the name cannot be repeated.
7. **Given** an email with the results that failed, **When** the organizer opens the results screen, **Then** they read in Spanish that it was not sent, with the technical detail below.

---

### User Story 88 - The tables board in Spanish (Priority: P1)

An organizer assigns judges and beers to tables on a board that is all in Spanish.

**Why this priority**: The board mixes both languages today, and what a screen reader says is almost all in English.

**Independent Test**: Go through the board, its two detail dialogs, the conflict of interest dialog and the Best of Show notice, on screen and with a screen reader.

**Acceptance Scenarios**:

1. **Given** the board, on its own page or inside the wizard, **When** it is shown, **Then** every text and accessible name is in Spanish.
2. **Given** a beer or a judge, **When** the organizer opens it, **Then** the title, the data, "Mover a" and the buttons are in Spanish.
3. **Given** a judge with a beer of their own at the table, **When** the organizer tries to seat them, **Then** the dialog explains the conflict in Spanish.
4. **Given** beers that stop being valid for Best of Show, **When** the notice appears, **Then** it says how many in Spanish.
5. **Given** a screen reader, **When** it reads any page, **Then** it uses a Spanish voice, except for the BJCP style guide and the technical detail of an error.

### Edge Cases

- **A type added to the API but unknown to an installed application**: the generic message.
- **A rejected field that the form does not have**: a message at the top says to check the data.
- **Several rejected fields**: each one has its message.
- **Too many requests**: the message says to wait a little.
- **The API fails (5xx)**: the generic message says to try again later.
- **An evaluation saved on the device that the server rejects later**: nothing changes in how it is sent or stored.

## Requirements *(mandatory)*

### Functional Requirements

**Errors**

- **FR-373**: Every type of the error catalog that a person can see MUST have a message in Spanish in the application, chosen by its type and never by the text of the API.
- **FR-374**: An error with an unknown type or without one MUST show a generic message in Spanish. Without connection it MUST say to check it, and after a server failure to try again later.
- **FR-375**: No screen MUST show the title, the detail or the field messages of the API. The one exception is the technical detail of FR-377.
- **FR-376**: Every screen MUST take these messages from one shared place. A screen MAY keep a message of its own that says more, for example with the names of the tables.
- **FR-377**: An email with results that failed MUST show a sentence in Spanish and, below it, the technical detail marked as English. The progress notice MUST do the same.
- **FR-378**: A rejected field MUST show a message in Spanish next to it, chosen by the field. A rejected field without a place on the screen MUST show a general message.

**Tables board**

- **FR-379**: Every text of the tables board and its dialogs MUST be in Spanish, including accessible names and descriptions. What the board does MUST not change.
- **FR-380**: The application MUST declare Spanish as its language. The texts of the BJCP style guide MUST be marked as English.

**Keeping it so**

- **FR-381**: An automated check MUST fail when a type of the catalog has no message, or when a screen shows the title or the detail of an API error.

### Key Entities

No new data and no change to the API.

## Success Criteria *(mandatory)*

### Measurable Outcomes

- **SC-131**: 100% of the types of the catalog that a person can see have a message in Spanish.
- **SC-132**: No text in English is left on the tables board or its dialogs, on screen or for a screen reader, apart from BJCP names.
- **SC-133**: The tables board, its dialogs and the results screen have zero automated accessibility violations.

## Assumptions

- `invalid-webhook-signature` is the only type of the catalog that a person never sees: only Stripe gets it.
- "BOS" and "ABV" stay as they are, and BOS is explained as "Best of Show".
- The API sends no type for a field, only its name and a text. When a field can fail for several reasons, its message names them, for example "Revisa el nombre: no puede repetirse ni ser demasiado largo".
- Existing end-to-end tests change only in the texts they look for.

## Out of Scope

- The messages of the API, which stay in English for developers.
- Translating the BJCP guide.
- The texts of the login pages, which belong to Keycloak.
