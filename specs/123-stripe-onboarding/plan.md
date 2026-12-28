# Implementation Plan: Connect an organizer's Stripe account

**Branch**: `feature/123-stripe-onboarding` | **Date**: 2026-12-28 | **Spec**: [spec.md](./spec.md)

## Summary

Three endpoints for the organizer (read, connect, refresh), one signed webhook, and a page "Cobros". The connected account and its last known status live on `Organizer`. Every status change reads the current state from Stripe under a lock on the organizer's row, so the order of the notifications does not matter.

## Technical Context

**Stack**: C# 14 / .NET 10, Angular 20. No new dependency (`Stripe.net` 53.3.0 is already in the payments block). **Storage**: three columns on `Organizers`, new table `StripeWebhookEvents`, one migration in Organization.

**Contracts**: [`rest-api.md`](../001-birrapoint-mvp/contracts/rest-api.md) §Payment account, [`data-model.md`](../001-birrapoint-mvp/data-model.md), [`quickstart.md`](../001-birrapoint-mvp/quickstart.md) §Payments and scenario 65, amended with this plan. Rules: [ADR-0052](../../Docs/adrs/0052-entry-payment-states.md).

## Constitution Check

| Gate | Status |
|---|---|
| Security (VII) | Pass: `ORGANIZER` policy, own account only; the webhook is the second anonymous exception the constitution names, and checks the signature first. No key, body, signature or account id is logged or returned. |
| Contract-first / TDD | Pass. |
| Accessibility (VIII) | Pass: axe on the four statuses and the error (FR-287). |
| Performance (IX) | Reads come from the database. Connecting and refreshing wait for Stripe, so the write budget (500 ms) does not apply to them; the page shows progress. |
| Anonymity, state machine | Not affected. |

## Decisions

| # | Decision | Reason |
|---|---|---|
| R-123-1 | The account is created with Accounts v2 (`POST /v2/core/accounts`): full Dashboard, fees and losses collected by Stripe, country `es`, `card_payments` requested. This replaces `POST /v1/accounts` in the payments block | Stripe asks new platforms to use v2, and v1 creation has to be enabled apart. The link, the status and `account.updated` stay on v1, which Stripe supports for v2 accounts (FR-278, FR-288) |
| R-123-2 | Connecting locks the organizer's row, creates the account only if there is none, stores it and commits; the link is created afterwards. The idempotency key derives from the organizer's id | One account with a double click or two tabs (FR-277); a lost answer returns the same account |
| R-123-3 | A refresh, from the page or from a notification, locks the row, reads the status from Stripe and stores it. The status inside the notification is not used | Two refreshes cannot finish in the wrong order (FR-282) |
| R-123-4 | `GET` returns what is stored; `POST .../refresh` asks Stripe and says with `refreshed` whether it answered | Reading has no side effects, and #124 uses the stored value |
| R-123-5 | The webhook stores the event id with `INSERT ... ON CONFLICT DO NOTHING` in the transaction of the change. A simultaneous repeat waits and then finds it. Events without effect are not stored | FR-284. If Stripe cannot be read, nothing is stored and the answer is `503`, so Stripe repeats it |
| R-123-6 | A notification counts only when its origin account, the account it describes and the one of an organizer are the same | FR-285 |
| R-123-7 | One new error, `payments-unavailable` (`503`), with `retryable`: true when Stripe does not answer, false without keys or when Stripe refuses the request | The page only offers a retry when it helps |
| R-123-8 | `OrganizerResolver` links a record by email only when the email is verified, otherwise `409 email-not-verified`. It also applies when creating a competition. Connecting requires a verified email in every case | FR-280. Otherwise creating a competition would be a way round it |
| R-123-9 | Return and refresh addresses are `Frontend:BaseUrl` plus `/organizer/payments?stripe=return` or `?stripe=expired`. An expired link shows a notice and the button, and does not redirect alone | FR-279; no redirect loop |
| R-123-10 | `IAuditWriter` gains a variant with an explicit actor. The webhook records as `stripe-webhook` | A notification has no session to take the actor from (FR-286) |
| R-123-11 | Connect and refresh share a limit of 10 requests per minute and account. The webhook accepts up to 256 KB and has no limit per client | Each call holds a connection while Stripe answers. Stripe sends its bursts from few addresses |
| R-123-12 | The simulated provider honours the idempotency key when creating accounts, survives a restart (ids are not reused, a known id is accepted again) and can be given a status. `e2e:stack` starts the stack with it | The four statuses can be tested, and the E2E goes through the real API |

**The four statuses**: no account → not connected; details not submitted → incomplete; submitted without charges → under review; charges enabled → ready. The API returns the three facts and the page derives the words. An account that Stripe disables later looks the same as one under review, so that text covers both: "Ahora no puedes cobrar. Stripe está revisando tus datos o necesita más información", with the button to continue in Stripe.

## Approach

**Payments block**: `StripePaymentGateway` (v2 creation), `ConnectedAccountRequest`, `SimulatedPaymentGateway`, `IPaymentSimulator`.

**API** (Organization): areas `PaymentAccounts/{Get,Connect,Refresh}` and `PaymentNotifications/Receive`; `Organizer` gains `ConnectStripeAccount` and `UpdateStripeStatus`; `StripeWebhookEvent`; migration; `OrganizerResolver`; error type. **Host**: rate-limit policy. **Audit block**: explicit actor.

**PWA**: `features/organizer-payments` (lazy, `/organizer/payments`), `core/api/payment-account-api.service.ts`, new URN, link from the dashboard.

**AppHost and scripts**: the AppHost passes `Payments:Provider` to the API when it is set; `e2e-stack.mjs` sets `Simulated`.

## Test strategy

- **Block** (offline): request sent to `/v2/core/accounts`, simulator.
- **API**: each status; refusal without the role; one account with simultaneous attempts and after a lost answer; provider down and no keys; unverified email; signature missing, wrong, old and body changed; repeated and simultaneous notifications; unknown type, unknown account, mismatched origin; out of order; failure halfway; no account id in the answers; audit.
- **PWA** (Jest): statuses, return, expired link, errors with and without retry.
- **E2E**: new `us65-stripe-onboarding.spec.ts` for scenario 65, with axe. Stripe's page is replaced in the browser.

## Changes to existing tests

`AnonymousEndpointsTests` gains the webhook in its closed list. `OrganizerResolverTests` passes the verified flag. The payments block test that expects `POST /v1/accounts` changes to v2. No existing E2E file changes.

## Risks

- **Not checked against real Stripe**: the v2 creation and the notifications of a v2 account follow the documentation. The check needs the test account with Connect enabled, and is recorded as pending in the PR.
- **An organizer with an unverified email whose identity changed in Keycloak** can no longer create competitions until they verify it. Production already requires verification.
- **A lost answer retried after 30 days** would create a second account, because Stripe forgets the key. The first one stays empty and unused.
