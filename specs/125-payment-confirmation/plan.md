# Implementation Plan: Payment confirmation

**Branch**: `feature/125-payment-confirmation` | **Date**: 2026-12-28 | **Spec**: [spec.md](./spec.md)

## Summary

The signed webhook of #123 also reads the notifications of payment pages. A confirmation registers the beers of the payment, an expiry releases them, and a charge that can no longer become beers is kept as `RefundDue`, with an email to each side. A message staged with each reservation and delivered when it ends expires what Stripe never notified.

## Technical Context

**Stack**: C# 14 / .NET 10, Angular 20. No new dependency. **Storage**: `PaymentIntentId` and `ConfirmedAt`, nullable, in `EntryPayments`; one migration in Organization. No existing row changes.

**Contracts**, amended with this plan: [`rest-api.md`](../001-birrapoint-mvp/contracts/rest-api.md) §Brewer payments and §Payment notifications, [`data-model.md`](../001-birrapoint-mvp/data-model.md), [`integration-events.md`](../001-birrapoint-mvp/contracts/integration-events.md) §Background messages, [`quickstart.md`](../001-birrapoint-mvp/quickstart.md) scenario 69. Rules: [ADR-0052](../../Docs/adrs/0052-entry-payment-states.md), rule 4 amended.

## Constitution Check

| Gate | Status |
|---|---|
| Security (VII) | Pass with v1.9.0, which approves anonymous endpoints that production never maps (R-125-13): only a signed notification confirms, and account, page, amount and currency are compared with what was stored. No Stripe identifier reaches a brewer or the logs. |
| Contract-first / TDD | Pass. |
| Anonymity (BR-01) | Pass: no judge payload changes; the emails carry no blind codes. |
| Accessibility (VIII) | Pass: axe on the new states. |
| Performance (IX) | Pass: the webhook only uses the database for payments; emails go through the bus. |
| State machine | Not affected. |

## Decisions

| # | Decision | Reason |
|---|---|---|
| R-125-1 | The payment is found by its page id, never by the metadata | The page id is unique and stored by the server |
| R-125-2 | One transaction: event id, competition lock, payment lock, change. The locks are taken in the order of registering and cancelling. The event row is stored only if something changed | FR-311: the event id stops repeats and the state of the payment stops different events with the same meaning. One lock order means no deadlocks |
| R-125-3 | A payment in time registers its beers without counting places; a late one counts them again, under the lock | FR-317, SC-107. In time, its places are already counted |
| R-125-4 | "Late" is `StatusAt(now) == Expired`, marked or not. Late beers also need their category and its style to be still offered | A place is free from `ReservedUntil` on, whoever marks it (FR-299). An expired beer does not stop the organizer from removing its category |
| R-125-5 | New payment state `RefundDue`, final. Its beers end `Expired`, or stay `Withdrawn` if the brewer cancelled | FR-318, FR-320. The beers need no new state |
| R-125-6 | A mismatch, an unknown page or a completed page without money → `200`, a warning in the log with the kind of mismatch and our payment id, nothing stored | Repeating it would not help. The log carries no amounts, accounts or content (FR-310) |
| R-125-7 | Expiry is one message per payment, staged with the reservation and delivered at `ReservedUntil`. `IOutboxPublisher` gains an optional delay, kept by the outbox and the SQL transport | There is no periodic work in the system, and one would keep the cloud database awake (ADR-0025). In the cloud the transport looks for due messages every 10 minutes, hence FR-316 |
| R-125-8 | The expiry does nothing if the payment is no longer pending. If it arrives early, it is sent again for the time left | Cancelled and paid payments keep their message: harmless |
| R-125-9 | A reservation whose page was never opened can be started again also once expired | Otherwise the expiry would leave the same form answered with expired beers for ever |
| R-125-10 | Confirming raises the existing `ConfirmBeers`, after which the Best of Show marks are recalculated | FR-313, FR-314, left ready in #124 |
| R-125-11 | One message per recipient of the refund notice (`organization.send-refund-notice` with `Organizer` or `Brewer`) | If one email fails, repeating it does not send the other again (FR-319) |
| R-125-12 | `GET /me/entries` returns `payment` with its `status` for every beer whose payment is pending, paid or to be returned | The page needs it for FR-320 and for the warning of FR-321 |
| R-125-13 | `POST /api/v1/simulated-payments/{checkoutId}/{paid\|expired}`, mapped only with the simulated provider, returns the signed notification that Stripe would send. The caller posts it to the webhook | Without it no E2E or local test can pay. The simulated provider is refused in production at startup (FR-212), and nothing changes until the webhook verifies the signature |
| R-125-14 | A cancellation that closed the page also moves `Expired` to `Cancelled` | Stripe notifies the page that the cancellation closed, maybe before it ends; the brewer withdrew, so the beers end `Withdrawn` and it is audited |

## Approach

**Payments block**: `CheckoutNotification` gains `PaymentIntentId`; the simulator sends one.

**Common**: delay in `IOutboxPublisher`.

**API** (Organization): transitions in `EntryPayment` and `BeerEntry`; `EntryPayments/Shared/PaymentSettler` (confirm, expire, late rules) used by `PaymentNotifications/Receive` and by the consumer `EntryPayments/Jobs/ExpireEntryPayment`; `EntryPayments/Jobs/SendRefundNotice` and its emails; domain events and handlers; `Entries/Shared/EntryViews`, `EntryPayments/{Continue,Cancel}`; migration.

**Host**: the endpoint of R-125-13.

**PWA**: state `RefundDue` in the payment page and in "Mis cervezas", warning when withdrawing a paid beer.

## Test strategy

- **Unit**: transitions of the payment and the beers.
- **API**: paid, repeated, 20 at once, different events for one payment, mismatches (account, amount, currency), unknown page, unpaid page; expiry by notification and by message, and after paying or cancelling; late with and without room, brewer's 10, category removed, evaluation started, cancelled; several late ones for the last place; emails (one of each, no blind codes, no Stripe identifier for the brewer); logs without sensitive data; Best of Show mark; audit.
- **Messaging**: a delayed message is stored with its time and is not delivered before.
- **PWA** (Jest): the new state in both screens and the warning.
- **E2E**: new `us72-payment-confirmation.spec.ts` for scenario 69: pay, see it confirmed without reloading, axe and 360 px, and a late payment without room.

## Changes to existing tests

Closed lists gain the new items: schema columns, startup migration and anonymous endpoints (only with the simulator, as tests run). `MarkPaidAsync` in the test helpers is replaced by a real confirmation. No existing E2E file changes.

## Risks

- **Not checked against real Stripe**, as in #123 and #124. It should be done with a test account before the first release with prices.
- **Webhook not configured in Stripe**: charged payments expire without notice (accepted in the spec).
- **Cloud delay**: the mark of FR-316 can take about 10 minutes. The places are free from the first moment, because that is computed (FR-299).
