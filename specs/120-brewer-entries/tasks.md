# Tasks: Brewer registers beers

**Input**: [spec.md](spec.md), [plan.md](plan.md), living contracts. Tests come first and must fail before the code. Owners: BE backend-, FE frontend-, QA qa-engineer, DK docs-keeper.

## Phase 1: Foundational

- [X] T001 (BE) `EntryRules` used by the import parser, whose tests stay green; `BlindCodeGenerator` out of the import
- [X] T002 (BE) `BrewerProfile`, new columns of `Participant` and `BeerEntry`, their configuration and the error types
- [X] T003 (BE) Migration; review with `migration-safety`

## Phase 2: User Stories 57 and 58 - Register (P1, P2)

- [ ] T004 [P] [US57] (QA) Failing API tests: two beers, every invalid field, style outside its category, no consent, closed and upcoming window, both limits, same submission twice, all or nothing, one email, no blind code in the answer or the email, roles
- [ ] T005 [P] [US57] (QA) Failing concurrency test: 20 forms for 5 places
- [ ] T006 [P] [US58] (QA) Failing API tests: prefilled second competition, unchanged first one, one participant per account, link with an imported one (verified and not)
- [X] T007 [US57] (BE) Slices `GetForm` and `Register`, email consumer, lock in the import consolidation
- [ ] T008 [P] [US57] (FE) Jest tests, then the beer form component and the page: 1 to 10 beers, styles by category, errors next to their field, text kept after a refusal, one submission id per attempt, confirmation

## Phase 3: User Story 59 - Conflict of interest (P1)

- [X] T009 [P] [US59] (QA) Failing tests: same account with another email, different accounts, no account, collaborator; judge payloads without brewer data
- [X] T010 [US59] (BE) `ConflictOfInterestChecker` by account

## Phase 4: Categories with beers

- [X] T011 (BE) Failing tests, then `SetCategories`: keeps existing ids, adds, refuses to lose a category or style in use
- [ ] T012 [P] (FE) Message of that conflict in the categories step

## Phase 5: End to end and polish

- [ ] T013 [P] (QA) `src/Birrapoint.Web/e2e/us57-brewer-entries.spec.ts` for quickstart scenario 57, and the approved change
- [ ] T014 (FE) Check the form in the browser at 360 px
- [ ] T015 Rebase on #170 and the steps of the plan's section "After #170 is merged"
- [ ] T016 (DK) `Docs/arquitectura_viva.md`, `Docs/modules.md`, `import-file.md` if its limits text moves
- [ ] T017 Gates: affected tests, one full integration run, lint, format, `build:budget`, `e2e:smoke`, the new spec, us2, us3, us5, us49 and the axe sweep

## Dependencies

T001 → T002 → T003 → the rest. T004 to T006 → T007. T009 → T010. The PWA needs only the contract. T015 waits for #170 to be merged and comes before T014 and T017, and before running T013.

## Coverage

| Requirement | Tasks |
|---|---|
| FR-235 to FR-239 | T001, T004, T007, T008, T013 |
| FR-240 to FR-243 | T004, T005, T007 |
| FR-244, FR-245 | T004, T007, T009 |
| FR-246, FR-247 | T006, T007 |
| FR-248 | T009, T010, T015 |
| FR-249 | T008, T013, T014 |
| FR-250 | T011, T012 |
