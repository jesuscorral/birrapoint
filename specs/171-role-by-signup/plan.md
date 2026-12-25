# Implementation Plan: Role granted by the sign-up path

**Branch**: `feature/171-role-by-signup` | **Date**: 2026-12-25 | **Spec**: [spec.md](./spec.md)

## Summary

The realm stops giving `ORGANIZER` by default. Each button records its path, sends the person to Keycloak and brings them back to `/auth/return`, where the PWA calls `POST /me/roles`, refreshes the token and goes to the destination. The mechanism is fixed by [ADR-0049](../../Docs/adrs/0049-role-by-sign-up-path.md) and was checked in [the spike](../116-registration-governance/research.md) (R-1).

## Technical Context

**Stack**: C# 14 / .NET 10, Angular 20, Keycloak 26. No new dependency.

**Storage**: none. No table, no migration.

**Testing**: xUnit, `WebApplicationFactory`, Keycloak container tests of the admin block, Jest, Playwright + axe.

**Contracts**: [`rest-api.md`](../001-birrapoint-mvp/contracts/rest-api.md) §Accounts and [`quickstart.md`](../001-birrapoint-mvp/quickstart.md) scenario 49, amended with this plan.

## Constitution Check

| Gate | Status |
|---|---|
| Security (VII) | Pass: roles live only in Keycloak and are granted after an explicit user action; the API issues no token. The caller comes from the token, never from the body. |
| Blind anonymity | Pass: no judge payload changes. |
| Contract-first / TDD | Pass: contract amended first; each phase starts with failing tests. |
| Accessibility / performance | Pass: axe on every new page; new pages are lazy. |
| Dependencies | Pass: none added. |

## Decisions

| # | Decision | Reason |
|---|---|---|
| R-171-1 | The endpoint lives in Organization, `Accounts/GrantRole` | Registration belongs there (ADR-0050), and the module already uses the Keycloak admin block |
| R-171-2 | New `GrantRealmRoleAsync(userId, realmRole)` in `BuildingBlocks.Keycloak.Admin`, reusing the private role logic | The existing method looks people up by email and resets passwords |
| R-171-3 | A Keycloak failure gives the generic `500`; the page offers a retry | The error catalog is closed, and the client does the same for any failure |
| R-171-4 | Judge and brewer buttons always call `login()`, also when signed in | The public pages start without checking the session. With an open session Keycloak returns at once, without a form |
| R-171-5 | The path kept in `sessionStorage` is removed only after a successful grant | A reload or a retry in the same tab does not ask for confirmation again |
| R-171-6 | Provisional pages at `/concursos/:slug/juez` and `/concursos/:slug/cervezas`, guarded by the real role | Definitive addresses for #170 and #120. Without the role they send the person to `/concursos/:slug` |
| R-171-7 | Only `/concursos` and `/concursos/:slug` skip the session check at start | Otherwise reloading a registration page would lose the session |
| R-171-8 | The granted role becomes the active one of the tab | It takes the person to the workspace of the button they pressed |
| R-171-9 | The sign-in and account creation texts of the theme stop saying "organizador" | The three paths share those screens |

## Approach

**Realm** (`infra/keycloak`): `BREWER` role; `default-roles-birrapoint` keeps only `offline_access`; comments and `RealmProd.test.sh` updated; neutral theme texts in Spanish and English.

**API**: `Policies.Brewer` and its policy in the host; `GrantRealmRoleAsync`; slice `Organization/Accounts/GrantRole` with a closed list of three roles.

**PWA**:

- `core/auth/`: `AppRole` gains `BREWER`. Landing, guards, role picker, page shell and settings work with the list of held roles instead of the organizer and judge pair. New `brewerGuard` and sign-up path service (start, read, finish).
- `features/auth/auth-return/`: lazy page with the states working, confirm, error with retry, invalid link and not signed in.
- `features/registration/`: the two provisional pages.
- `features/brewer/`: empty "Mis cervezas" at `/brewer/entries`.
- `welcome`: organizer button through the path service, and the variant for an account without a role.
- `public-competition-detail`: the two buttons start the path.

## Changes to existing E2E files (need the user's approval)

| File | Change | Reason |
|---|---|---|
| `us46-publish.spec.ts` | The two buttons lead to the Keycloak sign-in instead of announcing "disponible pronto" | FR-194 amended |
| `us1-auth.spec.ts` | Remove `test.fixme` and its comment; the assertions stay | Judges no longer hold `ORGANIZER` |
| `a11y/routes.a11y.spec.ts` | The judge of the sweep also gets `ORGANIZER`, so `/select-role` is still scanned; add the new pages | The picker no longer appears by accident |
| `support/auth.ts`, `support/keycloak-admin.ts` | Comments; helpers to read the roles of an account and to grant one | Used by the new specs |

New file: `us49-signup-roles.spec.ts`.

## Local environment

Keycloak imports the realm only on its first start, so a running local Keycloak keeps the old default role. Two ways, and the user chooses:

1. **Patch the running realm** through the Admin API: create `BREWER` and take `ORGANIZER` out of the default role. Accounts are kept, but the self-registered ones lose `ORGANIZER` until they press the button again.
2. **Recreate the `keycloak` database**: a clean import. All local accounts are lost.

## Risks

- **Stale path in the tab**: someone presses a button, gives up, and later opens a crafted link with the same role and competition in that tab. The role is granted without confirmation, but it is the one they asked for.
- **Role granted and refresh failed**: the page shows the error; the retry is harmless because the grant is idempotent.
