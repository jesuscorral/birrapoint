# Feature Specification: Publish a competition and list published competitions on public pages

**Feature Branch**: `feature/119-publish-competitions`

**Created**: 2026-12-23

**Status**: Approved by the user on 2026-12-23

**Input**: GitHub issue #119, child of #178. Judges and brewers find competitions on a public page of BirraPoint without signing in. An organizer makes a competition visible there by publishing it. Applying as a judge (#170), registering beers (#120) and the role-aware sign-in (#171) are separate issues.

**Depends on**: #116 (PR #190): constitution v1.8.0, which approves the anonymous listing, and ADR-0050, which places it in the Organization module. That PR must be merged before the code of this feature.

## Clarifications

### Session 2026-12-23

- Q: What do the two registration actions do until the role-aware sign-in (#171) exists? → A: They are visible and, when pressed, say that online registration will be available soon. #171 connects them.
- Q: Which actions remain when the entry limit is reached and the window is still open? → A: Only "Inscribirme como juez". The limit counts beers, not judges.

## User Scenarios & Testing *(mandatory)*

### User Story 46 - Publish a competition (Priority: P1)

An organizer finishes the setup of a draft competition and publishes it. If something required is missing, they are told exactly what. Once it is published they get a public link to share.

**Why this priority**: Nothing appears on the public pages until a competition can be published.

**Independent Test**: Publish an incomplete draft and read the missing items. Complete it, publish it and copy the link.

**Acceptance Scenarios**:

1. **Given** a `Draft` competition with a registration window and at least one category with styles, **When** the organizer presses "Publicar" and confirms, **Then** it becomes `Active` and has a public link.
2. **Given** a `Draft` competition without a registration start, a registration end or a category with styles, **When** the organizer tries to publish it, **Then** it stays `Draft` and the organizer sees every missing item at once.
3. **Given** a published competition, **When** the organizer opens the dashboard, **Then** they see its public link and a button that copies it, with a confirmation that is also announced to screen readers.
4. **Given** a published competition, **When** the organizer renames it, **Then** its public link does not change.
5. **Given** a published competition, **When** the organizer removes a registration date, **Then** the change is refused and the missing item is named. Moving the dates is allowed.

---

### User Story 47 - Browse published competitions (Priority: P1)

Anyone, without an account, opens the public page from the welcome page and sees the published competitions and whether their registration is open.

**Why this priority**: It is how judges and brewers discover a competition.

**Independent Test**: With one draft and one published competition, open the listing in a signed-out browser. Only the published one appears.

**Acceptance Scenarios**:

1. **Given** a signed-out visitor on the welcome page, **When** they follow the link to the competitions, **Then** they see the listing without being asked to sign in.
2. **Given** competitions in every state, **When** the listing loads, **Then** it shows those that are `Active`, `In Evaluation` or `Finalized`, and never a `Draft`.
3. **Given** a published competition, **When** it is listed, **Then** it shows name, venue, dates, logo if any, registration window and registration state (upcoming, open, closed or full).
4. **Given** no published competition, **When** the listing loads, **Then** the visitor sees an empty-state message.
5. **Given** a signed-in user of any role, **When** they open the listing, **Then** they see the same page and are not redirected to their workspace.

---

### User Story 48 - See a published competition (Priority: P1)

A visitor opens a competition from the listing or from a shared link and reads what they need to decide whether to take part.

**Why this priority**: It is the landing page of the link the organizer shares, and where #170 and #120 start.

**Independent Test**: Open the public link signed out, with the registration open and then closed, and check the content and the two actions.

**Acceptance Scenarios**:

1. **Given** a published competition, **When** a visitor opens its link, **Then** they see the listing data plus the description, the categories with their allowed BJCP styles, and the entry limit if set.
2. **Given** the registration is open, **When** the detail page loads, **Then** "Inscribirme como juez" and "Inscribir cervezas" are shown.
3. **Given** the registration is upcoming or closed, **When** the detail page loads, **Then** neither action is shown and the page says when registration opens or that it has closed.
4. **Given** the entry limit is reached and the window is open, **When** the detail page loads, **Then** only "Inscribirme como juez" is shown and the page says that no more beers are accepted.
5. **Given** either action, **When** the visitor presses it, **Then** a message says that online registration will be available soon, and no sign-in starts.
6. **Given** a link that is unknown or belongs to a `Draft`, **When** a visitor opens it, **Then** they see the same "not found" page in both cases.

### Edge Cases

- **Two competitions with the same name**: each gets a different link.
- **A name without usable characters for a link** (only symbols or emoji): the competition can still be published, with a generic link.
- **The first and last day of the window**: registration is open on both, from 00:00 to 23:59 in Spain (`Europe/Madrid`).
- **Evaluation starts before the window ends**: registration is closed from that moment.
- **The entry limit is lowered below the entries already registered**: the state is "full".
- **Two simultaneous attempts to publish**: one succeeds and the other gets the existing conflict error. Only one link is generated.
- **The logo is missing, broken or not an `https` address**: a placeholder is shown.
- **Too many requests from one client**: they are refused for a short time. Other clients are not affected.
- **The visitor has no connection**: an error message with a retry button is shown.

## Requirements *(mandatory)*

### Functional Requirements

**Publishing**

- **FR-182**: The `Draft` → `Active` transition (FR-006) MUST be presented to the organizer as "Publicar", keeping the explicit confirmation of FR-051. The confirmation MUST say that the competition becomes publicly visible and that this cannot be undone.
- **FR-183**: Publishing MUST require a registration start, a registration end and at least one category with at least one style. Otherwise it MUST be refused with a conflict that lists every missing item, and the state MUST NOT change.
- **FR-184**: Publishing MUST give the competition a unique, readable public identifier (slug) derived from its name. The slug MUST NOT change afterwards.
- **FR-185**: While a competition is `Active`, an edit that would break FR-183 MUST be refused. Every other edit allowed today stays allowed, and the public pages show the current data.
- **FR-186**: The organizer MUST see the public link of each of their published competitions, with a button that copies it.

**Public pages**

- **FR-187**: Anyone MUST be able to list the published competitions (`Active` and later) without signing in, with: name, venue, start and end dates, logo, registration window and registration state.
- **FR-188**: Anyone MUST be able to open a published competition by its slug without signing in, and see the FR-187 data plus description, categories with their allowed styles (code and name) and entry limit. An unknown slug and one of an unpublished competition MUST give the same "not found" answer.
- **FR-189**: The registration state MUST be computed by the server when it is read:

  | State | When (first match) |
  |---|---|
  | Closed | the competition is past `Active`, or today is after the registration end, or a registration date is missing |
  | Upcoming | today is before the registration start |
  | Full | the entry limit is set and reached |
  | Open | otherwise |

- **FR-190**: The public answers MUST NOT contain judge, entrant, brewer, organizer or entry data, internal identifiers or the number of registered entries.
- **FR-191**: The public listing and detail MUST be the only anonymous operations besides the operational health checks and the development-only API documentation. An automated check MUST fail if another one appears.
- **FR-192**: Anonymous requests MUST be limited per client address, with a configurable limit. The address MUST be the visitor's real one behind each supported cloud's proxies, and a client MUST NOT be able to change it by sending its own headers.
- **FR-193**: The public pages MUST be in Spanish, designed for mobile first, meet WCAG 2.1 AA, and be linked from the welcome page.
- **FR-194**: The detail page MUST show "Inscribirme como juez" while the registration state is open or full, and "Inscribir cervezas" only while it is open. Until the role-aware sign-in exists, pressing either MUST show an accessible message that online registration will be available soon, and MUST NOT start a sign-in or an account creation.

**Amended**: FR-001 — an unauthenticated visitor may also see the public listing and detail of published competitions. FR-007 — the registration dates stay optional while drafting and are required to publish. FR-051 — the first transition is labelled "Publicar".

### Key Entities

- **Competition**: gains a slug, empty while `Draft`, unique and permanent once published.
- **Registration state**: a computed value (upcoming, open, closed, full). It is never stored.

## Success Criteria *(mandatory)*

### Measurable Outcomes

- **SC-067**: An organizer with a complete draft publishes it and has the link copied in under 30 seconds.
- **SC-068**: A signed-out visitor goes from the welcome page to the detail of a competition in at most two clicks.
- **SC-069**: 100% of the fields in the public answers belong to the lists of FR-187 and FR-188, checked by an automated test.
- **SC-070**: Both public pages have zero automated accessibility violations and are usable at 360 px wide.
- **SC-071**: The public pages keep the existing performance budgets: usable in under 3 s on 4G, and no growth of the initial download beyond its limit.

## Assumptions

- Publishing is permanent: there is no unpublish, and finalized competitions stay listed. Publishing is also the only way to `Active`, so private competitions do not exist.
- The listing is ordered by registration state (open, upcoming, full, closed) and then by start date. It has no search or pagination; the expected volume is tens of competitions.
- The app is not in production. Competitions already past `Draft` in development databases get a slug during the migration. Those without a window show as closed.
- All competitions use the `Europe/Madrid` time zone.
- The price per beer is not shown: the field does not exist until #124, which adds it to the page.
- The logo stays an external address typed by the organizer, as today. Uploading images is out of scope.

## Out of Scope

- Applying as a judge (#170), registering beers (#120), roles by sign-up path (#171).
- Unpublishing, Turnstile, form tokens and iframe embedding.
- Results on the public pages.
