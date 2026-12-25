import { Router } from '@angular/router';
import type { UrlTree } from '@angular/router';
import type { AuthGuardData } from 'keycloak-angular';
import { inject } from '@angular/core';

import { ActiveRoleService, APP_ROLES } from './active-role.service';
import type { AppRole } from './active-role.service';

const LANDING_PATHS: Record<AppRole, string> = {
  ORGANIZER: '/organizer/dashboard',
  JUDGE: '/judge/tables',
  BREWER: '/brewer/entries',
};

// The one role → workspace mapping, shared with RoleSelectComponent so the two never drift apart.
export function landingPathFor(role: AppRole): string {
  return LANDING_PATHS[role];
}

// The application roles among the realm roles of a token. Keycloak's own plumbing roles
// (`default-roles-<realm>`, `offline_access`...) are left out.
export function heldAppRoles(realmRoles: readonly string[]): AppRole[] {
  return APP_ROLES.filter((role) => realmRoles.includes(role));
}

// The workspace in use: the only role held, or the session's choice when it is one of those held.
export function effectiveRole(held: readonly AppRole[], active: AppRole | null): AppRole | null {
  if (held.length === 1) {
    return held[0];
  }
  return active && held.includes(active) ? active : null;
}

// Shared by home-redirect.guard.ts (post-login landing) and role.guard.ts (mismatch redirect). A
// caller holding several roles is ambiguous on its own — resolved via ActiveRoleService's
// session-scoped choice, prompting for one (/select-role) while there is none.
//
// Calls `inject()`, so — like `isActiveRole` below — this must only be called synchronously within
// an active injection context (a guard's synchronous prefix, a component's field
// initializer/constructor, or `TestBed.runInInjectionContext` in tests); an `await` before the
// call, or any other deferral, throws NG0203.
export function resolveRoleLandingUrlTree(authData: AuthGuardData): UrlTree | null {
  const held = heldAppRoles(authData.grantedRoles.realmRoles);
  const router = inject(Router);
  if (held.length === 0) {
    return null;
  }
  const role = effectiveRole(held, inject(ActiveRoleService).getActiveRole());
  return router.parseUrl(role ? landingPathFor(role) : '/select-role');
}

// Whether `role` is the caller's current workspace: trivially true for a single-role caller who
// holds it, but with several roles only the session's choice counts, so a caller can't bypass the
// picker by typing another workspace's URL.
//
// This is a frontend UX partition, never an authorization check: every backend endpoint keeps
// enforcing the caller's real Keycloak realm roles regardless (Principle VII). Same
// injection-context requirement as resolveRoleLandingUrlTree above.
export function isActiveRole(authData: AuthGuardData, role: AppRole): boolean {
  const held = heldAppRoles(authData.grantedRoles.realmRoles);
  return effectiveRole(held, inject(ActiveRoleService).getActiveRole()) === role;
}
