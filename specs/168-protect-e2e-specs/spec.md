# Feature Specification: Protect E2E specs from silent edits

**Feature Branch**: `feature/168-protect-e2e-specs`

**Created**: 2026-12-21

**Status**: Approved 2026-12-21

**Input**: GitHub issue #168, "chore(claude): protect E2E specs from silent edits". The E2E specs are the contract: "don't change the test, make it pass". Today an agent can edit or weaken a spec or fixture without the user noticing, through Edit/Write or an in-place shell edit. Edits to existing E2E files must require an explicit user confirmation, and reviews must surface changed assertions. This lands after #166 and #167.

**Baseline**: the specs up to `specs/167-e2e-ci-gate/` (last ids User Story 41, FR-167, SC-060). Ids continue that sequence. They describe the development harness (Claude Code hooks, agents, commands), not product behaviour.

## Clarifications

### Session 2026-12-21

- Q: Which existing files does the confirmation cover? → A: Every tracked file under `src/Birrapoint.Web/e2e/`: specs, fixtures, `support/` helpers, `a11y/` and `playwright.config.ts`. A helper can weaken many tests at once. New files pass silently.
- Q: When does the review list changed assertions? → A: When the PR diff touches `src/Birrapoint.Web/e2e/`. This does not depend on when the `e2e` label is added.
- Q: The issue asks to allow-list `npm run e2e:*`. → A: The existing `Bash(npm run:*)` rule already covers it, so there is no new entry, only a note.
- Q: What about deleting, moving or overwriting an existing E2E file from the shell? → A: It is the strongest way to weaken the suite, so it is covered too. These commands ask the user instead of being blocked, because features that retire a story (for example the import removals) legitimately delete its specs.

## User Scenarios & Testing *(mandatory)*

Actors: the user, who confirms or refuses an edit, and coding agents (the main session and subagents) that change code and tests.

### User Story 42 - Editing an existing E2E file asks the user first (Priority: P1)

When an agent edits or overwrites an existing tracked file under the E2E folder with the file tools, the user is asked to confirm, and the prompt says why. An in-place shell edit of such a file is blocked, and the agent is told to use the file tools so the user gets asked. Deleting, moving or overwriting such a file from the shell asks the user to confirm. Creating a new E2E file needs no confirmation, so test-first work is not slowed down.

