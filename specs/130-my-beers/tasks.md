# Tasks: Mis cervezas

**Input**: [spec.md](spec.md), [plan.md](plan.md), living contracts. Tests come first and must fail before the code. Owners: BE backend-, FE frontend-, QA qa-engineer, DK docs-keeper.

## Phase 1: Foundational

- [X] T001 (BE) Failing unit tests, then `BeerEntry.Edit`, `BeerEntry.Withdraw`, `Version`, `Withdrawn` and the two error types in `src/Modules/BirraPoint.Organization/`
- [X] T002 (BE) Migration; review with `migration-safety`
- [X] T003 (BE) One validator of the beer fields, used by `Entries/Register`, whose tests stay green

## Phase 2: User Story 64 - Withdraw (P2, first because the rest depends on the state)

- [X] T004 [P] [US64] (QA) Failing API tests: withdraw, twice, each reason of `entry-locked`, another brewer; a withdrawn beer absent from both limits, the public list and detail, the organizer's list, seating, conflict of interest, results and recipients; category with only withdrawn beers
- [X] T005 [P] [US64] (QA) Failing concurrency test: seat and withdraw the same beers at once
- [X] T006 [US64] (BE) `Entries/Withdraw`, the reviewed queries, `IEntryDirectory` and the lock in `src/Modules/BirraPoint.Judging/Tables/`

## Phase 3: User Stories 62 and 63 - See and correct (P1)

- [X] T007 [P] [US62] [US63] (QA) Failing API tests: list and detail without blind code, table or mark; edit every field, invalid fields, category no longer offered, old version, each reason of `entry-locked`, collaborator who is a judge, audit entry without personal data, another brewer
- [X] T008 [US62] [US63] (BE) `Entries/{ListMine,GetMine,Edit}`
- [X] T009 [P] [US62] [US63] [US64] (FE) Jest tests, then list, read-only detail, edit, conflict and reload, withdrawal with confirmation, link to add beers, empty state

## Phase 4: End to end and polish

- [ ] T010 [P] (QA) `src/Birrapoint.Web/e2e/us62-my-beers.spec.ts` for quickstart scenario 62, with axe on list, form and dialog
- [ ] T011 Rebase on #114 and create the migration again
- [ ] T012 (FE) Check the page in the browser at 360 px
- [ ] T013 (DK) `Docs/arquitectura_viva.md`, `Docs/modules.md`, note in ADR-0052
- [ ] T014 Gates: affected tests, one full integration run, lint, format, `build:budget`, `e2e:smoke`, the new spec, us5, us46, us49, us57 and the axe sweep

## Dependencies

T001 → T002 → the rest. T004 and T005 → T006. T003 and T007 → T008. The PWA needs only the contract. T011 waits for #114 to be merged and comes before T010 runs, T012 and T014.
