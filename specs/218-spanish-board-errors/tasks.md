# Tasks: Spanish texts on the tables board and in error messages

**Input**: [spec.md](spec.md), [plan.md](plan.md). Tests come first and must fail before the code. Owners: MS main session, DK docs-keeper.

- [ ] T001 (MS) `quickstart.md` scenarios 87 and 88

## Phase 1: Shared messages

- [ ] T002 (MS) Failing Jest tests, then `core/api/error-messages.ts` and the type `rate-limited` (FR-373, FR-374, FR-376, R-218-1 to R-218-5)
- [ ] T003 (MS) Failing check of catalog and screens, with the 12 components as pending (FR-381, R-218-6)

## Phase 2: User Story 87 - Error messages that people understand (P1)

- [ ] T004 [US87] (MS) Failing Jest tests, then the three wizard steps with their rejected fields (FR-375, FR-378)
- [ ] T005 [US87] (MS) Failing Jest tests, then the judge screens: `judge-tables-list`, `judge-table-order`, `evaluation-sheet`, `style-reference-panel`, `discrepancy-alert` (FR-375)
- [ ] T006 [US87] (MS) Failing Jest tests, then `organizer-dashboard`, `competition-monitor` and the messages of `table-board`, with the repeated name (FR-375, FR-378)
- [ ] T007 [US87] (MS) Failing Jest tests, then `results-dispatch`: sentence and technical detail, also in the progress notice (FR-377). No pending file left in the check

## Phase 3: User Story 88 - The tables board in Spanish (P1)

- [ ] T008 [US88] (MS) Failing Jest tests, then the texts and accessible names of the board and its dialogs (FR-379)
- [ ] T009 [US88] (MS) Failing Jest tests, then the page language and the BJCP guide marked as English (FR-380)

## Phase 4: End to end and polish

- [ ] T010 (MS) Texts of the existing E2E files; new `us87-spanish-errors-board.spec.ts` (SC-132, SC-133)
- [ ] T011 (DK) `Docs/arquitectura_viva.md`, `Docs/design/design-system.md`
- [ ] T012 (MS) Gates: Jest, lint, format, `build:budget`, one complete E2E run

## Dependencies

T001 → T002 → T003 → T004 to T007. T006 → T008 → T009. T007 and T009 → T010 → T011, T012.
