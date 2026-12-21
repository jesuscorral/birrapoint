# 0048 - E2E suite as a CI gate

**Status:** Accepted
**Date:** 2026-12-21

## Context

ADR-0040 and the one-command run (`npm run e2e:stack`) gave the Playwright suite a green local baseline, but nothing
in the pipeline ran it. A regression in a journey (login, import, tables, offline sync, closing) reached `main`
unless someone ran the suite by hand. The full suite takes 12-14 min locally, too long for every PR; the `@smoke`
subset (10 tests) takes about 6 min.

## Decision

1. **Smoke gates PRs, `main` and releases.** `ci.yml` and `release.yml` call the reusable `e2e.yml` with `@smoke`,
   in parallel with `gates`. `images` needs both. Docs-only PRs keep the existing `paths-ignore` and run nothing.
2. **Full suite nightly.** `e2e-nightly.yml` (03:00 UTC and `workflow_dispatch`) runs everything on `main`'s head.
3. **Flaky tests fail the run.** A test that passes only on retry counts as failed. It is fixed or quarantined.
4. **Quarantine.** Tag the test `@quarantine` and open an issue naming it (the issue number never goes in the test).
   `--smoke` and the nightly `full` job exclude the tag. The nightly `quarantine` job runs those tests with
   `allow-failure` so their history stays visible without blocking anyone. Removing the tag ends the quarantine.
5. **The stack runs on the runner through `npm run e2e:stack`.** One code path with local runs. No separate
   deployed environment.
6. **CI skips Aspire's npm install.** `AppHost.cs` calls `WithNpm(install: false)` when `CI` is `true`, so the only
   install is the pipeline's `npm ci --ignore-scripts`. Local runs are unchanged.
7. **Docker Hub login only when the read-only token is present.** Fork PRs get no secrets and pull anonymously.
8. **Sharding is supported, off.** `e2e.yml` accepts `shards > 1` (matrix plus merged report). The nightly uses 1
   until the measured time says otherwise.

## Alternatives considered

| Alternative | Why not |
|---|---|
| Separately deployed test environment | Needs cloud cost, state and secrets for a check the runner can do; the AppHost already defines the stack. |
| `docker compose` with built images | A second description of the stack that drifts from the AppHost, and the local run would no longer match CI. |
| Full suite on every PR | 12-14 min locally, more flaky surface per PR; smoke covers the main journeys, the nightly covers the rest. |

## Consequences

- PRs and releases take as long as the slower of `gates` and the smoke job (about 6 min locally, plus runner start and
  image pulls); `images` waits for it. Measured CI times are recorded in `Docs/arquitectura_viva.md`.
- Docker Hub pulls (`postgres`, Mailpit) count toward rate limits. The optional login avoids them; fork PRs may still
  hit anonymous limits.
- Fork PRs run the smoke job without Docker Hub secrets.
- A regression outside the smoke subset is found the next night, not on the PR.
- The quarantine path needs discipline: an open issue per tagged test, tag removed when fixed.
- Setup, check names and the required-check caveat: [`Docs/deployment/ci-setup.md`](../deployment/ci-setup.md).
