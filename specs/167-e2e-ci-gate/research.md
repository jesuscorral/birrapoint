# Research: E2E gate on pull requests and a nightly full suite

## R-1 Skip the AppHost's own npm install in CI (FR-163)

- **Finding**: Aspire.Hosting.JavaScript 13.6.5 has `WithNpm(bool install = true, string installCommand, string[] installArgs)`. Its XML docs say: "When false, only sets the package manager annotation without creating an installer resource." The aspire.dev page "Set up JavaScript apps in the AppHost / Configure package managers" confirms that auto-install is the default in run mode.
- **Decision**: in `AppHost.cs`, call `.WithNpm(install: false)` on the `frontend` resource only when the `CI` configuration value is `true`. GitHub Actions sets `CI=true`, and the AppHost builder reads environment variables into configuration. Locally nothing changes. In CI the pipeline's `npm ci --ignore-scripts` is the only install.
- **Rejected**: `WithNpm(installCommand: "ci", installArgs: ["--ignore-scripts"])` in CI. It reinstalls everything a second time, which wastes about a minute.

## R-2 Running the stack on the runner

- **Decision**: the workflow runs the one-command run from #166 (`npm run e2e:stack -- <args>`). The script starts the AppHost with the `http` profile and unsecured transport. It waits for the PWA, API, Keycloak and Mailpit, runs Playwright, stops the process group on Linux (SIGINT, 30 s grace, then SIGKILL), and writes `src/Birrapoint.Web/e2e-logs/apphost.log`. Using the script keeps one code path between local runs and CI, and gives the Linux stop path its first real run (the #175 review, m4).
- **Image sources**: `postgres:16` and Mailpit come from Docker Hub, Keycloak from quay.io. Docker is preinstalled on `ubuntu-latest`.
- **Build**: `dotnet run` builds the AppHost, the API and its modules on the first start, which costs a few minutes and counts toward SC-057. No separate build step is needed.

## R-3 Reports and artifacts

- With `CI` set, the Playwright config (#166) uses list, HTML (`open: never`) and JUnit (`test-results/junit.xml`) reporters, plus `trace`/`video: retain-on-failure` and `screenshot: only-on-failure`. These paths are relative to `e2e/`, the config folder: the HTML report goes to `src/Birrapoint.Web/e2e/playwright-report/`, and JUnit, traces and videos to `src/Birrapoint.Web/e2e/test-results/`. The implementing agent checks these paths with Context7 (Playwright 1.61) before wiring the upload.
- Upload on `failure()` with `actions/upload-artifact`, using the same SHA pin as `quality-gates.yml`.
- **Workers**: Playwright's default in CI is half the vCPUs, which is 2 on the standard 4-vCPU runner. The workflow passes `--workers=2` explicitly so the count does not depend on the runner size.

## R-4 Smoke, quarantine and filters (FR-165)

- `npm run e2e:smoke` (the script's `--smoke`) becomes `--grep @smoke --grep-invert @quarantine`, so a quarantined smoke test is skipped locally and in CI alike. The script's unit test covers it.
- The reusable workflow inputs are `ref`, `grep`, `grep-invert` (default `@quarantine`), `shards` (default 1) and `allow-failure` (default false). `allow-failure` exists because a calling job (`uses:`) cannot set `continue-on-error`, so the reusable workflow applies it to its test step.
- **Nightly**: one job runs the full suite without quarantined tests. A second job runs only `@quarantine` with `allow-failure: true`. It first lists the matching tests and skips starting the stack when there are none.

## R-5 Sharding (FR-162)

- Playwright supports `--shard=i/n` with the `blob` reporter, then `npx playwright merge-reports --reporter html ./all-blob-reports` in a follow-up job. This needs `actions/download-artifact`, pinned by SHA. The implementing agent checks this with Context7 (Playwright 1.61).
- **Decision**: `e2e.yml` supports `shards > 1` (a matrix plus a merge job), but the nightly starts at `shards: 1`, because the local full run takes 12–14 min with 2 workers. It is sharded only if the measured CI time misses SC-058, as a follow-up after merge.

## R-6 Docker Hub login (FR-164)

- The deploy workflows use the secrets `DOCKERHUB_USERNAME` and `DOCKERHUB_READ_TOKEN`. A reusable workflow receives secrets only if the caller passes them (`secrets: inherit` or explicit), and fork PRs get none. Secrets cannot appear in a step `if:`, so they are mapped to job `env` and the step runs only when `env.DOCKERHUB_READ_TOKEN != ''`. The step uses `docker/login-action`, with the same SHA pin as `ci.yml`.
- **Decision**: always log in when the token is present. It costs nothing and avoids rate-limit flakes, so there is no need to wait for one to happen.

## R-7 Concurrency and triggers

- `e2e.yml` is called from `ci.yml`, which already has `concurrency: ci-${{ github.ref }}`, cancelling on PRs. A reusable workflow called inside that run inherits the run's cancellation. So `e2e.yml` declares a job-level `concurrency` only when called from the nightly: `e2e-nightly` in `e2e-nightly.yml` at workflow level, not cancelling.
- `ci.yml` keeps its `paths-ignore`, so docs-only PRs produce no E2E check. `ci-setup.md` documents this caveat for making it a required check.
- `release.yml`: `images` needs `[prepare, gates, e2e]`, and `e2e` uses `ref: needs.prepare.outputs.sha`.
