# Quickstart: E2E gate on pull requests and a nightly full suite

## 1. PR gate (US39, SC-057, SC-059)

Open a PR that changes code. In the checks, `CI / e2e / e2e` runs next to `gates / backend` and `gates / frontend`, and `images` starts only after all of them pass. The E2E job log shows the stack-ready time, the 10 smoke tests passing, and the AppHost stopping. Total job time is under 15 min.

## 2. Failure artifacts (SC-060)

On a throwaway branch, break one smoke journey. The E2E job fails and uploads an artifact with `playwright-report/`, `junit.xml`, the traces and `apphost.log`.

## 3. Release (FR-161)

`gh workflow run release.yml -f ref=main -f bump=patch`: the job `e2e` runs on the resolved SHA, and `images` waits for it.

## 4. Nightly (US40, SC-058)

`gh workflow run e2e-nightly.yml` on main: job `full` runs every non-quarantined test, with flaky tests counted as failures, in under 30 min. Job `quarantine` runs `@quarantine` tests without deciding the result, or skips when there are none.

## 5. Quarantine (US41, FR-165)

Tag a test `@quarantine`. Locally, `npm run e2e:smoke -- --list` no longer lists it, and the PR job does not run it. The nightly `quarantine` job does.

## 6. Local behaviour unchanged (FR-163)

With `CI` unset, `npm run e2e:smoke` still has Aspire install the web app's packages, as before. In CI the AppHost log shows no frontend installer resource.
