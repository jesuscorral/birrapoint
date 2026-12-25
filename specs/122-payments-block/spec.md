# Feature Specification: Payments building block

**Feature Branch**: `feature/122-payments-block`

**Created**: 2026-12-25

**Status**: Approved

**Input**: GitHub issue #122, child of #178. Paid competitions need a way to charge brewers on behalf of the organizer. This issue delivers the reusable piece and its secrets. Nothing changes yet for organizers or brewers: onboarding is #123, paid entries #124 and the webhook #125.

**Depends on**: #116 (merged): constitution v1.8.0 approves Stripe, Connect with direct charges, hosted Checkout and `Stripe.net`; ADR-0052 fixes the payment rules.

## User Scenarios & Testing *(mandatory)*

### User Story 52 - Build and test paid flows without the real provider (Priority: P1)

A developer of #123 to #125 connects organizers, starts payments and reads the provider's notifications through one interface, and tests all of it without network or keys.

**Why this priority**: The three paid issues depend on it.

**Independent Test**: Run the block's tests offline. Then, with test-mode keys, receive one signed test event locally by following the documentation.

**Acceptance Scenarios**:

1. **Given** the simulated provider, **When** a test creates a connected account, a payment page and a payment notification, **Then** it gets predictable answers without network access.
2. **Given** a payment request sent twice with the same key, **When** the provider receives both, **Then** only one payment page exists.
3. **Given** a notification with a wrong, missing or old signature, **When** it is read, **Then** it is refused and none of its content is returned.
4. **Given** an environment without payment keys, **When** the application starts, **Then** it works as today, and only an attempt to use payments fails, with a clear error.

---

### User Story 53 - Deploy the payment secrets safely (Priority: P2)

An operator supplies the two payment secrets once and the API receives them from the cloud's secret store.

**Why this priority**: Needed before the first paid competition, not before the code.

**Independent Test**: The infrastructure tests show both secrets in the store of each cloud and in no plain setting.

**Acceptance Scenarios**:

1. **Given** a deployment on Azure or AWS with both secrets, **When** it is planned, **Then** they are placed in the secret store and only the API can read them.
2. **Given** a deployment without them, **When** it is planned, **Then** it still succeeds and payments stay off.
3. **Given** only one of the two, **When** it is planned, **Then** it is refused with a message that names the missing one.

### Edge Cases

- **The provider is down or slow**: the caller gets a payment error it can tell apart from a rejected request, within a bounded time.
- **An unknown type of notification with a valid signature**: it is returned as unknown, not as an error.
- **A test key in production, or a live key locally**: refused at start.

## Requirements *(mandatory)*

### Functional Requirements

- **FR-206**: There MUST be one reusable payment interface that: creates a connected account and its onboarding link, reads whether the account can charge, creates a hosted payment page as a direct charge to that account, expires a payment page, and verifies and reads a notification.
- **FR-207**: A payment page request MUST carry the connected account, the amount per unit in cents, the currency, the quantity, a repeat-safe key, metadata, an expiry and optionally an application fee. The page MUST accept cards only: methods that confirm days later (SEPA debit, for example) would charge the brewer after the 30-minute reservation is gone, and their `async_payment_*` notifications are not read. Allowing them means reading both and amending ADR-0052.
- **FR-208**: A notification MUST be read only after its signature is verified over the exact bytes received.
- **FR-209**: The interface MUST know nothing about BirraPoint: no competitions, beers or roles.
- **FR-210**: There MUST be a simulated provider for automated tests. It MUST NOT be usable in production.
- **FR-211**: Card data MUST never reach BirraPoint. Keys, signatures and notification bodies MUST never be logged.
- **FR-212**: Both secrets MUST come from local parameters in development and from the cloud's secret store in Azure and AWS. They are optional together; without them payments are off.
- **FR-213**: The documentation MUST explain how to receive test notifications locally.

### Key Entities

None stored. Payment records belong to #124 and #125.

## Success Criteria *(mandatory)*

### Measurable Outcomes

- **SC-076**: 100% of the operations of FR-206 are covered by tests that run without network or keys.
- **SC-077**: No secret appears in the repository, in plain settings or in the logs, checked by automated tests.
- **SC-078**: A developer with a test account receives a first test notification in under 10 minutes by following the documentation.

## Assumptions

- "Expire a payment page" is not in the issue. ADR-0052 (rule 8) needs it for withdrawals.
- The kind of connected account is decided in #123. The interface does not fix it.
- Creating the Stripe platform account and its test keys is a human task. Without it, scenario SC-078 stays unverified.
- **SC-078 and the last step of the independent test of US52 cannot be checked in this issue**: the endpoint that receives the notifications arrives with #125, and there is no Stripe test account yet. They are checked there. Until then the signature check is covered by the block's tests.
- Nothing is applied to a cloud account.

## Out of Scope

- Endpoints, screens, stored payments (#123 to #125), refunds and invoices.
