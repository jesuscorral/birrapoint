# Feature Specification: Paid entries

**Feature Branch**: `feature/124-paid-entries`

**Created**: 2026-12-28

**Status**: Approved

**Input**: GitHub issue #124, child of #178. A competition can charge per beer: the organizer sets a price, and the brewer's beers wait for payment on Stripe's page.

**Depends on**: #120 and #123 (merged). ADR-0052 fixes the states and the payment rules. **Followed by** #125, which confirms and expires payments: until it is merged, a paid beer stays pending, so the two must be released together.

## Clarifications

### Session 2026-12-28

- Q: Until when can the organizer change the price? → A: Until the first beer. While no beer is registered or waiting for payment it can be set, changed or removed; then it is fixed.
- Q: What happens to a payment of several beers when the brewer withdraws one before paying? → A: The whole payment is cancelled and all its places are freed.
- Q: When does a beer waiting for payment get its blind code? → A: When it is created.
- Q: What if Stripe disables the organizer's account while the competition is published? → A: Registration is paused, with a notice before the form is filled in. It resumes by itself when the account can charge again.

## User Scenarios & Testing *(mandatory)*

### User Story 68 - Set a price per beer (Priority: P1)

An organizer with a connected account says how much each beer costs.

**Why this priority**: Without a price there is nothing to pay.

**Independent Test**: Set a price with and without a connected account, publish, and look at the public page.

**Acceptance Scenarios**:

1. **Given** an organizer whose account can charge, **When** they set 8,50 € per beer and publish, **Then** the public page and the registration form show that price.
2. **Given** an organizer whose account is missing or cannot charge, **When** they set a price, or publish a competition that has one, **Then** it is refused, saying why and where to connect the account.
3. **Given** a competition without a price, or with zero, **When** it is published, **Then** it is free and works as today, without a connected account.
4. **Given** a competition with a beer registered or waiting for payment, **When** the organizer changes the price, **Then** it is refused; the other details can still be changed.

---

### User Story 69 - Register and go to pay (Priority: P1)

A brewer registers beers, sees the total before sending and continues on Stripe's page.

**Why this priority**: It is the core of the feature.

**Independent Test**: Send two beers with the simulated provider; check the amount, the reserved places and the payment page.

**Acceptance Scenarios**:

1. **Given** a price of 8,50 € and two beers in the form, **When** the brewer looks at the summary, **Then** they see 2 × 8,50 € = 17,00 €, and the button says that payment comes next.
2. **Given** they send it, **When** it is accepted, **Then** both beers wait for payment, their places are reserved and the brewer reaches a page of Stripe that charges exactly that amount to the organizer's account.
3. **Given** a request altered to carry another amount, **When** it is sent, **Then** the amount charged is still the one of the competition.
4. **Given** the form is sent twice, also at the same time, **When** both are processed, **Then** there is one set of beers and one payment.
5. **Given** the payment page cannot be opened, **When** the brewer sends the form, **Then** they are told, what they typed is kept, no place stays reserved and they can send it again.
6. **Given** the organizer's account cannot charge, **When** the brewer opens the form, **Then** they are told that registration is paused, and nothing can be sent.

---

### User Story 70 - Know how my payment went (Priority: P1)

A brewer returning from Stripe sees whether the payment arrived, and can finish one they left halfway.

**Why this priority**: Without it the brewer does not know whether the beers are in.

**Independent Test**: Open the return page with a payment in each state; leave a payment and resume it from "Mis cervezas".

**Acceptance Scenarios**:

1. **Given** a brewer who has just paid, **When** they return, **Then** the page waits for the confirmation and changes by itself to paid, without claiming it earlier.
2. **Given** a brewer who left Stripe without paying, **When** they return, **Then** they see that the payment is pending, until when their places are kept, and a button to continue.
3. **Given** a pending payment, **When** they continue it from the return page or "Mis cervezas", **Then** they reach the same payment page and the time limit does not change.
4. **Given** the time limit has passed, **When** they look at the payment, **Then** it is shown as expired, it cannot be continued and they are offered to register again.
5. **Given** the payment of another brewer, **When** they try to see or continue it, **Then** the answer is the same as for one that does not exist.

---

### User Story 71 - Cancel a payment not yet made (Priority: P2)

A brewer who changed their mind cancels before paying.

**Why this priority**: The places are freed anyway after about half an hour.

**Independent Test**: Cancel a pending payment of three beers in a full competition and register three others.

**Acceptance Scenarios**:

1. **Given** three beers in one pending payment, **When** the brewer withdraws one, **Then** they are told that the three are cancelled together, and on confirming the page of Stripe is closed and the three places are free.
2. **Given** the payment was made meanwhile, **When** they cancel, **Then** it is refused, saying that the payment is being confirmed.

### Edge Cases

