# Implementation Plan: Paid entries

**Branch**: `feature/124-paid-entries` | **Date**: 2026-12-28 | **Spec**: [spec.md](./spec.md)

## Summary

`Competition` gains a price. Registering in a competition with a price creates the beers as `PendingPayment` plus one `EntryPayment`, and then opens a Checkout page as a direct charge to the organizer. The brewer reads, continues or cancels the payment under `/me/payments`. Whether a place is held is computed from the state and the time limit, so nothing has to run for a reservation to end.

## Technical Context

**Stack**: C# 14 / .NET 10, Angular 20. No new dependency. **Storage**: new table `EntryPayments`; `PricePerBeerCents` in `Competitions`; `PaymentId` and `ReservedUntil` in `BeerEntries`; one migration in Organization. No existing row changes.

**Contracts**: [`rest-api.md`](../001-birrapoint-mvp/contracts/rest-api.md) §Brewer registration and §Brewer payments, [`data-model.md`](../001-birrapoint-mvp/data-model.md), [`quickstart.md`](../001-birrapoint-mvp/quickstart.md) scenario 68, amended with this plan. Rules: [ADR-0052](../../Docs/adrs/0052-entry-payment-states.md).

## Constitution Check

| Gate | Status |
|---|---|
| Security (VII) | Pass: `BREWER` policy and own payments only (`404` otherwise). The amount and the return addresses come from the server. No Stripe identifier is returned or logged. |
| Contract-first / TDD | Pass. |
| Anonymity (BR-01) | Pass: judges only reach `Registered` entries; no judge payload changes. |
| Accessibility (VIII) | Pass: axe on every new state. |
| Performance (IX) | Reads come from the database. Registering with a price and cancelling wait for Stripe, so the 500 ms write budget does not apply to them; the page shows progress. |
| State machine | Not affected; publishing gains one condition. |

## Decisions

| # | Decision | Reason |
|---|---|---|
| R-124-1 | One table `EntryPayments`: competition, participant, submission, unit price, quantity, currency, connected account, state, page id and address, `PayUntil`, `ReservedUntil`. The entries point to it | #125 must compare account, amount and currency with what was stored (ADR-0052 rule 6), also if the organizer's data changes later |
| R-124-2 | Registering runs in three steps: reserve under the competition's lock and commit; ask Stripe for the page with no lock held; store the page | Holding the lock while Stripe answers would queue every other brewer and the organizer behind each payment |
| R-124-3 | If the page cannot be created, the payment and its entries are deleted, unless another send of the same form already stored a page. The brewer's details stay | FR-297. If Stripe did create the page, nobody knows its address and it expires alone |
| R-124-4 | A repeated form finds the payment by `submissionId`. With a page, it returns it; without one (the process stopped halfway, or two sends at once) it asks Stripe again with the same key and values | FR-296. The key is `entry-payment-{id}`; limits are stored to the second, because a repeat must be identical |
| R-124-5 | `PayUntil` is 31 minutes after the reservation and `ReservedUntil` 35 | Stripe demands at least 30 minutes counted by its own clock; 4 minutes remain so that no paid page is left without its place (FR-300) |
| R-124-6 | "Holds a place" is one shared expression: `Registered`, or `PendingPayment` with `ReservedUntil` in the future. It replaces `Status == Registered` only where places are counted: limit, the brewer's 10, `Full`, categories in use, price lock. Every other query keeps `Registered` | FR-299 and FR-301 with one definition. Until #125 marks them, late entries stay `PendingPayment` in the table and are shown as expired |
| R-124-7 | The stored status of the account decides price, publishing and pause. No call to Stripe is made | The webhook keeps it up to date (FR-282). If it is behind, Stripe refuses the page and FR-297 applies |
| R-124-8 | The price travels in `POST`/`PUT /competitions`, normalised to `null` when zero. `PUT` now locks the competition's row | A price change and a first registration cannot cross (FR-291) |
| R-124-9 | The form sends `pricePerBeerCents`, the price it showed. If it differs: `409 price-changed` with the current one | FR-294: nobody pays an amount they did not see |
| R-124-10 | Continuing returns the stored address, without calling Stripe | FR-302 |
| R-124-11 | Cancelling closes the page in Stripe first and then withdraws the entries under the lock. If Stripe refuses to close it, its state is read: expired goes on, paid answers `409 payment-not-pending`. The payments block gains `GetCheckoutStateAsync` | FR-303: never withdraw while the page can be paid. #125 can use the same reading |
| R-124-12 | `POST /me/entries/{id}/withdraw` refuses a pending beer (`entry-locked`, `payment-pending`); the page offers cancelling the payment instead | One way to cancel, always with the list of beers in sight |
| R-124-13 | Return addresses are `Frontend:BaseUrl` + `/brewer/payments/{id}?checkout=success` or `=cancel`. The marker only chooses the first words of the page; the state always comes from the API | FR-295, FR-304 |
| R-124-14 | The return page asks every 3 s for 2 minutes, then offers a button | A slow webhook does not leave a page polling for ever |
| R-124-15 | The registration event that sends the confirmation email is raised only when the beers are born `Registered`. Best of Show is calculated for registered beers only | #125 raises it and recalculates on confirming (FR-293) |

## Approach

**Payments block**: `GetCheckoutStateAsync` in the gateway and its three implementations.

**API** (Organization): `EntryPayment`, `PlaceHolding` (R-124-6), changes in `Competition` and `BeerEntry`; `Entries/Register` split into reservation and page opening (`Entries/Shared/CheckoutOpener`); new area `EntryPayments/{Get,Continue,Cancel}`; prices in `Competitions/{Create,Update,Get,ChangeState}`, `Entries/{GetForm,ListMine,GetMine,Withdraw}` and `PublicCompetitions/GetBySlug`; errors; migration.

**PWA**: price in the details step and in the public page; summary, pause and jump to Stripe in the registration form; new `features/brewer/brewer-payment.component.ts` at `/brewer/payments/:id`; states and actions in "Mis cervezas"; `core/api/entry-payments-api.service.ts`; URNs and Spanish messages.

## Test strategy

- **Unit**: price rules, publishing, payment transitions and limits.
- **API**: price with and without an account, locked price; amount computed by the server, altered price, zero price and unchanged free flow; 20 forms for 5 places; double and simultaneous sends; Stripe down, refused, and process stopped between steps; expiry by time; continue; cancel (also paid meanwhile, and Stripe down); other brewers and roles; nothing of Stripe or blind codes in the answers; tables and organizer lists without pending beers.
- **PWA** (Jest): price field, summary, pause, price changed, every state of the return page, end of the polling, "Mis cervezas".
- **E2E**: new `us68-paid-entries.spec.ts` for scenario 68 with axe and 360 px, on the simulated provider. The paid state cannot be reached until #125; Jest covers its screen.

## Changes to existing tests

Closed lists and exact shapes gain the new items: schema, startup migration and the fields of the public detail. The fakes of the payments gateway gain a method. No existing E2E file changes.

## Risks

- **#124 without #125**: a real payment would be charged and never confirmed. Do not release between both.
- **Not checked against real Stripe**, as in #123.
- **A brewer can hold places without paying** by registering and cancelling again. Limited to 10 beers per account and accepted in ADR-0052.
