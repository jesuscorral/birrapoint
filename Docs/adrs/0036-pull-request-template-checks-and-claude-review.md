# 0036 - Pull request template, PR checks and automated Claude review

**Status:** Accepted (amended 2026-11-06: the CI review was removed; amended 2026-12-21: `pr.yml` runs on `pull_request`; amended 2026-12-22: review rules in `REVIEW.md`; see below)
**Date:** 2026-11-05
**Note (ADR-0046):** The setup referenced here as `infra/ci-setup.md` is now `Docs/deployment/ci-setup.md`.

## Context
PR descriptions were free text written by `/deliver` or by hand, with uneven structure. Large PRs (PR #89 moved 724 files) did not say which files needed reading, and reviewers had to dig for test evidence and invariants touched. The senior-code-reviewer output was one long comment: verdict at the bottom, findings far from the lines they refer to. Reviews only ran from a local Claude Code session (`/review-pr`).

## Decision
- **Template**: `.github/pull_request_template.md` (English): "What and why" (requirements cited), "How to review" (reading order, mechanical vs key files), changes per area, invariants touched (CLAUDE.md non-negotiables), gate evidence, risks and rollback, collapsed screenshots/logs. `/deliver` builds every PR body from it with `--body-file`.
- **Checks and labels** (`pr.yml`, `pull_request_target`): `check-pr.sh` fails on a non-Conventional Commits title (task ids allowed at the end, as before) or an empty "What and why" (template hints in `<!-- -->` don't count); bots are skipped. `actions/labeler` (SHA-pinned) applies area labels from `.github/labeler.yml`; `pr-size.sh` applies one `size/XS…XL` label from additions + deletions. `pull_request_target` lets fork PRs be labeled; the workflow runs only the base branch's code and passes title/body through environment variables, never interpolated into scripts.
- **Review format**: senior-code-reviewer puts the verdict first and collapses "Verified OK"; `/review-pr` also posts each Blocker/Major as a line comment through `POST /pulls/{n}/comments`. The `/reviews` endpoint stays blocked by `guard.js`, so a review can never approve or request changes.
- **CI review** (`claude-review.yml`): `anthropics/claude-code-action` (SHA-pinned) reviews PRs to `main` when opened, reopened or marked ready, and on manual dispatch (same-repository PRs only), with the same agent rules and comment format. Tools are limited to reading the repo, `git diff/log/show`, `gh pr view/diff/comment` and inline comments. It is opt-in: without `CLAUDE_CODE_OAUTH_TOKEN` or `ANTHROPIC_API_KEY` the job only prints a notice (setup in `infra/ci-setup.md` §3).

## Consequences
- Every PR has the same sections, the reading order and evidence are explicit, and labels allow filtering by area and size.
- Hand-made PRs must follow the title convention and fill "What and why", or `PR / check` fails. It is not a required check unless a ruleset makes it one.
- The CI review costs tokens per opened PR (subscription quota or API billing); re-reviews after new commits are manual to keep that bounded. The repository is public: fork PRs get no secrets, and the action only runs for authors with write access; manual re-reviews refuse fork PRs, because the action restores `.claude/` and `CLAUDE.md` from the base branch only for `pull_request` events and a dispatched fork checkout would run the fork's Claude hooks with the secret present.
- Two more third-party actions with write tokens; both are pinned by SHA and kept current by Dependabot.
- Rejected: `amannn/action-semantic-pull-request` and similar (a small script covers the rule and is tested like the other `.github/scripts`); posting reviews with `event: COMMENT` (would require relaxing the guard against approvals); reviewing on every push (cost).

## Amendment (2026-11-06): CI review removed
`claude-review.yml` is deleted at the user's request after its first runs failed on the Anthropic API call (credential side, not GitHub). Reviews stay local: `/review-pr` with the same reviewer rules, summary comment and line comments. The template, `pr.yml` checks and labels are unchanged. Re-adding a CI review means restoring the workflow from git history together with this ADR's security notes (fork refusal on manual runs, `.claude-pr/` on pull_request runs) and a working `CLAUDE_CODE_OAUTH_TOKEN` or `ANTHROPIC_API_KEY`.

## Amendment (2026-12-21): `pr.yml` runs on `pull_request`
Since 2026-12-02 GitHub blocks `pull_request_target` in public repositories unless an Actions policy allows it (https://github.blog/changelog/2026-11-02-pull_request_target-blocked-by-default-december-2/), so `pr.yml` ended in `startup_failure`, without any job, on every PR. `gh pr checks` does not list such a run, so nobody noticed for weeks. The workflow now runs on `pull_request` and still checks out the base branch, so a PR cannot change the scripts that judge it, although it can change the workflow file itself.

- Fork PRs get a read-only token on this event: they are checked but not labeled.
- Rejected: an Actions policy that allows `pull_request_target`. It is a repository setting outside the code, and it reopens a risky trigger only to label fork PRs, which this repository does not get.

## Amendment (2026-12-22): review rules in `REVIEW.md`
Claude Code's built-in `/code-review` cannot be edited, but it follows a root `REVIEW.md` taken from the default branch (https://code.claude.com/docs/en/code-review-local). What to check, the severities and the evidence rules moved there from the senior-code-reviewer agent, so both reviewers apply the same ones. The agent keeps its process, tools and output format, and reads the file from `origin/main`, so a PR cannot loosen the rules it is judged by.

- `/review-pr` stays the review of the workflow: only it fills the "E2E assertions" table and the format that `/address-review` reads. `/code-review` is an optional second pass.
- Rejected: a project skill named `code-review` that replaces the built-in one (it would lose its effort levels, `--fix` and future improvements), and a copy of the rules in each reviewer (they would drift apart).