**Why this priority**: The suite is the gate (#167). If a test can be weakened silently, the gate proves nothing.

**Independent Test**:
- With the hook installed, ask an agent to change an assertion in an existing spec. A confirmation prompt appears, and its reason names the file and the contract.
- Ask it to create a new spec. No prompt appears.
- Ask it to edit an existing spec with `sed -i`. The command is blocked, and the message tells the agent to use Edit.

**Acceptance Scenarios**:

1. **Given** an existing tracked file under `src/Birrapoint.Web/e2e/`, **When** Edit, Write or MultiEdit targets it, **Then** the hook returns an "ask" decision whose reason says that E2E specs are the contract and that the change needs the user's confirmation.
2. **Given** a path under `e2e/` that does not exist, or exists but is untracked, **When** Write creates it, **Then** the hook stays silent and the normal permission flow applies.
3. **Given** a file outside `e2e/`, **When** it is edited, **Then** the hook stays silent.
4. **Given** an existing tracked E2E file, **When** a shell command edits it in place, **Then** the guard blocks the command and tells Claude to use Edit, so the user gets asked. The shell forms covered are `sed -i`, `perl -pi`, `>`/`>>` redirection, `tee`, and PowerShell `Set-Content`, `Add-Content` and `Out-File`.
5. **Given** a shell command that only reads an E2E file, or writes a new file under `e2e/`, **When** it runs, **Then** the guard does not block it.

6. **Given** an existing tracked E2E file, or a folder or glob that contains one, **When** a shell command deletes, moves or overwrites it (`rm`, `git rm`, `mv`, `git mv`, `cp` onto it, or PowerShell `Remove-Item`, `Move-Item`, `Copy-Item` onto it), **Then** the guard returns an "ask" decision, and the command runs only if the user confirms.
7. **Given** a command that also breaks another guard rule, **When** it runs, **Then** it is blocked, not asked.

### User Story 43 - Agents keep the contract and run the gate (Priority: P2)

The QA agent runs the E2E suite itself through the one-command run instead of reporting that the stack is down. Its rule is "don't change the test, make it pass". The delivery workflow runs the smoke subset once before opening a PR that changes `src/`.

**Why this priority**: The hook catches edits, but agents should not attempt them in the first place, and the smoke gate should run locally before CI does.

**Independent Test**: Read `qa-engineer.md` and `deliver.md`. Both contain these rules, and no instruction tells the agent to only report a stopped stack.

**Acceptance Scenarios**:

1. **Given** the QA agent's instructions, **When** an E2E needs to run, **Then** they say to use `npm run e2e:stack` and never say "if the stack isn't running, say so".
2. **Given** a failing E2E, **When** the QA agent works on it, **Then** its instructions say to fix the app or the test setup and not to weaken assertions. A test change needs the user's approval.
3. **Given** a feature whose diff changes `src/`, **When** `/deliver` reaches the gates, **Then** it runs `npm run e2e:smoke` once before the PR.

### User Story 44 - Reviews surface changed assertions (Priority: P2)

When a PR changes files under the E2E folder, the review lists every changed or removed assertion and flags each weakened one as Major.

**Why this priority**: The hook protects local edits, and the review is the second line when an edit was confirmed or came from outside.

**Independent Test**: Run `/review-pr` on a PR that changes an E2E spec. The review contains an assertion inventory, and a weakened assertion is reported as Major.

**Acceptance Scenarios**:

1. **Given** a PR whose diff touches `src/Birrapoint.Web/e2e/`, **When** it is reviewed, **Then** the review has a section that lists each changed or removed assertion with file and line.
2. **Given** an assertion made weaker, **When** it is reviewed, **Then** that entry is a Major finding. Weaker means removed, loosened, replaced by a broader matcher, given a longer tolerance that hides a defect, or moved behind `fixme`/`skip` without an approved reason.

### Edge Cases

- **Subagents**: the hook applies to their tool calls too. In auto mode, an "ask" decision still goes to the permission prompt (Claude Code hooks docs).
- **Paths**: Windows backslashes, relative or absolute, and a different case on Windows are all normalised before the check.
- **Not in a git repository, or git unavailable**: the hook cannot tell whether the file is tracked. It stays silent, fail-open as `guard.js` does, so the harness never blocks all editing.
- **Generated outputs under `e2e/`** (`test-results/`, `playwright-report/`): untracked and ignored, so they never prompt.
- **`git checkout -- <e2e file>`** restores the committed version. It is not a weakening, so it is not blocked.

## Requirements *(mandatory)*

### Functional Requirements

- **FR-168**: A PreToolUse hook on `Edit|Write|MultiEdit` MUST return `hookSpecificOutput.permissionDecision: "ask"` with a `permissionDecisionReason` naming the file and the contract when the target is an existing git-tracked file under `src/Birrapoint.Web/e2e/`. It MUST stay silent otherwise: a new or untracked file, a path outside `e2e/`, unparsable input or no git. The output format MUST match the Claude Code hooks documentation.
- **FR-169**: `guard.js` MUST block in-place shell edits of existing tracked files under `src/Birrapoint.Web/e2e/`: `sed -i`, `perl -pi`/`-i`, `>`/`>>` redirection, `tee` (with or without `-a`), and PowerShell `Set-Content`, `Add-Content` and `Out-File`. The block message MUST tell Claude to use Edit, so the user is asked. Reads, and writes of new files, MUST NOT be blocked.
- **FR-175**: `guard.js` MUST return `permissionDecision: "ask"`, with a reason naming the file, when a shell command deletes, moves or overwrites existing tracked files under `src/Birrapoint.Web/e2e/`: `rm`, `git rm`, `mv`, `git mv`, `cp` onto one, and PowerShell `Remove-Item`, `Move-Item` and `Copy-Item` onto one, with their aliases. Folders and globs that contain a tracked file count. A block from any other rule wins over the ask.
- **FR-170**: The new hook MUST have its own tests, and `guard.test.js` MUST gain cases for FR-169 and FR-175. `stop-check.js` MUST run the new hook's tests whenever the hook or its tests change, the same way it runs the guard tests.
- **FR-171**: `.claude/agents/qa-engineer.md` MUST:
  - tell the agent to run E2E through `npm run e2e:stack`, replacing "say so rather than starting it yourself";
  - state the contract "don't change the test, make it pass": a failing test means fixing the app or the test setup, and a change to an assertion needs the user's approval.
- **FR-172**: `.claude/commands/deliver.md` MUST run `npm run e2e:smoke` once in the gates step, before the PR, when the feature's diff changes `src/`.
- **FR-173**: `.claude/commands/review-pr.md` and `.claude/agents/senior-code-reviewer.md` MUST, when the PR diff touches `src/Birrapoint.Web/e2e/`, list every changed or removed assertion (file:line, before and after) and flag each weakened one as Major.
- **FR-174**: The permissions allow-list needs no new entry, because `Bash(npm run:*)` already covers `npm run e2e:*`. The plan MUST record this.

### Key Entities

- **E2E edit guard**: the new PreToolUse hook for the file tools.
- **Shell rules**: the new rules in `guard.js`, one that blocks in-place edits and one that asks before a delete, move or overwrite.
- **Assertion inventory**: the review section for PRs that touch `e2e/`.

## Success Criteria *(mandatory)*

### Measurable Outcomes

- **SC-061**: 100% of the hook's test cases pass, covering existing-tracked ask, new-file silence, outside-path silence and no-git silence. All new `guard.test.js` cases pass, and the existing ones still pass.
- **SC-062**: In a live session, an Edit to an existing E2E spec shows a confirmation prompt with the reason, and creating a new spec shows none.
- **SC-063**: The reviewer's output on a PR that touches `e2e/` contains the assertion inventory.

## Assumptions

- Hooks run with Node, like the existing ones. No new dependency. `git ls-files --error-unmatch` decides whether a file is tracked.
- The hook applies to every session and subagent that uses the project settings.
- CODEOWNERS is out of scope, as the issue says (single author and reviewer).
- SC-062 is checked by hand in this session once the hook is in `settings.json`, because a hook change applies to the running session.
