# Feature Specification: Payment confirmation

**Feature Branch**: `feature/125-payment-confirmation`

**Created**: 2026-12-28

**Status**: Approved

**Input**: GitHub issue #125, child of #178. Stripe's notification makes the paid beers officially registered, exactly once, and what is never paid is released.

**Depends on**: #120, #123 and #124 (merged). ADR-0052 fixes the states and the payment rules; this feature amends its rule 4.

## Clarifications

### Session 2026-12-28

- Q: What if the confirmation of a payment made in time arrives when its places have expired? → A: The beers are registered if there is still room for all of them. Otherwise none is, and the money has to be returned.
- Q: How does the organizer learn that a payment has to be returned? → A: By email. The payment is stored so that the panel of #132 can show it.
- Q: What is the brewer told then? → A: The payment page says it and they also get an email.

## User Scenarios & Testing *(mandatory)*

### User Story 72 - My beers are in once I pay (Priority: P1)

A brewer pays and the beers become registered, without doing anything else.

**Why this priority**: Without it paid beers never enter the competition.

**Independent Test**: Register two beers with the simulated provider, pay, and look at the payment page, "Mis cervezas", the organizer's list and the mailbox.

**Acceptance Scenarios**:

1. **Given** two beers waiting for payment, **When** Stripe notifies that it was paid, **Then** both become registered together, the payment is shown as paid and the brewer gets one confirmation email with both.
2. **Given** a payment already confirmed, **When** the same notification arrives again, or several times at once, **Then** nothing changes and no other email is sent.
3. **Given** a notification whose account, amount or currency is not the one of the payment, **When** it arrives, **Then** nothing is confirmed and it is logged for support without personal data.
4. **Given** a brewer who closed the browser after paying, **When** the notification arrives, **Then** the beers are registered all the same.
5. **Given** a registered beer that was paid, **When** the brewer is about to withdraw it, **Then** they are told that the money is not returned automatically and that the organizer decides.

---

### User Story 73 - Places nobody pays for are free again (Priority: P1)

A place held by an unpaid payment goes back to the competition.

**Why this priority**: Places are limited, and an abandoned payment must not keep them.

**Independent Test**: Leave a payment unpaid; expire it with a notification and, in another case, without any.

**Acceptance Scenarios**:

1. **Given** a pending payment, **When** Stripe notifies that its page expired, **Then** the payment and its beers are expired and the places are free at once.
2. **Given** a pending payment past its time limit for which nothing arrived, **When** a few minutes pass, **Then** the system marks it as expired by itself.
3. **Given** a payment already paid or cancelled, **When** an expiry arrives, **Then** nothing changes.

---

### User Story 74 - Charged but not registered (Priority: P2)

When a payment arrives and its beers can no longer enter, both sides know what happened and what to do.

**Why this priority**: It is rare, but someone has paid for nothing.

**Independent Test**: Let a payment expire, fill the competition, deliver its confirmation and look at both mailboxes and the payment page.

**Acceptance Scenarios**:

1. **Given** a payment whose places expired and a competition with room for all its beers, **When** its confirmation arrives, **Then** the beers are registered as in User Story 72.
2. **Given** the same without room for all of them, **When** it arrives, **Then** none is registered, and the organizer gets an email with the competition, the brewer, the beers, the amount and the reference to find the charge in Stripe and return it.
3. **Given** that case, **When** the brewer looks at the payment, **Then** they see that it was charged, that the beers are not registered and that the organizer has to return the money; they also get an email saying so.
4. **Given** the notification is repeated, **When** it arrives again, **Then** no other email is sent.

### Edge Cases

- **Confirmation and expiry at the same time**: only one wins. If the expiry does, the confirmation is a late one.
- **Confirmation and cancellation at the same time**: a payment cancelled by the brewer is never revived. If it was charged anyway, it has to be returned.
- **The competition has started its evaluation**: its beers can no longer be seated, so the payment has to be returned, even if it was made in time.
- **The category of an expired beer was removed meanwhile**: there is no place for it, so the payment has to be returned.
- **The brewer registered other beers after the expiry**: they count towards the 10 of the brewer; if the late ones do not fit, the payment has to be returned.
- **The page was completed but the money has not arrived**: nothing is confirmed. Only cards are accepted, so it is not expected.
- **A notification about a payment BirraPoint does not know**: it is accepted and ignored.
- **The emails cannot be sent**: they are retried; the state of the payment does not depend on them.

