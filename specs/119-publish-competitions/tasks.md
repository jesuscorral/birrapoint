# Tasks: Publish a competition and list published competitions on public pages

**Input**: [spec.md](spec.md), [plan.md](plan.md), [research.md](research.md), living contracts.

Tests come first and must fail before the code (Constitution III). Owners: BE backend-, FE frontend-, QA qa-, IN infra-engineer, DK docs-keeper.

## Phase 1: Foundational

- [ ] T001 [P] (BE) Unit tests for the slug text rule and the registration state (every row of FR-189, first and last day, midnight in Madrid) in `tests/BirraPoint.Api.UnitTests/Modules/Organization/Domain/`
- [ ] T002 (BE) `CompetitionSlug`, `RegistrationState`, `RegistrationWindow` in `src/Modules/BirraPoint.Organization/Domain/`
- [ ] T003 (BE) `Slug` column: configuration, unique index, check constraint and migration with backfill (R-119-6) in `src/Modules/BirraPoint.Organization/Persistence/`; run the `migration-safety` skill
- [ ] T004 (QA) Send a registration window and a category in every shared API seed that reaches `Active` (the `*ApiTestBase.cs` classes); stays green before and after Phase 2

## Phase 2: User Story 46 - Publish (P1)

**Independent test**: publish an incomplete draft, complete it, publish, copy the link.

- [ ] T005 [P] [US46] (BE) Unit tests for `Publish` and the `Update` guard in `CompetitionTests.cs`
- [ ] T006 [P] [US46] (QA) API tests: `409 publication-incomplete` with all missing items and unchanged state, slug on success, same name twice, rename keeps the slug, clearing a date while `Active`, in `Modules/Organization/Competitions/Features/`
- [ ] T007 [P] [US46] (FE) Jest tests: "Publicar" label and confirmation, missing items, public link and announced copy, in `organizer-dashboard.component.spec.ts`
- [ ] T008 [US46] (BE) `Competition.Publish`, `Update` guard, error `PublicationIncomplete` in `Domain/` and `Errors/`; move the seeds that call `ChangeState(Active)` (`TestHost/OrganizationSeed.cs` and two unit test classes) to `Publish`
- [ ] T009 [US46] (BE) `Competitions/ChangeState` publishes under the advisory lock; `List`, `Get` and `CompetitionDetailDto` return `slug`
- [ ] T010 [US46] (FE) Dashboard changes in `organizer-dashboard.component.ts` and `core/api/competitions-api.service.ts`

## Phase 3: User Stories 47 and 48 - Public endpoints (P1)

- [ ] T011 [P] [US47] (QA) API tests: listing without a token, states, order, exact set of fields, `https` logo rule, in `Modules/Organization/PublicCompetitions/`
- [ ] T012 [P] [US48] (QA) API tests: detail, categories with style names, unknown slug and draft give the same `404`, full competition, in `Modules/Organization/PublicCompetitions/`
- [ ] T013 [P] (QA) Test that lists every anonymous endpoint and fails on a new one (FR-191) in `tests/BirraPoint.Api.IntegrationTests/Auth/`
- [ ] T014 [P] (QA) Tests for the client limit: `429` with `Retry-After`, separate quotas behind three hops, forged `X-Forwarded-For` does not reset the quota, HSTS tests still green, in `Operations/`
- [ ] T015 [US47] (BE) `PublicCompetitions/List` and `Setup.cs`, registered in `OrganizationModule.cs`
- [ ] T016 [US48] (BE) `PublicCompetitions/GetBySlug`
- [ ] T017 (BE) `PublicRead` policy in `Policies.cs` and `RateLimitingExtensions.cs`; `ForwardedHeadersExtensions.cs` used by `Program.cs`
- [ ] T018 [P] (IN) `ForwardedHeaders__ClientIpHops = 3` with a failing plan test first in `infra/{azure,aws}/environments/prod/`; check that the API runtime image has `Europe/Madrid`

## Phase 4: User Stories 47 and 48 - Public pages (P1)

- [ ] T019 [P] [US47] (FE) Jest tests for list (data, empty, error with retry) and for the welcome link
- [ ] T020 [P] [US48] (FE) Jest tests for detail: actions per registration state (FR-194), "disponible pronto" message without sign-in, not found
- [ ] T021 [US47] (FE) `features/public-competitions/` list, API service, lazy routes in `app.routes.ts`, link in `welcome.component.ts`
- [ ] T022 [US48] (FE) Detail page with logo placeholder and not-found state; check at 360 px

## Phase 5: End to end and polish

- [ ] T023 (QA) New `src/Birrapoint.Web/e2e/us46-publish.spec.ts` for quickstart scenario 46, written before T010 and T021 land
- [ ] T024 (QA) Approved changes to the ten existing E2E specs and `support/organizer-wizard.ts` (plan, table)
- [ ] T025 [P] (QA) `GET /public/competitions` in `tests/perf/api-budgets.js`
- [ ] T026 Gates: affected test classes, one full integration run, `build:budget`, `e2e:smoke`, `terraform test`
- [ ] T027 (DK) ADR-0053, `arquitectura_viva.md`, `modules.md`, deployment checks, `CLAUDE.md` if the layout changes

## Dependencies

- Phase 1 → 2 → 3. T017 needs nothing from Phase 2. T018 is independent.
- Phase 4 needs only the contract, so it runs in parallel with Phases 2 and 3.
- T024 must land together with T009 and T010, because publishing without a window stops working there.

## Coverage

| Requirement | Tasks |
|---|---|
| FR-182, FR-186 | T007, T010, T023 |
| FR-183 to FR-185 | T005, T006, T008, T009 |
| FR-187, FR-188, FR-190 | T011, T012, T015, T016 |
| FR-189 | T001, T002, T012 |
| FR-191 | T013 |
| FR-192 | T014, T017, T018, T027 |
| FR-193, FR-194 | T019 to T024 |
| SC-067 to SC-071 | T023, T011, T024, T025, T026 |
