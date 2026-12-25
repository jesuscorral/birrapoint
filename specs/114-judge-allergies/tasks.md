# Tasks: Judge allergies and intolerances

**Input**: [spec.md](spec.md), [plan.md](plan.md), living contracts. Tests come first and must fail before the code. Owners: BE backend-, FE frontend-, QA qa-engineer, DK docs-keeper.

## Phase 1: Foundational

- [X] T001 (BE) Failing unit tests, then `Allergen` and `AllergyDeclaration` (consent needed, 200 characters, duplicates, empty means none) in `src/Modules/BirraPoint.Organization/Domain/`
- [X] T002 (BE) The declaration in `JudgeData`, `JudgeProfile`, `JudgeApplication`, `Judge` and their configuration; migration, reviewed with `migration-safety`

## Phase 2: User Story 60 - Declare (P1)

- [X] T003 [P] [US60] (QA) Failing API tests: declare with and without consent, wrong version, unknown allergen, prefilled second competition, correct and clear while pending and accepted, refused in evaluation, withdrawn, rejected and of another person
- [X] T004 [US60] (BE) `GetForm`, `Submit`, `ListMine` and the new slice `SetAllergies`
- [X] T005 [P] [US60] (FE) Jest tests, then `shared/judges/allergies-field`, the application form and the correction in "Mis solicitudes"

## Phase 3: User Story 61 - Seat judges (P1)

- [X] T006 [P] [US61] (QA) Failing tests: the organizer's two lists contain it; no judge or brewer answer, live message, integration event, email or audit entry does
- [X] T007 [US61] (BE) `JudgeApplications/List` and `Judges/List`
- [X] T008 [P] [US61] (FE) Jest tests, then the applications review and the mark and detail on the table board

## Phase 4: End to end and polish

- [X] T009 [P] (QA) `src/Birrapoint.Web/e2e/us60-judge-allergies.spec.ts` for quickstart scenario 60, with axe on the form with the question answered
- [ ] T010 (FE) Check the judge's screens at 360 px and the organizer's at desktop width in the browser
- [X] T011 (DK) `Docs/arquitectura_viva.md`, `Docs/modules.md`, note in ADR-0051
- [ ] T012 Gates: affected tests, one full integration run, lint, format, `build:budget`, `e2e:smoke`, the new spec, us5, us14, us54 and the axe sweep

## Dependencies

T001 → T002 → the rest. T003 → T004. T006 → T007. The PWA needs only the contract.
