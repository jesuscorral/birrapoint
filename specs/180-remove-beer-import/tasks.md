# Tasks: Remove the .xlsx beer entry import

**Input**: [spec.md](spec.md), [plan.md](plan.md), living contracts. Tests come first and must fail before the code. Owners: MS main session, DK docs-keeper.

## Phase 1: User Story 78 - Nothing left of the import (P1), backend

- [X] T001 (MS) Amend the living contracts and the retired or amended requirements in `specs/001-birrapoint-mvp/`, `specs/106-*`, `specs/120-*` and `specs/166-*`; delete `contracts/import-file.md`
- [ ] T002 [US78] (MS) Failing tests in `tests/`: closed lists of endpoints, errors and tables, and the migration that stops or passes (FR-334, FR-336)
- [ ] T003 [US78] (MS) Failing test: an account is never linked to another participant by email (FR-335)
- [ ] T004 [US78] (MS) Delete `src/Modules/BirraPoint.Organization/Import/`, `Domain/BeerImport*`, their configurations and errors (FR-334)
- [ ] T005 [US78] (MS) `Participant` with a required account; simplify `Entries/Register`, `Entries/GetForm` and `Integration/ConflictOfInterestChecker.cs` (R-180-1)
- [ ] T006 [US78] (MS) Remove the ownership event and the conflict alert in `src/BirraPoint.Contracts/`, `src/BirraPoint.Common/Realtime/`, Organization and Judging (R-180-4)
- [ ] T007 [US78] (MS) Migration `RemoveBeerImport`; review with `migration-safety` (R-180-2)
- [ ] T008 [P] [US78] (MS) Remove `BuildingBlocks.Spreadsheet`, its tests, ClosedXML and their places in the solution, Dockerfile and CI (R-180-5)
- [ ] T009 [US78] (MS) Seeding helpers with an account; move the generic checks; delete the tests of what was removed

## Phase 2: User Story 77 - See the registered beers and share the link (P1)

- [ ] T010 [US77] (MS) Failing Jest tests, then `steps/share-link.component.ts` and `steps/beers-step.component.ts`, and their place in the wizard (FR-331 to FR-333)
- [ ] T011 [US78] (MS) Delete `beer-import-step`, `features/entry-import`, `beer-import-api`, `bp-file-dropzone` and the conflict banners, with their tests (FR-334, R-180-4)

## Phase 3: End to end and polish

- [ ] T012 (MS) E2E support: helper to register beers, blind codes from the new list; delete `importEntries`
- [ ] T013 (MS) Setup of us5 to us12, us45, us54 and `a11y/routes`; delete the us3 specs and both fixtures (SC-116)
- [ ] T014 [US77] (MS) `src/Birrapoint.Web/e2e/us77-beers-step.spec.ts` for quickstart scenario 77, with axe (SC-114, SC-117)
- [ ] T015 [P] (MS) nginx limit and comments in `infra/`, `src/` and `README.md` that mention the files (R-180-8)
- [ ] T016 (DK) `Docs/arquitectura_viva.md`, `Docs/modules.md`, `Docs/deployment/`, `CLAUDE.md`; new ADR that supersedes ADR-0011 and ADR-0032
- [ ] T017 (MS) Search for leftovers (SC-115); gates: affected tests, one full integration run, lint, format, `build:budget`, `e2e:smoke` and the changed E2E files

## Dependencies

T001 → T002 and T003 → T004 to T007 → T009. T008 after T004. T010 → T011. T009, T011 → T012 → T013 and T014. Everything → T016, T017.