- **Brewers compete for the last places**: beers waiting for payment count, so the limit is never exceeded.
- **The confirmation is slow**: the page stops waiting after a while, says that it can take some minutes and that nothing has to be paid again, and lets the brewer check again.
- **Registration closes while a payment is pending**: it can still be paid until its limit, because the place was reserved in time.
- **The account is disabled while a payment is pending**: Stripe refuses the payment and it expires.
- **The price changes while the form is open** (nobody had registered yet): it is refused with the new price, so that nobody pays an amount they did not see.
- **The brewer edits a beer that waits for payment**: allowed as for any other (FR-266); the amount does not depend on its data.
- **The organizer removes a category with beers waiting for payment**: refused as with registered ones (FR-250). Expired ones do not prevent it.
- **Stripe does not answer when cancelling**: nothing is cancelled and the brewer can retry.
- **An organizer imports beers in a competition with a price**: they are registered without payment (see Assumptions).

## Requirements *(mandatory)*

### Functional Requirements

**Price**

- **FR-289**: The organizer MUST be able to set a price per beer in euros, with cents, in the setup of the competition. No price or zero means free. A price MUST be between 0,50 € (the minimum Stripe charges) and 500 €.
- **FR-290**: Setting or changing a price, and publishing a competition that has one, MUST require that the organizer's account can charge. Changing other details MUST NOT.
- **FR-291**: The price MUST NOT change while the competition has a beer registered or waiting for payment.
- **FR-292**: The public page and the registration form MUST show the price.

**Registering**

- **FR-293**: In a competition with a price, the beers of a form MUST be created waiting for payment, with one payment for all of them, and the brewer MUST be sent to Stripe's page. The free flow MUST NOT change. **Amends** FR-240 and FR-244: the confirmation email is sent once paid (#125).
- **FR-294**: The amount MUST be the price of the competition times the number of beers, computed by the server and stored with the payment. The form tells the server which price the brewer saw, only to refuse the registration when it is no longer the current one.
- **FR-295**: The charge MUST go directly to the organizer's account, without a BirraPoint fee. The addresses to return to MUST be fixed by BirraPoint and carry only the identifier of the payment.
- **FR-296**: One form MUST produce at most one payment and one payment page, also with repeated or simultaneous sends.
- **FR-297**: If the page cannot be opened, no beer or place MAY stay reserved.
- **FR-298**: While the organizer's account cannot charge, the form MUST say that registration is paused and the server MUST refuse registrations. The competition stays published.

**Waiting for payment**

- **FR-299**: A beer waiting for payment MUST count for the entry limit and for the brewer's 10 beers until its time limit, and not afterwards, even if nothing has marked it as expired yet. **Amends** FR-241.
- **FR-300**: The page MUST accept payment for about 30 minutes, and the place MUST be kept a few minutes longer, so that a page can never be paid after its place was freed.
- **FR-301**: A beer waiting for payment gets its blind code when created (FR-242). It MUST NOT appear in the organizer's list, tables, conflict checks, judging, results or public counts of registered beers.
- **FR-302**: Continuing a payment MUST lead to the page already open. It MUST NOT create another or extend the time limit.
- **FR-303**: The brewer MUST be able to cancel a pending payment, after a confirmation that names all its beers. All of them become withdrawn, and only once the page can no longer be paid. Withdrawing one of its beers is the same action.

**Seeing**

- **FR-304**: The return page MUST show the state of the payment (pending, paid, expired or cancelled), the beers and the amount, and check it periodically while pending. Opening it MUST NOT change the state.
- **FR-305**: "Mis cervezas" MUST show which beers wait for payment, until when, and which expired, with the way to continue or cancel.
- **FR-306**: Brewers MUST reach only their own payments. No answer MAY contain identifiers of Stripe or blind codes.
- **FR-307**: Creating and cancelling a payment, and changing the price, MUST be recorded in the audit log without personal data.
- **FR-308**: The screens MUST be in Spanish and meet WCAG 2.1 AA; those of the brewer, for mobile first.

### Key Entities

- **Competition**: gains the price per beer (optional).
- **Payment**: one per form; brewer, competition, number of beers, price and total, currency, time limits, state and its page in Stripe.
- **Beer entry**: its status gains "waiting for payment" and "expired" (ADR-0052); it may belong to a payment.

## Success Criteria *(mandatory)*

### Measurable Outcomes

- **SC-100**: With 20 simultaneous forms for the last 5 places of a paid competition, exactly 5 places are reserved.
- **SC-101**: 100% of the attempts to alter the amount leave the charge unchanged, checked by automated tests.
- **SC-102**: However many times a form is sent or a payment continued, there is exactly one payment page.
- **SC-103**: A brewer gets from the filled-in form to Stripe's page with one press.
- **SC-104**: The new and changed screens have zero automated accessibility violations; those of the brewer are usable at 360 px wide.

## Assumptions

- Card declines are handled on Stripe's page, where the brewer can try another card. The return page therefore has no "failed" state, although the issue names one: an unpaid payment is pending or expired.
- The issue leaves the status of a payment to #125; it is brought forward because the return page needs it. Until #125 only the tests produce the paid state.
- Beers the organizer imports are registered without payment, and count as registered for FR-291. The import disappears with #180.
- Automated tests use the simulated provider. The check against real Stripe is still pending, as in #123.

## Out of Scope

- Confirming and expiring payments, the email once paid and late payments (#125); payment status for the organizer (#132); refunds, VAT, discounts and a platform fee.
