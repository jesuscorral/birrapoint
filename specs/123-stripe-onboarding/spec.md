# Feature Specification: Connect an organizer's Stripe account

**Feature Branch**: `feature/123-stripe-onboarding`

**Created**: 2026-12-26

**Status**: Approved

**Input**: GitHub issue #123, child of #178. The money of a paid competition goes straight to the organizer, so the organizer connects their own Stripe account before a competition with a price can be published.

**Depends on**: #122 (merged): the payments block. ADR-0052 fixes the payment rules.

## Clarifications

### Session 2026-12-26

- Q: Which kind of connected account do organizers get? → A: Full Dashboard (the former Standard account): the organizer pays Stripe's fees, Stripe covers negative balances.
- Q: Which countries can organizers connect from? → A: Spain only.

## User Scenarios & Testing *(mandatory)*

### User Story 65 - Connect my Stripe account (Priority: P1)

An organizer who wants to charge for entries presses "Conectar con Stripe", completes the steps on Stripe's pages and comes back to BirraPoint.

**Why this priority**: Without a connected account no competition can have a price (#124).

**Independent Test**: With the simulated provider, press the button, return and see the account ready to charge.

**Acceptance Scenarios**:

1. **Given** an organizer without a connected account, **When** they press "Conectar con Stripe", **Then** they reach Stripe's page, and when they finish they return to the page they left.
2. **Given** an organizer who left Stripe halfway, **When** they continue, **Then** the same account is used and no second one is created.
3. **Given** a Stripe link that expired or was already used, **When** the organizer opens it, **Then** they are taken to a new one or back to BirraPoint with a way to continue.
4. **Given** Stripe does not answer, or this environment has no payment keys, **When** they press the button, **Then** they see a clear message, stay on the page and can retry when it makes sense.
5. **Given** a judge, a brewer or an anonymous visitor, **When** they try to connect an account or read a status, **Then** they are refused.

---

### User Story 66 - Know whether I can charge (Priority: P1)

An organizer sees at any time whether their account is not connected, incomplete, under review or ready to charge, and what to do next.

**Why this priority**: Stripe can take time to verify an account and can disable it later. The organizer must not discover it when publishing.

**Independent Test**: Send signed account notifications for each status and look at the page.

**Acceptance Scenarios**:

1. **Given** each of the four statuses, **When** the organizer opens the page, **Then** they see it in words, with the action that applies.
2. **Given** an organizer who has just returned from Stripe, **When** the page opens, **Then** it shows the status Stripe reports at that moment, even if no notification has arrived.
3. **Given** a connected account, **When** Stripe notifies a change, **Then** the stored status changes without the organizer doing anything.
4. **Given** the status cannot be loaded, **When** the page opens, **Then** it shows an error with a retry, not "not connected".

---

### User Story 67 - Trust only genuine notifications (Priority: P1)

BirraPoint accepts notifications from Stripe, and from nobody else, without a session.

**Why this priority**: This entry point will confirm payments (#125). A forged or repeated notification must change nothing.

**Independent Test**: Send genuine, forged, repeated, unknown and foreign notifications and compare the stored data.

**Acceptance Scenarios**:

1. **Given** a notification with a missing, wrong or old signature, or a changed body, **When** it arrives, **Then** it is refused and nothing is stored.
2. **Given** a notification already processed, **When** it arrives again, even at the same time, **Then** it is accepted and has no second effect.
3. **Given** a genuine notification of a type BirraPoint does not use, **When** it arrives, **Then** it is accepted and has no effect.
4. **Given** a genuine notification about an account that no organizer has, or whose origin does not match the account it describes, **When** it arrives, **Then** it is accepted and changes no organizer.

### Edge Cases

- **The button is pressed twice, or in two tabs**: only one account is created for the organizer.
- **The account is created but the answer is lost**: the next attempt continues with that account.
- **Notifications arrive out of order**: the stored status ends up as the current one in Stripe, not as the last notification to arrive.
- **Processing fails halfway**: nothing is stored, so Stripe's next delivery is processed as new.
- **Stripe disables an account that could charge**: the page says so and offers to complete what is missing. What happens to competitions already published is decided in #124.
- **The organizer returns without finishing**: returning proves nothing. The page shows "incomplete".

## Requirements *(mandatory)*

### Functional Requirements

**Connecting**

- **FR-276**: An organizer MUST be able to start and resume the connection of a Stripe account from the organizer area. They are sent to a page of Stripe; BirraPoint MUST NOT ask for or store identity, tax or bank data.
- **FR-277**: An organizer MUST have at most one connected account, valid for all their competitions, also with repeated or simultaneous attempts.
- **FR-278**: The account MUST be able to take direct charges by card. The organizer MUST have the full Stripe Dashboard, where they make refunds and handle disputes by hand, and MUST pay Stripe's fees. BirraPoint MUST NOT take a fee or answer for negative balances.
- **FR-288**: Every account MUST be created for Spain, and the page MUST say so before the organizer goes to Stripe, because the country cannot be changed later.
- **FR-279**: The addresses Stripe sends the organizer back to MUST be fixed by BirraPoint, never taken from the request.
- **FR-280**: Only the organizer MUST be able to start the connection or read its status, always of their own account. An organizer record that is recognised by its email instead of by the account's own identity MUST require a verified email, so that nobody inherits another person's connection. Connecting an account MUST also require a verified email, so that nobody leaves one on an address that belongs to someone else. The identifier of the Stripe account MUST NOT be sent to the browser.

**Status**

- **FR-281**: The status MUST tell whether there is an account, whether its details were submitted and whether it can charge. It MUST be stored, so that #124 can require it.
- **FR-282**: The status MUST be refreshed from Stripe when the organizer returns and with every genuine account notification. If Stripe does not answer, the last stored status is shown.

**Notifications**

- **FR-283**: The entry point for notifications MUST be anonymous only because every notification carries a signature, verified over the exact bytes received before anything else is done. This MUST be documented. A notification that fails the check MUST be refused without effects.
- **FR-284**: Each notification MUST take effect at most once, recognised by its identifier, and be recorded together with its effect or not at all.
- **FR-285**: A notification MUST change only the organizer whose connected account it belongs to. Unknown types and unknown accounts MUST be accepted without effects, so that Stripe does not repeat them.
- **FR-286**: Bodies, signatures and keys MUST NOT be logged or stored. Connecting an account and a change in whether it can charge MUST be recorded in the audit log.

**All**

- **FR-287**: The page MUST be in Spanish, have loading and error states and meet WCAG 2.1 AA.

### Key Entities

- **Organizer**: gains the connected account and its last known status (details submitted, can charge).
- **Processed notification**: identifier (unique), type and time of reception. No content.

## Success Criteria *(mandatory)*

### Measurable Outcomes

- **SC-096**: An organizer gets from BirraPoint to Stripe's page with one press, and sees their current status on returning without reloading.
- **SC-097**: 100% of forged, repeated, unknown and foreign notifications change no organizer, checked by automated tests.
- **SC-098**: With simultaneous attempts to connect, an organizer ends with exactly one account.
- **SC-099**: The page has zero automated accessibility violations.

## Assumptions

- The connection lives on a page of its own in the organizer area, reached from the list of competitions. It belongs to the organizer, not to one competition.
- An organizer who already has a Stripe account signs in to it on Stripe's page; BirraPoint does not link existing accounts by other means.
- Automated tests use the simulated provider. The check against real Stripe needs the test account a person must create (#122), and is recorded as pending until then.

## Out of Scope

- Disconnecting or replacing an account; accounts of other countries; price per beer and the rule for publishing (#124); payment notifications (#125); a platform fee.