## Requirements *(mandatory)*

### Functional Requirements

**Confirming**

- **FR-309**: When Stripe notifies that a pending payment was paid, all its beers MUST become registered and the payment paid, all or none. Nothing else MAY confirm a payment.
- **FR-310**: Before that, the account, the page, the amount and the currency MUST match those stored. If not, nothing MUST change and it MUST be logged without personal data, keys or the content of the notification.
- **FR-311**: Repeated, simultaneous and out-of-order notifications MUST have the effect of one.
- **FR-312**: The payment MUST keep Stripe's reference of the charge and when it was confirmed.
- **FR-313**: The confirmation email (FR-244) MUST be sent once the beers are registered, one per payment.
- **FR-314**: From then on the beers MUST behave as any registered beer: organizer's list, tables, conflict checks, Best of Show mark (FR-226), judging and results.

**Expiring**

- **FR-315**: When Stripe notifies that the page of a pending payment expired, the payment and its beers MUST become expired.
- **FR-316**: A pending payment past its time limit MUST be marked as expired by the system about 10 minutes later at most, without a notification or anybody using the application.

**Late payments**

- **FR-317**: A confirmation for an expired payment MUST register its beers if the competition is still published and not in evaluation, all of them fit in the entry limit and in the brewer's 10, and their categories still exist. The registration window does not matter, because the places were taken in time. **Amends** ADR-0052, rule 4.
- **FR-318**: If they cannot be registered, or the brewer had cancelled, no beer MUST change and the payment MUST be kept as charged and to be returned. The return is made by hand in Stripe.
- **FR-319**: In that case the organizer MUST get an email with the competition, the brewer, the beers, the amount and the reference of the charge, and the brewer another that says that the beers are not registered and that the organizer has to return the money. One of each per payment, without blind codes.
- **FR-320**: The payment page and "Mis cervezas" MUST show that state, with a text that does not suggest paying again.

**Around it**

- **FR-321**: Before withdrawing a paid beer, the brewer MUST be told that the money is not returned automatically.
- **FR-322**: Confirming, expiring and leaving a payment to be returned MUST be recorded in the audit log without personal data.
- **FR-323**: No answer to a brewer MAY contain identifiers of Stripe or blind codes (FR-306). The texts MUST be in Spanish and the changed screens meet WCAG 2.1 AA.

### Key Entities

- **Payment**: gains the reference of the charge, when it was confirmed, and the state "charged, to be returned".
- **Beer entry**: goes from waiting for payment to registered or expired, and from expired to registered only by FR-317.
- **Received notification** (#123): one record per notification, now also for payments.

## Success Criteria *(mandatory)*

### Measurable Outcomes

- **SC-105**: 20 simultaneous deliveries of the same confirmation leave one paid payment, its beers registered once and one email.
- **SC-106**: The beers appear as registered less than 5 seconds after the notification arrives, and the open payment page shows it without reloading.
- **SC-107**: With late confirmations competing for the last places, the entry limit is never exceeded.
- **SC-108**: Every payment whose confirmation is accepted ends either with its beers registered or with both sides told.
- **SC-109**: The changed screens have zero automated accessibility violations and are usable at 360 px wide.

## Assumptions

- The status endpoint and the return page the issue names exist since #124; they only gain the new state.
- Stripe repeats for up to three days a notification that is not accepted, so a server that was down gets it later. If the notifications are not configured in Stripe at all, payments expire although they were charged; the deployment guide already asks to configure them.
- The state "to be returned" does not change once the organizer returns the money, because BirraPoint does not read refunds.
- A mismatching notification (FR-310) means a configuration error or an attack, so it is logged for support and not told to the organizer.
- Automated tests use the simulated provider. The check against real Stripe is still pending, as in #123 and #124.

## Out of Scope

- Automatic refunds and disputes; payment status in the organizer's panel (#132); payment methods other than cards.
