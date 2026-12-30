import type { EnvironmentProviders } from '@angular/core';
import {
  AutoRefreshTokenService,
  provideKeycloak,
  UserActivityService,
  withAutoRefreshToken,
} from 'keycloak-angular';
import type { KeycloakConfig, KeycloakInitOptions } from 'keycloak-js';

import type { AppConfig } from '../config/app-config.model';

export function buildKeycloakConfig(config: AppConfig): KeycloakConfig {
  return config.keycloak;
}

// `check-sso` silently checks if there's an active session but doesn't force login.
// The public /welcome landing (Angular) is guarded by role-based redirects at the route level,
// so authenticated users land on their dashboard automatically (homeRedirectGuard).
// `pkceMethod: 'S256'` is required client-side even though the realm client already
// mandates it (infra/keycloak/birrapoint-realm.json), per R-11.
// See ADR-0012 (Docs/adrs/0012-public-welcome-landing-with-check-sso.md) and spec.md FR-001
// (Session 2026-08-02) for why this is `check-sso` and not `login-required`.
export const keycloakInitOptions: KeycloakInitOptions = {
  onLoad: 'check-sso',
  pkceMethod: 'S256',
};

// The public pages (the listing, a competition and the end of an erasure) must open for anyone at once (FR-193): without a
// silent-check session, check-sso sends the whole page to Keycloak and back, and the login iframe
// and the third-party cookie probe wait for Keycloak before the app starts. Nothing there needs an
// identity, so none of it runs. keycloak.login()/register() still work after this init. The
// registration pages under a competition do need the session, so they keep check-sso.
export function buildKeycloakInitOptions(pathname: string): KeycloakInitOptions {
  return /^\/(concursos(\/[^/]*)?|cuenta-borrada)\/?$/.test(pathname)
    ? { pkceMethod: 'S256', checkLoginIframe: false }
    : keycloakInitOptions;
}

export function provideAppKeycloak(config: AppConfig): EnvironmentProviders {
  return provideKeycloak({
    config: buildKeycloakConfig(config),
    initOptions: buildKeycloakInitOptions(window.location.pathname),
    // Silent token refresh (R-11) driven by user activity, logs out on prolonged inactivity.
    features: [withAutoRefreshToken()],
    // keycloak-angular 20.1.0 doesn't mark these `providedIn: 'root'`, so withAutoRefreshToken's
    // `inject(AutoRefreshTokenService)` fails without them registered explicitly here.
    providers: [AutoRefreshTokenService, UserActivityService],
  });
}
