# Tasks: Erase a judge's or brewer's personal data on request

**Input**: [spec.md](spec.md), [plan.md](plan.md), living contracts. Tests come first and must fail before the code. Owners: MS main session, DK docs-keeper.

- [X] T001 (MS) Amend `rest-api.md`, `data-model.md`, `integration-events.md` and `quickstart.md`

## Phase 1: Foundations

- [x] T002 (MS) Failing unit tests, then `DeleteUserAsync` and `RemoveRealmRolesAsync` in `BuildingBlocks.Keycloak.Admin`, and `ReplaceActorAsync` in `BuildingBlocks.Audit` (R-193-9, R-193-13)
- [x] T003 (MS) `AccountErasure`, `ErasedIdentity`, `Erase` methods and the migration, reviewed with `migration-safety` (R-193-2, R-193-8)
- [x] T004 (MS) Move the cancellation of a payment to `PaymentCanceller`; its tests stay green (R-193-11)

## Phase 2: User Story 81 - Erase my data (P1)

- [x] T005 [US81] (MS) Failing integration tests: search over every table, collaborator, organizer's account, access, erased account refused (FR-346 to FR-354, SC-122)
- [x] T006 [US81] (MS) `Accounts/PreviewErasure`, `Accounts/EraseData`, the guard, `close-erased-account` and the email consumers

## Phase 3: User Story 82 - Erase while I take part in a competition (P1)

- [x] T007 [US82] (MS) Failing integration tests per state of the competition: withdrawal, seats, places, Best of Show, payment, refusal without changes (FR-355, FR-356, SC-126)
- [x] T008 [US82] (MS) `ISeatRelease` in Judging; the blocking and withdrawing rules

## Phase 4: User Story 83 - Keep the competition valid without the person (P2)

- [x] T009 [US83] (MS) Failing integration tests: scores, names in every response, sheets, archive, payments, audit log, no email (FR-357 to FR-361, SC-123)
- [x] T010 [US83] (MS) `IStoredResults` and `rebuild-results` in Publication; projections with an email

## Phase 5: Screen

- [x] T011 [US81] [US82] (MS) Failing Jest tests, then the section in "Ajustes", `/cuenta-borrada`, the cleanup of the device and the texts with their versions (FR-346 to FR-348, FR-363)
- [x] T012 (MS) New `e2e/us81-erase-data.spec.ts` with axe and keyboard (SC-124)

## Phase 6: Polish

- [X] T013 (DK) ADR-0058, `Docs/arquitectura_viva.md`, `Docs/modules.md`, both deployment guides (FR-362)
- [x] T014 (MS) Measure SC-125; gates: affected tests, one full integration run, Jest, lint, format, `build:budget`, `e2e:smoke` and the new spec

## Dependencies

T001 → T002, T003, T004 → T005 → T006 → T007 → T008 → T009 → T010 → T011 → T012. Everything → T013, T014.
