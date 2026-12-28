# Tasks: Connect an organizer's Stripe account

**Input**: [spec.md](spec.md), [plan.md](plan.md), living contracts. Tests come first and must fail before the code. Owners: MS main session, DK docs-keeper.

## Phase 1: Foundational

- [X] T001 [P] (MS) Failing tests in `tests/BuildingBlocks/BuildingBlocks.Payments.Tests/`, then account creation with Accounts v2 and the simulator changes (R-123-1, R-123-12) in `src/BuildingBlocks/BuildingBlocks.Payments/`
- [X] T002 [P] (MS) Failing test in `tests/BuildingBlocks/BuildingBlocks.Audit.Tests/`, then the explicit actor in `src/BuildingBlocks/BuildingBlocks.Audit/`
- [X] T003 (MS) Failing unit tests, then `Organizer.ConnectStripeAccount` and `UpdateStripeStatus`, `StripeWebhookEvent` and their configuration in `src/Modules/BirraPoint.Organization/`
- [X] T004 (MS) Migration in `src/Modules/BirraPoint.Organization/Persistence/Migrations/`; review with `migration-safety`
- [X] T005 (MS) Failing tests in `OrganizerResolverTests`, then linking by verified email only, in `Identity/OrganizerResolver.cs` and `Competitions/Create/Handler.cs`; a first use from two tabs ends with one record
- [X] T006 (MS) Error `payments-unavailable` in `src/Modules/BirraPoint.Organization/Errors/` and the rate-limit policy in `src/BirraPoint.Common/Security/Policies.cs` and `src/BirraPoint.Host/Extensions/RateLimitingExtensions.cs`

## Phase 2: User Story 65 - Connect my Stripe account (P1)

- [X] T007 [US65] (MS) Failing API tests in `tests/BirraPoint.Api.IntegrationTests/Modules/Organization/PaymentAccounts/`: link with fixed addresses, resume, simultaneous attempts, lost answer, provider down, no keys, unverified email, rate limit, other roles and anonymous, audit
- [X] T008 [US65] (MS) `PaymentAccounts/Connect` and `PaymentAccounts/Setup.cs`

## Phase 3: User Story 66 - Know whether I can charge (P1)

- [X] T009 [US66] (MS) Failing API tests: the four statuses, refresh, provider down with the last status, simultaneous refreshes, other roles, no account id in the answers, audit of a change
- [X] T010 [US66] (MS) `PaymentAccounts/{Get,Refresh}`
- [X] T011 [P] [US65] [US66] (MS) Failing Jest tests, then `src/Birrapoint.Web/src/app/features/organizer-payments/`, `core/api/payment-account-api.service.ts`, the URN in `problem-details.model.ts`, the route and the dashboard link

## Phase 4: User Story 67 - Trust only genuine notifications (P1)

- [X] T012 [US67] (MS) Failing API tests in `tests/BirraPoint.Api.IntegrationTests/Modules/Organization/PaymentNotifications/`: each signature case, repeated, simultaneous, unknown type, unknown account, mismatched origin, out of order, failure halfway, body too large, nothing sensitive in the logs; the webhook in `Auth/AnonymousEndpointsTests.cs`
- [X] T013 [US67] (MS) `PaymentNotifications/Receive` and its `Setup.cs`

## Phase 5: End to end and polish

- [X] T014 (MS) `Payments:Provider` through `src/Aspire/BirraPoint.AppHost/AppHost.cs` and `src/Birrapoint.Web/scripts/e2e-stack.mjs`, with its script test
- [X] T015 (MS) `src/Birrapoint.Web/e2e/us65-stripe-onboarding.spec.ts` for quickstart scenario 65, with axe
- [X] T016 (MS) Check the page in the browser at 1440 px
- [X] T017 (DK) `Docs/arquitectura_viva.md`, `Docs/modules.md`, `Docs/deployment/{azure,aws}.md` (webhook address, "Connected accounts" scope, events), notes in ADR-0052 and ADR-0053
- [X] T018 (MS) Gates: affected tests, one full integration run, lint, format, `build:budget`, `test:scripts`, `e2e:smoke`, the new spec, us2 and us13

## Dependencies

T001 to T006 → the rest; T003 → T004. T007 → T008; T009 → T010; T012 → T013. T011 needs only the contract. T014 → T015. T013 and T015 → T018.
