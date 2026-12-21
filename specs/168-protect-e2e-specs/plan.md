# Implementation Plan: Protect E2E specs from silent edits

**Branch**: `feature/168-protect-e2e-specs` | **Spec**: [spec.md](spec.md) | **Research**: [research.md](research.md)

## Summary

A new PreToolUse hook asks the user before the file tools change an existing tracked E2E file. `guard.js` gets two rules for the shell: in-place edits are blocked, and deletes, moves and overwrites ask. Both use one shared helper that decides whether a path is protected. The QA agent, `/deliver` and the review instructions carry the matching contract.

## Constitution Check

| Principle | Status |
|---|---|
| I Spec-driven | Spec approved 2026-12-21; ids US42–US44, FR-168–FR-175, SC-061–SC-063 |
| II TDD | Hook and guard cases are written first and verified failing |
| V No micro-deps | Node built-ins and git only |
| Security | The harness only gets stricter; no permission is added |
| No production change | Only `.claude/`, `CLAUDE.md` and `specs/` |

## Approach

1. **`.claude/hooks/e2e-files.js`** (new): `trackedE2eFiles(target, cwd)` returns the tracked files under `src/Birrapoint.Web/e2e/` that a path, folder or glob matches (R-4). Shared, so the two hooks cannot disagree.
2. **`.claude/hooks/e2e-edit-guard.js`** (new): reads the hook input, and prints the "ask" decision (R-1) when `file_path` is protected. Silent in every other case.
3. **`.claude/hooks/guard.js`**:
   - carry the working directory across segments (R-6);
   - block rule (FR-169): `sed -i`/`--in-place`, `perl -i`/`-pi`, `>`/`>>` redirection, `tee`, `Set-Content`, `Add-Content`, `Out-File` and their aliases;
   - ask rule (FR-175): `rm`, `git rm`, `mv`, `git mv`, `cp` destination, `Remove-Item`, `Move-Item`, `Copy-Item` destination and their aliases;
   - blocks win over asks (R-5). The existing rules do not change.
4. **`.claude/settings.json`**: PreToolUse entry for `Edit|Write|MultiEdit`. No allow-list entry: `Bash(npm run:*)` already covers `npm run e2e:*` (FR-174).
5. **`.claude/hooks/stop-check.js`**: run both test files when any hook, helper or test changes.
6. **Instructions**: `qa-engineer.md` (FR-171), `deliver.md` (FR-172), `senior-code-reviewer.md` and `review-pr.md` (FR-173).
7. **Docs**: the hooks line in `CLAUDE.md`. No ADR: the reasons are in research R-5 and R-7, and no architecture changes.

## Test strategy

- `node .claude/hooks/e2e-edit-guard.test.js` (new): tracked spec, helper and config ask; new, untracked and outside files stay silent; backslashes and different case on Windows; unparsable input; no git repository.
- `node .claude/hooks/guard.test.js`: new blocked, asked and allowed cases, including `cd` first, folder, glob, `bash -c`, reads, writes of new files, and a command that both asks and blocks. All existing cases stay green.
- By hand (SC-062): in a live session, one Edit of an existing spec (refused at the prompt) and one new file, then removed.
- By hand (SC-063): the reviewer on a diff that touches `e2e/`. This PR does not touch it, so PR #175 is used and nothing is posted.
- No backend or frontend suite: neither stack changes.

## Owning agents

| Part | Agent |
|---|---|
| Hooks, tests, settings (1–5) | Main session: no agent owns `.claude/` |
| Instructions and `CLAUDE.md` (6–7) | Main session |

## Files

- **Create**: `.claude/hooks/e2e-files.js`, `.claude/hooks/e2e-edit-guard.js`, `.claude/hooks/e2e-edit-guard.test.js`.
- **Modify**: `.claude/hooks/guard.js`, `.claude/hooks/guard.test.js`, `.claude/hooks/stop-check.js`, `.claude/settings.json`, `.claude/agents/qa-engineer.md`, `.claude/agents/senior-code-reviewer.md`, `.claude/commands/deliver.md`, `.claude/commands/review-pr.md`, `CLAUDE.md`.
