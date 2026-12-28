# Tasks: Paid entries

**Input**: [spec.md](spec.md), [plan.md](plan.md), living contracts. Tests come first and must fail before the code. Owners: MS main session, DK docs-keeper.

## Phase 1: Foundational

- [X] T001 [P] (MS) Failing tests in `tests/BuildingBlocks/BuildingBlocks.Payments.Tests/`, then `GetCheckoutStateAsync` in `src/BuildingBlocks/BuildingBlocks.Payments/` (R-124-11)
- [X] T002 (MS) Failing unit tests, then the price in `Domain/Competition.cs`, `EntryPayment`, the new states of `BeerEntry`, the shared place rule and their configuration in `src/Modules/BirraPoint.Organization/` (FR-289, FR-291, FR-299, FR-300)
- [X] T003 (MS) Migration in `src/Modules/BirraPoint.Organization/Persistence/Migrations/`; review with `migration-safety`; closed lists in the schema and startup tests
- [X] T004 (MS) Errors `payment-account-required`, `price-locked`, `price-changed`, `payments-paused`, `payment-expired`, `payment-not-pending` in `src/Modules/BirraPoint.Organization/Errors/`

## Phase 2: User Story 68 - Set a price per beer (P1)

- [X] T005 [US68] (MS) Failing API tests in `tests/BirraPoint.Api.IntegrationTests/Modules/Organization/`: price limits, zero, account missing or disabled, other details with it disabled, publishing, locked price, race with a registration, audit (FR-307), public page and form (FR-290, FR-292)
- [X] T006 [US68] (MS) `Competitions/{Create,Update,ChangeState}`, `Competitions/Shared/Dtos`, `PublicCompetitions/GetBySlug`, `Entries/GetForm`
- [X] T007 [P] [US68] (MS) Failing Jest tests, then the price in `competition-wizard/steps/details-step.component.ts`, `public-competition-detail.component.ts` and the publishing message of the dashboard; every wizard save sends the price, because `PUT` replaces everything

## Phase 3: User Story 69 - Register and go to pay (P1)

- [X] T008 [US69] (MS) Failing API tests: amount, altered price, free flow, 20 forms for 5 places, repeated and simultaneous sends, Stripe down and refused, process stopped halfway, pause (FR-298), expiry by time, categories in use, no email, organizer lists and tables without pending beers, nothing sensitive in answers and logs (FR-293 to FR-301, FR-306)
- [X] T009 [US69] (MS) `Entries/Register`, `Entries/Shared/CheckoutOpener.cs` and the shared place rule in every count (R-124-2 to R-124-6)
- [X] T010 [P] [US69] (MS) Failing Jest tests, then summary, pause, price change and jump to Stripe in `registration/beer-registration/`

## Phase 4: User Stories 70 and 71 - Follow and cancel a payment (P1, P2)

- [X] T011 [US70] [US71] (MS) Failing API tests in `Modules/Organization/EntryPayments/`: each state, continue, expired, cancel, paid meanwhile, Stripe down, withdraw refused, other brewers and roles, audit (FR-302 to FR-307)
- [X] T012 [US70] [US71] (MS) `EntryPayments/{Get,Continue,Cancel}`, `EntryPayments/Setup.cs`, `Entries/{ListMine,GetMine,Withdraw}`
- [X] T013 [P] [US70] [US71] (MS) Failing Jest tests, then `brewer/brewer-payment.component.ts`, its route, `core/api/entry-payments-api.service.ts` and the states in `brewer-entries.component.ts` and `brewer-entry.component.ts` (FR-304, FR-305, FR-308)

## Phase 5: End to end and polish

- [ ] T014 (MS) `src/Birrapoint.Web/e2e/us68-paid-entries.spec.ts` for quickstart scenario 68, with axe and 360 px
- [ ] T015 (MS) Check the screens in the browser: organizer at 1440 px, brewer at 360 px
- [ ] T016 (DK) `Docs/arquitectura_viva.md`, `Docs/modules.md`, notes in ADR-0052 (blind code at creation, cancelling a whole payment, times)
- [ ] T017 (MS) Gates: affected tests, one full integration run, lint, format, `build:budget`, `e2e:smoke`, the new spec, us2, us46, us57 and us62

## Dependencies

T001 to T004 → the rest; T002 → T003. T005 → T006; T008 → T009; T011 → T012. T007, T010 and T013 need only the contract. T006, T009, T012 and T013 → T014. T014 → T017.
