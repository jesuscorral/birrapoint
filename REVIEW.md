# Review instructions

Rules for every review of this repository. The `senior-code-reviewer` agent (`/review-pr`) and the built-in
`/code-review` both read this file from `main`. Project facts and invariants live in `CLAUDE.md`.

## Before reviewing

Read the linked issue (`Closes #n` in the PR body) and its `specs/NNN-<slug>/spec.md` and `tasks.md`, to know what the
change must deliver. Review what changed and what it breaks. Don't audit untouched code.

## What to check (in priority order)

1. **Correctness**: logic errors, races (one-shot flips need a row lock or a unique constraint),
   emits/enqueues before commit, unhandled `409/404` paths, idempotent replay, offline outbox
   behavior, disposal/timeouts.
2. **Project invariants (CLAUDE.md)**: blind anonymity (no entrant fields in judge DTOs, events,
   judge views or Dexie; only `EntryInstructions`/`AbvPercent` allowed); state machine gates;
   locked-on-submit and table-close immutability; scoring caps; deny-by-default auth, `ORGANIZER`/
   `JUDGE` policies, `404` for out-of-scope; closed error catalog; no secrets or personal data in
   logs.
3. **Spec-first discipline**: behavior backed by spec/task; contracts, `data-model.md`,
   `quickstart.md`, `Docs/arquitectura_viva.md` and ADRs updated in the same PR; tests exist for new
   behavior (TDD order) and would fail without the change.
4. **Architecture**: vertical slices (no cross-slice internals, no layered folders), MediatR +
   FluentValidation in the pipeline, Minimal APIs; Angular standalone + Signals + `@if/@for`,
   FSD layering (`shared/` never imports `core/`, API services used by ≥ 2 features in
   `core/api/`); accessibility (keyboard alternative for drag & drop, focus trap in dialogs, WCAG
   contrast).
5. **Infra/CI** (when touched): least privilege, no secrets in images/logs/repo, idempotent
   scripts, Terraform `fmt`/`validate`-clean, Pester coverage for new `.psm1` logic; a shared
   behavior change applied to both cloud roots (`infra/azure`, `infra/aws`).
6. **EF migrations** (when touched): the checks in `.claude/skills/migration-safety/SKILL.md`.
7. **E2E assertions** (when the diff touches `src/Birrapoint.Web/e2e/`): the suite is the contract.
   Look at every changed or removed assertion, deleted specs and helpers included. If your output
   has an "E2E assertions" section, list them all there. Each weakened one is a Major finding:
   removed, loosened, a broader matcher, a longer tolerance that hides a defect, or moved behind
   `fixme`/`skip` without a reason approved in the issue or spec. A weakening the issue or spec
   approves by name is listed as "Yes, approved (#n)" without a finding; anything it also loses that
   the approval does not mention is still Major. Removing the specs of a story the spec retires is
   not a weakening; say which story.

## Severity

| Severity | Means | In `/code-review` |
|---|---|---|
| Blocker | Invariant or security violation, data loss, or broken behavior | Important |
| Major | Likely bug, or a missing test or doc for new behavior | Important |
| Minor | Improvement | Nit |

## Evidence

- Every finding cites `file:line` and says why it matters. If unsure, say so instead of guessing.
- When a finding depends on framework behavior (EF Core, ASP.NET Core, Angular, Keycloak, Dexie…),
  verify it with Microsoft Learn or Context7 before reporting it instead of relying on memory.

## Do not report

- Formatting and style: linters and formatters gate CI.
