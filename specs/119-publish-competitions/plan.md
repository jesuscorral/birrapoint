# Implementation Plan: Publish a competition and list published competitions on public pages

**Branch**: `feature/119-publish-competitions` | **Date**: 2026-12-23 | **Spec**: [spec.md](./spec.md)

**Depends on**: PR #190 (#116) merged to `main` before the PR of this feature. Its branch is already merged into this one.

## Summary

Publishing is the existing `Draft → Active` transition with preconditions and a permanent slug. Two anonymous read endpoints in a new `PublicCompetitions` area of Organization serve two lazy Angular pages. The host gains a per-client rate limit, and with it the real client address behind three proxies.

## Technical Context

**Stack**: C# 14 / .NET 10, EF Core + Npgsql, Angular 20. No new dependency.

**Storage**: `organization."Competitions"."Slug"` (one migration).

**Testing**: xUnit, `WebApplicationFactory` + Testcontainers, Jest, Playwright + axe, `terraform test`, k6.

**Constraints**: reads p95 < 200 ms; initial JS ≤ 500 KB gzip; WCAG 2.1 AA.

**Contracts**: [`rest-api.md`](../001-birrapoint-mvp/contracts/rest-api.md) §Competitions, §Public competitions and §Error catalog; [`data-model.md`](../001-birrapoint-mvp/data-model.md) §Competition; [`quickstart.md`](../001-birrapoint-mvp/quickstart.md) scenario 46. All amended with this plan.

## Constitution Check

| Gate | Status |
|---|---|
| Security: anonymous access | Pass with v1.8.0 (PR #190), which approves exactly this listing. A test pins the anonymous endpoints. |
| Blind anonymity | Pass: the DTOs have no entrant, judge or entry field; a contract test checks the exact set of fields. |
| State machine | Pass: same states, one more precondition. |
| Contract-first / TDD | Pass: contracts amended first; each phase starts with failing tests. |
| Accessibility / performance | Pass: axe on both pages; lazy routes; k6 budget on the listing. |
| Dependencies | Pass: none added. |

## Approach

**Domain** (`Organization/Domain`): `Competition.Slug`, `Competition.Publish`, a guard in `Update`; `CompetitionSlug` (text to slug) and `RegistrationState` + `RegistrationWindow` (pure rule). New error `PublicationIncomplete`.

**Slices**: `Competitions/ChangeState` publishes when the target is `Active`; `List` and `Get` return `slug`. New `PublicCompetitions/{List,GetBySlug}` + `Setup.cs`: group `/api/v1/public/competitions`, `AllowAnonymous`, rate-limit policy. Style names come from `IStyleCatalog`.

**Host**: `ForwardedHeadersExtensions` (research R-119-1), policy `PublicRead` in `RateLimitingExtensions`.

**Infra**: `ForwardedHeaders__ClientIpHops = 3` in the API of both roots, with a plan test in each.

**PWA**: lazy `features/public-competitions/` with list, detail, API service and "not found" state; routes `/concursos` and `/concursos/:slug` without guards; a link on the welcome page. The dashboard says "Publicar", names what is missing and shows the public link with a copy button.

**Docs**: ADR-0053 (anonymous surface: client address and rate limit), `Docs/arquitectura_viva.md`, `Docs/modules.md`, post-deploy check in `Docs/deployment/{azure,aws}.md`.

## Changes to existing E2E specs (need the user's approval)

Ten files press "Activate" on competitions without a registration window. No assertion is removed or loosened.

| Change | Files |
|---|---|
| Label `Activate` → `Publicar` | `us6`, `us7`, `us8`, `us9`, `us10`, `us11`, `us12`, `us13-dashboard`, `us45`, `a11y/routes` |
| Call the new helper `setRegistrationWindow` before publishing | the same ten |
| Also define a category | `us13-dashboard` |
| Wait for the running mock before removing it (`unrouteAll`), a race in the test itself, also seen on `main` | `us11` |
| Add the helper; add both public pages to the axe sweep | `support/organizer-wizard.ts`, `a11y/routes` |

The confirmation keeps its sentence `This moves "X" to …`, which `us13-dashboard` asserts, and adds one about public visibility.

## Structure

```text
src/Modules/BirraPoint.Organization/{Domain,Errors,Persistence,Competitions,PublicCompetitions}/
src/BirraPoint.Host/{Program.cs,Extensions/}      src/BirraPoint.Common/Security/Policies.cs
src/Birrapoint.Web/src/app/{app.routes.ts,core/api,features/{public-competitions,dashboard,auth/welcome}}
infra/{azure,aws}/environments/prod/{main.tf,tests/plan.tftest.hcl}
```

## Risks

- **Proxy hops** are deduced from documentation; a wrong number makes visitors share a quota. Mitigation: setting per environment and the post-deploy check.
- **Clearing the dates at the same instant as publishing** can leave a published competition without a window. It shows as closed, which is safe, and the organizer can set the dates again.
