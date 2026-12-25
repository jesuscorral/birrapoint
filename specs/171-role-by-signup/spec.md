# Feature Specification: Role granted by the sign-up path

**Feature Branch**: `feature/171-role-by-signup`

**Created**: 2026-12-25

**Status**: Approved by the user on 2026-12-25

**Input**: GitHub issue #171, child of #178. Today every self-registered account becomes an organizer. With judges and brewers signing up by themselves, the role must depend on the button the person came from: organizer, judge or brewer. The judge form (#170) and the beer form (#120) are separate issues.

**Depends on**: #116 (constitution v1.8.0 and ADR-0049, which fixes the mechanism) and #119 (public competition pages, where two of the three buttons live). Both are merged.

## Clarifications

### Session 2026-12-25

- Q: Where does a judge or brewer land after the grant while the forms (#170, #120) do not exist? → A: On a provisional page per competition, at the definitive address. #170 and #120 replace only its content.
- Q: What does a signed-out visitor see first after pressing a judge or brewer button? → A: The sign-in screen, which links to creating an account.
- Q: What does a signed-in account without any role see? → A: An adapted welcome page: it explains that the account has no access yet and offers to become an organizer, to browse the competitions and to sign out.

## User Scenarios & Testing *(mandatory)*

### User Story 49 - Join a competition as a judge or a brewer (Priority: P1)

A visitor on a published competition presses "Inscribirme como juez" or "Inscribir cervezas", signs in or creates an account, and comes back to that same competition with the matching role and no other new one.

**Why this priority**: #170 and #120 cannot start without it.

**Independent Test**: From a competition with open registration, create one account from each button. Each ends in the page of that competition for its path and holds only that role.

**Acceptance Scenarios**:

1. **Given** a signed-out visitor on a competition with open registration, **When** they press "Inscribirme como juez" and create an account, **Then** the account holds only `JUDGE` and they land on the judge registration of that competition.
2. **Given** the same visitor, **When** they press "Inscribir cervezas" and create an account, **Then** the account holds only `BREWER` and they land on the beer registration of that competition.
3. **Given** a signed-out person who already has an account, **When** they press either button and sign in, **Then** the role is added to the ones they hold and they land on the same page as a new account.
4. **Given** a signed-in person, **When** they press either button, **Then** they are not asked to sign in again, and the role is added if they did not hold it.
5. **Given** a person who already holds the role, **When** they press the button again, **Then** nothing changes in their account and they land on the same page.

---

### User Story 50 - Sign up as an organizer (Priority: P1)

A visitor presses "Crear cuenta de organizador" on the welcome page, creates an account and enters the organizer workspace, as today.

**Why this priority**: The role no longer comes by default, so without this story nobody could become an organizer.

**Independent Test**: Create an account from the button and reach the organizer dashboard holding only `ORGANIZER`.

**Acceptance Scenarios**:

1. **Given** a visitor on the welcome page, **When** they press "Crear cuenta de organizador" and create an account, **Then** it holds only `ORGANIZER` and they land on the organizer dashboard.
2. **Given** a person with a judge or brewer account who is signed out, **When** they press the button and sign in with that account, **Then** `ORGANIZER` is added and they land on the organizer dashboard.
3. **Given** an account created without pressing any of the three buttons, **When** it signs in, **Then** it holds no BirraPoint role, and the welcome page explains it and offers to become an organizer, to browse the published competitions and to sign out.
4. **Given** that account on that page, **When** the person chooses to become an organizer, **Then** `ORGANIZER` is added without signing in again and they land on the organizer dashboard.

---

### User Story 51 - Enter the right workspace (Priority: P2)

After signing in, each person reaches the workspace of their role. With several roles, they choose.

**Why this priority**: It extends the existing role routing to brewers.

**Independent Test**: Sign in with an account for each role and with one for each combination.

**Acceptance Scenarios**:

1. **Given** an account that holds only `BREWER`, **When** it signs in, **Then** it lands on the brewer's own entries.
2. **Given** an account that holds only `JUDGE`, **When** it signs in, **Then** it lands on the judge's tables, without a role choice.
3. **Given** an account with two or three roles, **When** it signs in, **Then** it is offered exactly the roles it holds, once per browser tab, and can switch later.
4. **Given** an account without `BREWER`, **When** it opens an address of the brewer workspace, **Then** it is sent to its own workspace.

### Edge Cases

- **A link crafted by someone else, or the verification email opened in another tab or browser**: no role is added until the person confirms with one click. The page names the role.
- **The role cannot be granted** (identity service or connection down): the page says so and offers a retry. The account keeps the roles it had.
- **The person cancels the sign-in**: they return to the application without a new role.
- **The return address has an unknown role, or no competition for a judge or brewer**: no role is added and the person is told that the link is not valid.
- **The registration closes, or the competition is no longer found, while the person signs up**: the role is kept and the competition's page explains the state.
- **A person with several roles in one tab uses a button**: that tab continues in the workspace of the button.

## Requirements *(mandatory)*

### Functional Requirements

**Granting roles**

- **FR-195**: A new account MUST NOT hold any BirraPoint role until one of the three sign-up paths grants it.
- **FR-196**: Each path MUST grant exactly one role: "Crear cuenta de organizador" grants `ORGANIZER`, "Inscribirme como juez" grants `JUDGE`, "Inscribir cervezas" grants `BREWER`. It applies to new and existing accounts, and existing roles are never removed.
- **FR-197**: A signed-in person MUST be able to obtain a role only for their own account, and only one of those three. Any other value MUST be refused as invalid. Repeating a grant MUST succeed without changing anything. The number of attempts per account in a short time MUST be limited.
- **FR-198**: The chosen path and competition MUST survive the sign-in or the account creation, including email verification. A signed-out person MUST see the sign-in screen first on the judge and brewer paths, with a link to create an account, and the account creation screen first on the organizer path. Those shared screens MUST NOT name a specific role.
- **FR-199**: The role MUST be granted without further questions only when the same browser tab started the path. Otherwise the person MUST confirm it once, on a page that names the role.
- **FR-200**: A granted role MUST be effective at once, without signing in again.
- **FR-201**: If a grant fails, the person MUST see an error with a retry, and MUST NOT be sent to a workspace they cannot open.

**Destinations**

- **FR-202**: After the grant, an organizer MUST land on the organizer dashboard, and a judge or a brewer on the registration page of the competition they came from. Until #170 and #120 provide the forms, that page MUST name the competition and say that the form will be available soon. *(Amended: the judge registration page holds its form since FR-215 and the beer registration page since FR-235.)*
- **FR-203**: The brewer workspace MUST be accessible only with the `BREWER` role, and that role MUST NOT give access to any organizer or judge operation.
- **FR-204**: A signed-in account without any role MUST see a welcome page that explains it has no access yet, with the actions to become an organizer, browse the published competitions and sign out.
- **FR-205**: The pages added or changed here MUST be in Spanish, usable at 360 px wide, meet WCAG 2.1 AA and announce progress and errors to screen readers.

**Amended**: FR-001 — the public actions to create an account also include the judge and brewer paths. FR-002 — a brewer lands on their own entries; an account with two or three roles chooses among those it holds. FR-194 — the two actions start the sign-up path instead of showing the "available soon" message.

### Key Entities

- **Role**: `ORGANIZER`, `JUDGE` or the new `BREWER`. It lives only in the identity service and says which workspace an account may open. Access to data still depends on ownership.
- **Sign-up path**: the role and, for a judge or brewer, the competition. It is never stored on the server.

## Success Criteria *(mandatory)*

### Measurable Outcomes

- **SC-072**: 100% of the accounts created from each button hold exactly the role of that button, and those created without one hold none, checked by automated tests.
- **SC-073**: A signed-in person goes from the button to the registration page of the competition in under 3 seconds and with no extra step.
- **SC-074**: No role is ever added by opening a link alone, checked by an automated test.
- **SC-075**: The new pages have zero automated accessibility violations.

## Assumptions

- Anyone can obtain any of the three roles, as anyone can become an organizer today (ADR-0049).
- Judges created by an organizer keep working as today until #179, but no longer receive `ORGANIZER`.
- The welcome page keeps its "Por invitación" judge card until #170 replaces invitations.
- The brewer's entries page is an empty state until #130 lists the entries.
- The app is not in production. Local accounts are reset, not migrated.

## Out of Scope

- The judge form (#170), the beer form (#120) and the brewer's entries (#130).
- Revoking roles.
- Removing the organizer-driven judge accounts (#179).
