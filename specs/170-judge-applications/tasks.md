# Tasks: Judge applications

**Input**: [spec.md](spec.md), [plan.md](plan.md), living contracts. Tests come first and must fail before the code. Owners: BE backend-, FE frontend-, QA qa-engineer, DK docs-keeper.

## Phase 1: Foundational

- [X] T001 [P] (BE) Unit tests of `JudgeApplication`: apply, withdraw, apply again, decide, change the decision, and the refused moves
- [X] T002 (BE) `JudgeProfile`, `JudgeApplication`, their configuration, the four error types and `ICurrentUser.EmailVerified`; check that the realm puts `email_verified` in the token
- [X] T003 (BE) Migration with the flag recalculation of R-170-7; review with `migration-safety`

## Phase 2: User Story 56 - Best of Show (P2, first because it frees the seats rule)

- [X] T004 [P] [US56] (QA) Failing tests of the flag: accepted and not seated, back to rejected, two co-owners, entry imported later, old registration, email correction
- [X] T005 [US56] (BE) `BosFlagRecalculator` and its callers; remove `IJudgeEngagement`, `TableJudgesChanged`, their consumers and their tests

## Phase 3: User Story 54 - Apply (P1)

- [X] T006 [P] [US54] (QA) Failing API tests: apply, prefilled second form, unchanged first copy, duplicate, two at once, closed and full window, withdraw, apply again, rejected cannot, another person's application `404`, roles
- [X] T007 [US54] (BE) Slices `GetForm`, `Submit`, `ListMine`, `Withdraw`
- [X] T008 [P] [US54] (FE) Jest tests, then the form page and "Mis solicitudes", with their API service and routes

## Phase 4: User Story 55 - Decide (P1)

- [X] T009 [P] [US55] (QA) Failing API tests: list, accept, reject, change, seated judge, frozen, another organizer `404`, one email per decision, audit record, seat and rejection at the same time
- [X] T010 [US55] (BE) Slices `List` and `Decide`, email consumer, `IJudgeSeats`, lock in the table handlers, `GET /judges` without invitation
- [X] T011 [US55] (BE) `JudgeDirectory` and `JudgeResolver` by subject, with unit tests: applicant by account and without writing, old judge by verified email only
- [X] T012 [P] [US55] (FE) Jest tests, then the review in the judges step and the screens with an optional invitation status

## Phase 5: End to end and polish

- [X] T013 [P] (QA) `src/Birrapoint.Web/e2e/us54-judge-applications.spec.ts` for quickstart scenario 54, and the approved changes to existing files
- [ ] T014 (FE) Check the pages in the browser: judge at 360 px, organizer at desktop width
- [X] T015 (DK) ADR-0054, notes in ADR-0051 and ADR-0045, `Docs/arquitectura_viva.md`, `Docs/modules.md`
- [ ] T016 Gates: affected tests, one full integration run, lint, format, `build:budget`, `e2e:smoke`, the new spec, us4, us5, us12, us14, us49 and the axe sweep

## Dependencies

T001 → T002 → T003 → the rest. T004 → T005. T006 → T007. T009 → T010, T011. The PWA needs only the contract. T013 passes after T008, T010 and T012.

## Coverage

| Requirement | Tasks |
|---|---|
| FR-215 to FR-219 | T001, T006 to T008, T013 |
| FR-220 to FR-222 | T001, T009, T010, T013 |
| FR-223 | T012, T013 |
| FR-224, FR-225 | T009 to T011, T013 |
| FR-226 | T004, T005 |
| FR-227 | T006, T009 |
| FR-228 | T008, T012 to T014 |
