# 0049 - Role granted by the sign-up path

**Status:** Accepted
**Date:** 2026-12-22

## Context

Every self-registered account gets `ORGANIZER`, because the realm's default role includes it. Registration now has three entry points: "Crear cuenta de organizador", "Inscribirme como juez" and "Inscribir cervezas". Each must give only its own role (`ORGANIZER`, `JUDGE` or the new `BREWER`), also to an account that already exists. Keycloak does not know which button was pressed, and Principle VII forbids the API to issue tokens.

## Decision

1. **No default role.** `default-roles-birrapoint` loses `ORGANIZER`. A new account has no BirraPoint role until a path grants one.
2. **The path travels in the redirect URI**: `/auth/return?intent=organizer|judge|brewer&competition=<slug>`. The SPA client already accepts any path under its own origin and rejects other origins. New accounts use `prompt=create`.
3. **The API grants the role.** On return the PWA calls `POST /me/roles` `{ role }`. The endpoint accepts any authenticated user, only for their own account and only these three roles. It uses `BuildingBlocks.Keycloak.Admin`, is idempotent and never removes a role.
4. **The grant needs an explicit user action.** The PWA also keeps the intent in `sessionStorage` when the button is pressed. If it matches on return, the grant is automatic. If it does not (a crafted link, or the verification email opened in another tab), the page asks for one confirmation click.
5. **Forced token refresh.** After the grant the PWA refreshes the token, then navigates. Checked on Keycloak 26.2: a refresh returns the new role without a new sign-in (`specs/116-registration-governance/research.md`, R-1).

## Consequences

- A role says which workspace an account may open, nothing more. Anyone can obtain any of the three, as anyone can become an organizer today. Access to data still depends on ownership: own competitions, accepted applications, own entries.
- The API's service account needs permission to assign realm roles, which it already uses for judges.
- If the grant fails, the account is left without a role. The return page must offer a retry, and pressing any of the buttons again also repairs it.
- `verifyEmail` in production makes working SMTP a requirement for judges and brewers too, not only for organizers.

## Implementation note (2026-12-25)

- The organizer path uses `keycloak-js` `register()`. The judge and brewer paths use `login()`: the sign-in screen
  comes first and links to registration.
- The endpoint lives in the Organization module, `Accounts/GrantRole`.
- The path kept in `sessionStorage` is removed only after a successful grant, so a retry or a reload in the same tab
  does not ask for confirmation again.

## Alternatives considered

- **A Keycloak extension** that assigns the role during registration: a Java artefact to build and upgrade, and it does not cover existing accounts.
- **One Keycloak client per path**: three clients with nearly the same configuration, and the role would still have to be assigned.
- **Roles in the BirraPoint database**: two sources of truth for authorization, against Principle VII.
