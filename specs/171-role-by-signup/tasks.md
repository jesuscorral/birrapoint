# Tasks: Role granted by the sign-up path

**Input**: [spec.md](spec.md), [plan.md](plan.md), living contracts.

Tests come first and must fail before the code (Constitution III). Owners: BE backend-, FE frontend-, QA qa-, IN infra-engineer, DK docs-keeper.

## Phase 1: Foundational

- [X] T001 [P] (IN) Failing assertions in `infra/keycloak/RealmProd.test.sh`: the default role has no BirraPoint role, and `BREWER` exists
- [X] T002 (IN) `BREWER` and the default role in `infra/keycloak/birrapoint-realm.json`; comments of `realm-prod.jq`
- [X] T003 [P] (IN) Neutral texts in `infra/keycloak/themes/birrapoint/login/messages/messages_{es,en}.properties`; check that `register.ftl` and `login.ftl` link to each other
- [X] T004 [P] (BE) Tests of `GrantRealmRoleAsync` (grants, repeats, keeps other roles, unknown role or user fails) in `tests/BuildingBlocks/BuildingBlocks.Keycloak.Admin.Tests/`
- [X] T005 (BE) `GrantRealmRoleAsync` in `src/BuildingBlocks/BuildingBlocks.Keycloak.Admin/` and in `TestHost/FakeKeycloakAdminClient.cs`
- [X] T006 [P] (QA) API tests of `POST /me/roles`: each role `204` for the caller's own subject, repeated `204`, other values and empty `400`, no token `401`, in `tests/BirraPoint.Api.IntegrationTests/Modules/Organization/Accounts/`
- [X] T007 [P] (QA) Tests in `tests/BirraPoint.Api.IntegrationTests/Auth/`: the `BREWER` policy, and a brewer gets `403` on organizer and judge endpoints
- [X] T008 (BE) `Policies.Brewer`, its policy in `AuthenticationExtensions.cs`, and `Accounts/{Setup.cs,GrantRole/}` in `src/Modules/BirraPoint.Organization/`

## Phase 2: User Story 51 - Right workspace (P2, needed by the others)

**Independent test**: sign in with each role and each combination.

- [X] T009 [P] [US51] (FE) Jest tests in `src/Birrapoint.Web/src/app/core/auth/`: landing and guards for one, two and three roles, and an active role the account does not hold
- [X] T010 [US51] (FE) `BREWER` in `active-role.service.ts`, `role-landing.ts`, `role.guard.ts`, `role-select`, `bp-page-shell` and `user-settings`; empty `/brewer/entries` in `features/brewer/`

## Phase 3: User Stories 49 and 50 - Sign-up paths (P1)

**Independent test**: create an account from each button.

- [X] T011 [P] [US49] (FE) Jest tests of the path service and `auth-return`: automatic grant, confirmation when the tab did not start it, invalid link, not signed in, error with retry, refresh before navigating, destinations
- [X] T012 [P] [US50] (FE) Jest tests of `welcome` (organizer path, account without a role) and of `public-competition-detail` (both buttons)
- [X] T013 [US49] (FE) Path service in `core/auth/`, `features/auth/auth-return/`, route `/auth/return`, session check rule in `keycloak.providers.ts`
- [X] T014 [US49] (FE) `features/registration/` with the two provisional pages and their guards; buttons in `public-competition-detail.component.ts`
- [X] T015 [US50] (FE) `welcome.component.ts`: organizer path and variant without a role
- [X] T016 [US49] (FE) Check the new pages in the browser at 360 px

## Phase 4: End to end and polish

- [X] T017 [P] (QA) New `src/Birrapoint.Web/e2e/us49-signup-roles.spec.ts` for quickstart scenario 49, written before Phase 3 lands: roles in Keycloak per path, existing account, crafted link, sign-up without a button
- [X] T018 (QA) Approved changes to the existing E2E files (plan, table), with the new pages in the axe sweep
- [X] T019 Bring the local Keycloak up to date in the way the user chose (plan, Local environment)
- [X] T020 Gates: affected test classes, one full integration run, lint, format, `build:budget`, `RealmProd.test.sh`, `e2e:smoke` plus the new spec
- [X] T021 (DK) `Docs/deployment/keycloak-admin.md` (hardening text and how to change an existing realm), `Docs/deployment/{azure,aws}.md` if their checks change, `Docs/arquitectura_viva.md`, `Docs/modules.md`, `CLAUDE.md` (policies), note in ADR-0049

## Dependencies

- T001 → T002. T004 → T005 → T008. T006 and T007 → T008.
- Phase 2 → Phase 3. The PWA needs only the contract, so Phases 1 and 2 run in parallel.
- T017 and T018 pass only after T002, T008, T015 and T019.

## Coverage

| Requirement | Tasks |
|---|---|
| FR-195 | T001, T002, T017 |
| FR-196, FR-197 | T004 to T008, T017 |
| FR-198, FR-199 | T003, T011, T013, T017 |
| FR-200, FR-201 | T011, T013, T017 |
| FR-202 | T011, T014, T017 |
| FR-203 | T007 to T010 |
| FR-204 | T012, T015, T017 |
| FR-205 | T003, T016, T018 |
| SC-072, SC-074 | T017 |
| SC-073 | T017 |
| SC-075 | T018 |
