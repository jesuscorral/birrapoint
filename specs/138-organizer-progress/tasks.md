# Tasks: Follow the judging by table, by beer and by judge

**Input**: [spec.md](spec.md), [plan.md](plan.md). Tests come first and must fail before the code. Owners: MS main session, DK docs-keeper.

- [X] T001 (MS) Contracts `rest-api.md` and `signalr-hub.md`, and `quickstart.md` scenarios 89 to 91

## Phase 1: Shared base

- [X] T002 (MS) Failing integration tests, then `EvaluationsOfActiveJudges` in the three places that count today (FR-383, FR-388, R-138-1)
- [X] T003 (MS) Failing Jest tests, then `CompetitionHubService.start()` and `LiveCompetition` (FR-387, R-138-3 to R-138-5)

## Phase 2: User Story 89 - See where the judging is stuck (P1)

- [X] T004 [US89] (MS) Failing integration tests, then `samples` in `GetProgress` (FR-382, FR-389, FR-390)
- [X] T005 [US89] (MS) Failing Jest tests, then `competition-monitor`: beers with progress and discrepancy, link to each table, without `GET .../entries` (FR-382, FR-386, FR-389, FR-393, R-138-6)

## Phase 3: User Story 90 - Look inside a table (P1)

- [X] T006 [US90] (MS) Failing integration tests, then `Monitoring/GetTableProgress` (FR-384, FR-388 to FR-391)
- [X] T007 [US90] (MS) Failing Jest tests, then the page `table-progress` and its route (FR-384, FR-386 to FR-388, FR-393)

## Phase 4: User Story 91 - Read what a judge has written (P2)

- [X] T008 [US91] (MS) Failing integration tests, then `Monitoring/GetJudgeEvaluations` (FR-385, FR-388 to FR-391)
- [X] T009 [US91] (MS) Failing Jest tests, then the read-only sheet in `shared/evaluations`, also in the detail of a beer (FR-385, FR-392, R-138-8)
- [X] T010 [US91] (MS) Failing Jest tests, then the page `judge-evaluations` and its route (FR-385 to FR-388, FR-393)

## Phase 5: End to end and polish

- [ ] T011 (MS) `us89-organizer-progress.spec.ts` (SC-134 to SC-136, SC-138)
- [ ] T012 (MS) `api-budgets.js` and the measurement of SC-137
- [ ] T013 (DK) `Docs/arquitectura_viva.md`
- [ ] T014 (MS) Gates: build, format, unit and integration, Jest, lint, `build:budget`, E2E `@smoke`, `us9`, `us11`, `us12`

## Dependencies

T001 → T002 → T004 → T006 → T008. T003 → T005 → T007 → T010. T004 → T005, T006 → T007, T008 and T009 → T010 → T011 to T014.
