---
description: Fix the findings of the senior-code-reviewer comment on a PR, re-run gates and push
argument-hint: <PR number> [finding ids, e.g. B1 M2; default all Blocker + Major]
---

Address the review on PR $ARGUMENTS.

1. `gh pr view <n> --json headRefName,comments` and find the latest `## Review — PR #<n>` comment.
   Switch to the PR branch (`git switch <headRefName>`, `git pull`).
2. Select the findings: the ids given in the arguments, otherwise every Blocker and Major. List
   them with the agent that owns each file (backend-, frontend-, qa-, infra-engineer). Minors only
   if asked.
3. Verify each finding against the code before fixing; if one is wrong or needs a spec decision,
   say so instead of changing code.
4. Fix findings directly, or delegate sizeable ones to the owning agent. A Blocker/Major that is a
   bug gets a test first (fails without the fix);
   Minors are fixed without a dedicated test unless they are a user-visible bug. One owner per
   finding: whoever fixes the code writes the test and the fix together, no separate qa round.
5. Run the gates of the stacks touched, tests limited to the affected classes
   (`.claude/scripts/test-summary.sh <project> "<filter>"`); CI runs the full suite on push. If
   behavior or a decision changed, run `docs-keeper`.
6. Commit `fix(<scope>): address PR #<n> review`, push, and reply with a short
   finding → fix (or "not changed, because …") list. Don't re-request review or merge.
