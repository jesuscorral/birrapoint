# Tasks: Protect E2E specs from silent edits

**Spec**: [spec.md](spec.md) · **Plan**: [plan.md](plan.md) · **Research**: [research.md](research.md)

## Phase 1: File tools (US42)

- [X] T001 [US42] Test first: `.claude/hooks/e2e-edit-guard.test.js` with the cases in the plan's test strategy. Verify it fails (FR-168, FR-170)
- [X] T002 [US42] `.claude/hooks/e2e-files.js` and `.claude/hooks/e2e-edit-guard.js`. T001 green (FR-168, research R-1, R-4)

## Phase 2: Shell (US42)

- [X] T003 [US42] Test first: blocked, asked and allowed cases in `.claude/hooks/guard.test.js`; the runner learns to read an "ask" decision. Verify the new cases fail and the existing ones pass (FR-169, FR-175, FR-170)
- [X] T004 [US42] `.claude/hooks/guard.js`: directory across segments, block rule, ask rule, blocks first. T003 green (FR-169, FR-175, research R-5, R-6)

## Phase 3: Wiring

- [X] T005 [US42] `.claude/hooks/stop-check.js`: run both test files when a hook, the helper or a test changes (FR-170)
- [X] T006 [US42] `.claude/settings.json`: PreToolUse entry for `Edit|Write|MultiEdit`; no allow-list entry (FR-168, FR-174)

## Phase 4: Instructions (US43, US44)

- [X] T007 [P] [US43] `.claude/agents/qa-engineer.md`: run E2E with `npm run e2e:stack`, and the contract "don't change the test, make it pass" (FR-171)
- [X] T008 [P] [US43] `.claude/commands/deliver.md`: `npm run e2e:smoke` once in the gates when `src/` changed (FR-172)
- [X] T009 [P] [US44] `.claude/agents/senior-code-reviewer.md` and `.claude/commands/review-pr.md`: assertion inventory when the diff touches `e2e/`, weakened ones as Major (FR-173)
- [X] T010 [P] `CLAUDE.md`: the hooks line

## Phase 5: Verification

- [X] T011 Both hook test files green, and the stop hook runs them (SC-061)
- [X] T012 [US42] Live session check: Edit of an existing spec prompts with the reason, a new file does not; check that the ask wins over the allow rules (SC-062, research R-2)
- [X] T013 [US44] Reviewer on PR #175, output kept local: it contains the assertion inventory (SC-063)

## Dependencies

T001 → T002 → T004. T003 → T004. T005 and T006 need T002 and T004. T007–T010 are independent. T011 needs T005. T012 needs T006. T013 needs T009.
