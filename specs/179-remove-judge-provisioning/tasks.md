# Tasks: Remove judge provisioning by the organizer

**Input**: [spec.md](spec.md), [plan.md](plan.md), living contracts. Tests come first and must fail before the code. Owners: MS main session, DK docs-keeper.

## Phase 1: User Story 76 - Nothing left of the old path (P1), backend

- [ ] T001 [US76] (MS) Failing tests in `tests/BirraPoint.Api.IntegrationTests/`: closed lists of tables and columns (`Persistence/Schema*Tests.cs`), removed endpoints answer `404`/`405`, the migration that stops or passes (FR-326, FR-329)
- [ ] T002 [US76] (MS) Failing tests: a judge is not recognised by email in REST and the hub, an application is never born accepted (FR-328, R-179-4)
- [ ] T003 [US76] (MS) Delete registration, notification, resend, email correction, jobs and domain events in `src/Modules/BirraPoint.Organization/Judges/`, and the roster slices in `Import/` (FR-326)
- [ ] T004 [US76] (MS) `Judge` with a required account; simplify `JudgeApplications/`, `Judges/List`, `Integration/JudgeDirectory.cs`, errors and `OrganizationModule.cs`; delete `Identity/Judge*` (R-179-1, R-179-3 to R-179-5)
- [ ] T005 [US76] (MS) Migration `RemoveJudgeProvisioning` in `Persistence/Migrations/`; review with `migration-safety` (R-179-2)
- [ ] T006 [US76] (MS) `JudgeEmailChanged` in `src/BirraPoint.Contracts/` and `src/Modules/BirraPoint.Judging/`; `CompetitionHub`; `NotifyJudges` limit in Common, Host and AppHost (R-179-6)
- [ ] T007 [P] [US76] (MS) `src/BuildingBlocks/BuildingBlocks.Keycloak.Admin/` keeps only the role grant, with its tests (FR-327)
- [ ] T008 [US76] (MS) Seeding helpers with an account; delete the tests of what was removed; architecture lists in `tests/BirraPoint.Api.UnitTests/Architecture/`

## Phase 2: User Story 75 - Get judges by sharing the competition (P1)

- [ ] T009 [US75] (MS) Failing Jest tests, then `features/competition-wizard/steps/judges-step.component.ts` and its place in the wizard (FR-324, FR-325)
- [ ] T010 [US76] (MS) Delete `judge-import-step`, `judge-management`, its route, `judge-import-api` and `judge-management-api` with their tests (FR-326)

## Phase 3: End to end and polish

- [ ] T011 (MS) E2E support: judges with a permanent password, helper to apply and be accepted; delete the old helpers
- [ ] T012 (MS) Setup of us5, us6, us7, us8, us9, us10, us11, us12, us45, us57 and `a11y/routes`; step name in us54 and us60; delete us4, us14 and the temporary password part of us1 (SC-112)
- [ ] T013 [US75] (MS) `src/Birrapoint.Web/e2e/us75-judges-step.spec.ts` for quickstart scenario 75, with axe (SC-110, SC-113)
- [ ] T014 [P] (MS) Texts that mention invitations or temporary passwords in `infra/` (comments, theme) and `.claude/`
- [ ] T015 (DK) `Docs/arquitectura_viva.md`, `Docs/modules.md`, `Docs/deployment/`, `CLAUDE.md`; new ADR for the removal; notes in ADR-0029, 0032, 0047 and 0054
- [ ] T016 (MS) Search for leftovers (SC-111); gates: affected tests, one full integration run, lint, format, `build:budget`, `e2e:smoke` and the changed E2E files

## Dependencies

T001 and T002 → T003 to T006 → T008. T007 after T003. T009 → T010. T008, T010 → T011 → T012 and T013. Everything → T015, T016.
