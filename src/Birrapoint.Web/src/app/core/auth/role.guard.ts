import { inject } from '@angular/core';
import { Router } from '@angular/router';
import type {
  ActivatedRouteSnapshot,
  CanActivateFn,
  RouterStateSnapshot,
  UrlTree,
} from '@angular/router';
import type { AuthGuardData } from 'keycloak-angular';
import { createAuthGuard } from 'keycloak-angular';

import type { AppRole } from './active-role.service';
import { heldAppRoles, isActiveRole, resolveRoleLandingUrlTree } from './role-landing';

// `onLoad: 'check-sso'` (keycloak.providers.ts) doesn't force authentication, so an anonymous
// caller hitting a workspace URL directly falls through to root (WelcomeComponent, the public
// landing) via the same resolveRoleLandingUrlTree(authData) || parseUrl('/') fallback used for an
// authenticated mismatch (a JUDGE hitting /organizer/** lands on /judge/tables); only a caller
// without any application role reaches root. isActiveRole (not a plain realm-role check) so a
// caller with several roles can't bypass their choice by navigating straight to another workspace.
export async function isOrganizerAllowed(
  _route: ActivatedRouteSnapshot,
  _state: RouterStateSnapshot,
  authData: AuthGuardData,
): Promise<boolean | UrlTree> {
  return (
    isActiveRole(authData, 'ORGANIZER') ||
    resolveRoleLandingUrlTree(authData) ||
    inject(Router).parseUrl('/')
  );
}

export async function isJudgeAllowed(
  _route: ActivatedRouteSnapshot,
  _state: RouterStateSnapshot,
  authData: AuthGuardData,
): Promise<boolean | UrlTree> {
  return (
    isActiveRole(authData, 'JUDGE') ||
    resolveRoleLandingUrlTree(authData) ||
    inject(Router).parseUrl('/')
  );
}

export async function isBrewerAllowed(
  _route: ActivatedRouteSnapshot,
  _state: RouterStateSnapshot,
  authData: AuthGuardData,
): Promise<boolean | UrlTree> {
  return (
    isActiveRole(authData, 'BREWER') ||
    resolveRoleLandingUrlTree(authData) ||
    inject(Router).parseUrl('/')
  );
}

// /select-role only makes sense for a caller who holds several roles — anyone else (a shared link,
// browser Back after logout, a single-role caller typing the URL) goes to their own landing. No
// redirect loop: resolveRoleLandingUrlTree only returns /select-role for several roles, which this
// guard already answers with `true`.
export async function isRoleSelectAllowed(
  _route: ActivatedRouteSnapshot,
  _state: RouterStateSnapshot,
  authData: AuthGuardData,
): Promise<boolean | UrlTree> {
  if (heldAppRoles(authData.grantedRoles.realmRoles).length > 1) {
    return true;
  }
  return resolveRoleLandingUrlTree(authData) ?? inject(Router).parseUrl('/');
}

// /settings is role-agnostic identity info (Keycloak profile + realm roles), open to any role.
export async function isSettingsAllowed(
  _route: ActivatedRouteSnapshot,
  _state: RouterStateSnapshot,
  authData: AuthGuardData,
): Promise<boolean | UrlTree> {
  return heldAppRoles(authData.grantedRoles.realmRoles).length > 0 || inject(Router).parseUrl('/');
}

// The registration pages of a competition (FR-202) are not a workspace: holding the role is enough,
// whichever one is active. Without it the person is sent to the competition's public page.
export function isRegistrationAllowed(role: AppRole) {
  return async (
    route: ActivatedRouteSnapshot,
    _state: RouterStateSnapshot,
    authData: AuthGuardData,
  ): Promise<boolean | UrlTree> =>
    authData.grantedRoles.realmRoles.includes(role) ||
    inject(Router).createUrlTree(['/concursos', route.paramMap.get('slug')]);
}

export const organizerGuard: CanActivateFn = createAuthGuard(isOrganizerAllowed);
export const judgeGuard: CanActivateFn = createAuthGuard(isJudgeAllowed);
export const brewerGuard: CanActivateFn = createAuthGuard(isBrewerAllowed);
export const judgeRegistrationGuard: CanActivateFn = createAuthGuard(
  isRegistrationAllowed('JUDGE'),
);
export const brewerRegistrationGuard: CanActivateFn = createAuthGuard(
  isRegistrationAllowed('BREWER'),
);
export const roleSelectGuard: CanActivateFn = createAuthGuard(isRoleSelectAllowed);
export const settingsGuard: CanActivateFn = createAuthGuard(isSettingsAllowed);
