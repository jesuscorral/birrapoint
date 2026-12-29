# Tasks: Organizer entries list with payment status and .xlsx export

**Input**: [spec.md](spec.md), [plan.md](plan.md), living contracts. Tests come first and must fail before the code. Owners: MS main session, DK docs-keeper.

- [X] T001 (MS) Amend `rest-api.md`, `quickstart.md` and FR-332 of `specs/180-remove-beer-import/spec.md`

## Phase 1: User Story 79 - See every entry with its status and payment (P1)

- [ ] T002 [US79] (MS) Failing integration tests of the list: every status, agreement with the brewer's view, access (FR-338, FR-339, FR-344)
- [ ] T003 [US79] (MS) `Entries/Shared/CompetitionRegistrations.cs` and `Entries/ListRegistrations/` (R-132-1, R-132-2)
- [ ] T004 [US79] (MS) Failing Jest tests, then `registrations-list.component.ts` with its filters, `entry-status.ts` and `beers-step` (FR-338 to FR-341)

## Phase 2: User Story 80 - Export the entries (P2)

- [ ] T005 [US80] (MS) Failing integration tests of the file: columns, types, formula text, every entry, access (FR-342 to FR-344)
- [ ] T006 [US80] (MS) ClosedXML, `RegistrationsWorkbook.cs` and `Entries/ExportRegistrations/` (R-132-3, R-132-4)
- [ ] T007 [US80] (MS) Failing Jest tests, then the download in the step, with the shared helper

## Phase 3: End to end and polish

- [ ] T008 (MS) `blindCodesByStyle` in `e2e/support/organizer-wizard.ts`; new `us79-entries-list.spec.ts` with axe (SC-121)
- [ ] T009 (DK) `Docs/arquitectura_viva.md`, `Docs/modules.md`, `CLAUDE.md`, ADR-0057
- [ ] T010 (MS) Measure SC-119; gates: affected tests, one full integration run, lint, format, `build:budget`, `e2e:smoke`, the new spec and those that read blind codes

## Dependencies

T001 → T002 → T003 → T004. T003 → T005 → T006 → T007. T004, T007 → T008. Everything → T009, T010.
