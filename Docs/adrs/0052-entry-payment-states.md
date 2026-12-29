# 0052 - Entry payment states and webhook idempotency

**Status:** Accepted (amended 2026-12-28: late confirmations, `RefundDue`, expiry by delayed message; see below)
**Date:** 2026-12-22

## Context

In a paid competition a beer is registered only once it is paid. The brewer pays on Stripe's hosted page, so the confirmation arrives later and by another route, possibly twice, late or never. The entry limit must not be oversold meanwhile.

## Decision

**States of `BeerEntry`**

| From | To | Trigger |
|---|---|---|
| (new) | `Registered` | free competition |
| (new) | `PendingPayment` | paid competition |
| `PendingPayment` | `Registered` | payment confirmed by webhook |
| `PendingPayment` | `Expired` | `checkout.session.expired`, or the expiry message |
| `Expired` | `Registered` | late confirmation with room (rule 4) |
| `PendingPayment`, `Registered` | `Withdrawn` | the brewer, while editing is allowed |
| `Expired` | `Withdrawn` | the brewer's own cancellation, whose page expired first (see the amendment) |

`Withdrawn` is final; `Expired` is left only by rule 4 and by that cancellation. A retry before expiry reopens the same Checkout Session and does not extend the reservation. After expiry the brewer registers again. The children's issues name only the other three states, so `Expired` is an addition.

A `PendingPayment` entry past its time limit is read as `Expired`, stored as such or not yet.

Refinements from "Mis cervezas":

- Editing is allowed while the competition is `Active`, the registration window is open and the beer is at no table.
- A withdrawn entry keeps its row and blind code, counts for no limit and is left out of every other query. It loses its category if that category is removed.
- Stale edits are detected with a `Version` counter of the brewer's edits, not the PostgreSQL row version, which also changes when Best of Show is recalculated.
- Withdrawing and seating lock the entry's row (competition, then judges, then entries by id), so an entry is never both.

**Rules**

1. Only `Registered` entries reach tables, judges and results. The limit counts `Registered` plus `PendingPayment` that has not expired.
2. **The webhook is the only confirmation.** The return page reads the state and never changes it.
3. **Expiry:** the Checkout Session expires after 30 minutes, the minimum Stripe allows. The entry's own expiry is a few minutes later, so a session cannot be paid after its place was released. A delayed message (ADR-0047), one per payment, covers a webhook that never arrives. A payment has at most one session: a new one would last at least 30 minutes more and outlive the reservation.
4. **A late confirmation** (delivered after the places expired) registers the beers if the competition is still `Active`, all of them fit in the entry limit and the brewer's 10, and their categories and styles are still offered. The registration window does not matter. Otherwise, and always after a cancellation, no beer is registered: the payment is `RefundDue`, the organizer and the brewer are told, and the refund is manual.
5. **Idempotency, twice:** a `StripeWebhookEvent` table with a unique event id, written in the same transaction as the change, and a guard on the current state. A repeated event answers `200` and does nothing.
6. **Before confirming**, the connected account, the amount and the currency must match the stored payment record. The price always comes from the server.
7. **Creating a session** uses an idempotency key derived from the payment record, so a double click does not open two payments.
8. **Withdrawing a `PendingPayment` entry** expires its Checkout Session in Stripe, so it can no longer be paid. If the payment got there first, rule 4 applies. The whole payment is cancelled (see the notes).
9. **Withdrawing a paid entry** gives no automatic refund. The organizer decides and refunds by hand in Stripe.
10. **Cards only.** The payment page offers no other method. Methods that confirm days later (SEPA debit, for example) would charge the brewer after the 30-minute reservation is gone, and the payment block does not read the `checkout.session.async_payment_*` events. Allowing them means reading both (`succeeded` and `failed`) and amending this ADR.

**Account notifications.** Rule 5 is in place for `account.updated`: the `StripeWebhookEvents` table (Organization) holds the event id, written in the transaction of the change; events without effect are not stored. The status carried by the event is not used. It is read again from Stripe while the organizer's row is locked, so notifications that arrive out of order cannot leave an old status. The cost is a call to Stripe inside the transaction; if it fails, nothing is stored and Stripe repeats the event.

## Notes from the paid flow (#124)

- **Blind code**: assigned when the entry is created, also while `PendingPayment`.
- **One payment per form** (`EntryPayment`). Cancelling it, also by withdrawing one of its beers, closes the page in Stripe and withdraws all its beers. A beer waiting for payment cannot be withdrawn alone.
- **Times** (refines rule 3): the page takes payment for 31 minutes, because Stripe counts its 30-minute minimum from when it creates the page. The place is kept 35.
- **Expiry by time**: "holds a place" is `Registered`, or `PendingPayment` before its limit. Nothing has to run to free a place.
- **No lock while Stripe answers**: the reservation is committed first. If the page cannot be opened, payment and entries are deleted.
- **Price**: locked from the first entry that holds a place; it can change again when none does.
- **Account that cannot charge**: registration is paused. The stored status is used; Stripe is not asked.

## Amendment (2026-12-28): confirming and expiring

Rule 4 used to refuse every late confirmation. The places of a late payer are often still free, and registering then avoids a manual refund.

- **Payment states**: `Pending` to `Paid`, `Expired`, `Cancelled` or `RefundDue`; `Expired` to `Paid`, `RefundDue` or `Cancelled`; `Cancelled` to `RefundDue`. `Paid` and `RefundDue` are final. BirraPoint does not read refunds, so `RefundDue` stays after the money is returned.
- **Cancelling** closes the page, which makes Stripe notify that it expired. If that is applied before the cancellation ends, `Expired` becomes `Cancelled`, because the brewer withdrew. Only a cancellation already under way does this; cancelling an expired payment changes nothing.
- **In time** needs no new count of places, but the competition must still be `Active`; if not, the payment is `RefundDue`.
- **Expiry by delayed message**: `organization.expire-entry-payment` is staged with the reservation and delivered at `ReservedUntil`. A periodic job would keep the cloud database awake (ADR-0025). Where the transport polls every 10 minutes, the stored state can lag that much; the places are free on time, because that is computed.

## Consequences

- An abandoned payment holds its places for about half an hour. In a nearly full competition others see it as full for that time.
- A charge without an entry is possible, though rare (rules 4 and 8). The notices are one email to each side, and the runbook step is in `Docs/deployment/{azure,aws}.md`.
- If Stripe is not configured to send the notifications, charged payments expire without notice.

## Alternatives considered

- **A new session on each retry**: two sessions could be payable at once, and the last one could be paid after the place was released.
- **Create the entry only after payment**: the limit could be exceeded between payment and confirmation, and the data would have to live in Stripe metadata.
- **Confirm from the return page**: a brewer who closes the tab after paying would never be registered.
