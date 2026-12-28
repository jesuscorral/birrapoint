# Tasks: Payment confirmation

**Input**: [spec.md](spec.md), [plan.md](plan.md), living contracts. Tests come first and must fail before the code. Owners: MS main session, DK docs-keeper.

## Phase 1: Foundational

- [ ] T001 [P] (MS) Failing tests in `tests/BuildingBlocks/BuildingBlocks.Payments.Tests/`, then `PaymentIntentId` in `src/BuildingBlocks/BuildingBlocks.Payments/` (FR-312)
- [ ] T002 [P] (MS) Failing test, then the delay of `IOutboxPublisher` in `src/BirraPoint.Common/Messaging/` (R-125-7)
- [ ] T003 (MS) Failing unit tests, then the transitions of `EntryPayment` and `BeerEntry`, their domain events and configuration in `src/Modules/BirraPoint.Organization/` (R-125-5, R-125-9)
- [ ] T004 (MS) Migration in `src/Modules/BirraPoint.Organization/Persistence/Migrations/`; review with `migration-safety`; closed lists in the schema and startup tests

## Phase 2: User Story 72 - My beers are in once I pay (P1)

- [ ] T005 [US72] (MS) Failing API tests in `tests/BirraPoint.Api.IntegrationTests/Modules/Organization/EntryPayments/ConfirmPaymentApiTests.cs`: confirmed, repeated, simultaneous, mismatches, unknown and unpaid page, email, Best of Show, organizer's list, audit, logs (FR-309 to FR-314, FR-322, FR-323)
- [ ] T006 [US72] (MS) `EntryPayments/Shared/PaymentSettler.cs` and `PaymentNotifications/Receive/Handler.cs`
- [ ] T007 [P] [US72] (MS) `status` of the payment in `Entries/Shared/EntryViews.cs`; failing Jest tests, then the warning when withdrawing a paid beer in `src/Birrapoint.Web/src/app/features/brewer/brewer-entries.component.ts` (FR-321)

## Phase 3: User Story 73 - Places nobody pays for are free again (P1)

- [ ] T008 [US73] (MS) Failing API tests in `EntryPayments/ExpirePaymentApiTests.cs`: by notification, by message, early, paid, cancelled, form sent again (FR-315, FR-316)
- [ ] T009 [US73] (MS) Expiry in the settler, `EntryPayments/Jobs/ExpireEntryPayment` and its consumer, and the domain-event handler that stages it

## Phase 4: User Story 74 - Charged but not registered (P2)

- [ ] T010 [US74] (MS) Failing API tests in `EntryPayments/LatePaymentApiTests.cs`: with and without room, brewer's 10, category removed, evaluation started, cancelled, late ones competing, one email to each side (FR-317 to FR-320)
- [ ] T011 [US74] (MS) Late rules in the settler, `EntryPayments/Jobs/SendRefundNotice`, its consumer and emails, `EntryPayments/{Continue,Cancel}`
- [ ] T012 [P] [US74] (MS) Failing Jest tests, then `RefundDue` in `brewer-payment.component.ts` and `brewer-entries.component.ts` (FR-320)

## Phase 5: End to end and polish

- [ ] T013 (MS) Endpoint of the simulated provider in `src/BirraPoint.Host/`, with its test (R-125-13)
- [ ] T014 (MS) `src/Birrapoint.Web/e2e/us72-payment-confirmation.spec.ts` for quickstart scenario 69, with axe and 360 px (SC-106, SC-109)
- [ ] T015 (DK) `Docs/arquitectura_viva.md`, `Docs/modules.md`, ADR-0052 (rule 4, new state, expiry by delayed message), runbook step for returning a payment in `Docs/deployment/`
- [ ] T016 (MS) Gates: affected tests, one full integration run, lint, format, `build:budget`, `e2e:smoke`, the new spec and us68

## Dependencies

T001 to T004 → the rest. T005 → T006 → T008 and T010; T008 → T009; T010 → T011. T007 and T012 need only the contract. T006, T009, T011, T012 and T013 → T014. T014 → T016.
