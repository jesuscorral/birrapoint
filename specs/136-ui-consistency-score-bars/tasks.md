# Tasks: Consistent screens and score bars

**Input**: [spec.md](spec.md), [plan.md](plan.md). Tests come first and must fail before the code. Owners: MS main session, DK docs-keeper.

- [X] T001 (MS) FR-371 as agreed, `quickstart.md` scenarios 84 to 86, issue for the board and the API errors
- [ ] T002 (MS) Captures of every screen before the change. Not made: the work started without them

## Phase 1: Shared pieces

- [X] T003 (MS) Failing style check, with the current files as pending (FR-372, R-136-8)
- [X] T004 (MS) Tokens in `styles.css` (R-136-7)
- [X] T005 (MS) Failing Jest tests, then `bp-badge`, `bp-button`, `bp-confirm-dialog` (R-136-6) and state labels (R-136-9)

## Phase 2: User Story 84 - Score each section with a bar (P1)

- [X] T006 [US84] (MS) Failing Jest tests, then `bp-score-slider` (FR-364 to FR-367)
- [X] T007 [US84] (MS) Failing Jest tests, then the evaluation sheet, its summary and drafts (FR-366, FR-368, R-136-5)
- [X] T008 [US84] (MS) Failing Jest tests, then the discrepancy adjustment, with its look (FR-364, FR-370)

## Phase 3: User Story 85 - A clear tasting-order screen (P1)

- [X] T009 [US85] (MS) Failing Jest tests, then `judge-table-order` (FR-369)

## Phase 4: User Story 86 - The same look and language (P2)

- [X] T010 [US86] (MS) `judge-tables-list`, `style-reference-panel`
- [X] T011 [US86] (MS) Failing Jest tests, then look and texts of dashboard, progress and results (FR-370, FR-371)
- [X] T012 [US86] (MS) Fixed colours of the rest; no pending file left in the style check

## Phase 5: End to end and polish

- [X] T013 (MS) Texts of the existing E2E files; new `us84-judge-screens.spec.ts`
- [ ] T014 (MS) Captures after the change, audit table for the PR, SC-127, `offline-sync` audit. Only SC-127 is left: a person has to measure it on a phone
- [X] T015 (DK) `Docs/design/design-system.md`, `Docs/arquitectura_viva.md`
- [X] T016 (MS) Gates: Jest, lint, format, `build:budget`, one complete E2E run

## Dependencies

T001, T002 → T003 → T004 → T005 → T006 → T007 → T008. T005 → T009 to T012. T008 to T012 → T013 → T014 to T016.
