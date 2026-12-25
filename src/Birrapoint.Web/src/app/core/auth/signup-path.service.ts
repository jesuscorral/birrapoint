import { Injectable, inject } from '@angular/core';
import Keycloak from 'keycloak-js';
import { firstValueFrom } from 'rxjs';

import { ApiClient } from '../api/api-client.service';
import { ActiveRoleService } from './active-role.service';
import type { AppRole } from './active-role.service';
import { landingPathFor } from './role-landing';

// The sign-up paths (FR-196, ADR-0049): which button the person came from, and for a judge or a
// brewer, which competition.
export type SignUpPath =
  { intent: 'organizer'; competition: null } | { intent: 'judge' | 'brewer'; competition: string };

export type SignUpIntent = SignUpPath['intent'];

export const ROLE_BY_INTENT: Record<SignUpIntent, AppRole> = {
  organizer: 'ORGANIZER',
  judge: 'JUDGE',
  brewer: 'BREWER',
};

const STORAGE_KEY = 'birrapoint.signUpPath';

// The shape the API gives a public slug. Anything else could steer the destination elsewhere.
const SLUG = /^[a-z0-9]+(-[a-z0-9]+)*$/;

export function parseSignUpPath(
  intent: string | null,
  competition: string | null,
): SignUpPath | null {
  if (intent === 'organizer') {
    return { intent, competition: null };
  }
  if ((intent === 'judge' || intent === 'brewer') && competition && SLUG.test(competition)) {
    return { intent, competition };
  }
  return null;
}

export function returnUrlFor(path: SignUpPath): string {
  const query = new URLSearchParams({ intent: path.intent });
  if (path.competition) {
    query.set('competition', path.competition);
  }
  return `/auth/return?${query}`;
}

function destinationFor(path: SignUpPath): string {
  if (path.intent === 'organizer') {
    return landingPathFor('ORGANIZER');
  }
  const page = path.intent === 'judge' ? 'juez' : 'cervezas';
  return `/concursos/${path.competition}/${page}`;
}

@Injectable({ providedIn: 'root' })
export class SignUpPathService {
  private readonly keycloak = inject(Keycloak);
  private readonly apiClient = inject(ApiClient);
  private readonly activeRole = inject(ActiveRoleService);

  // Records that this tab started the path (FR-199) and leaves for Keycloak: the organizer to
  // create an account, a judge or a brewer to the sign-in screen (FR-198).
  start(path: SignUpPath): void {
    this.withStorage((storage) => storage.setItem(STORAGE_KEY, returnUrlFor(path)));
    if (path.intent === 'organizer') {
      void this.keycloak.register({ redirectUri: this.redirectUri(path) });
    } else {
      this.signIn(path);
    }
  }

  // Signs in and comes back to the same path, without recording it: a tab that only followed a link
  // still has to confirm.
  signIn(path: SignUpPath): void {
    void this.keycloak.login({ redirectUri: this.redirectUri(path) });
  }

  isStarted(path: SignUpPath): boolean {
    const stored = this.withStorage((storage) => storage.getItem(STORAGE_KEY));
    return stored === returnUrlFor(path);
  }

  // Grants the role of the path to the signed-in account and makes it effective at once (FR-200).
  // Resolves to the destination (FR-202); rejects when the grant or the refresh fails (FR-201), and
  // then the recorded path stays, so a retry or a reload does not ask again.
  async grant(path: SignUpPath): Promise<string> {
    const role = ROLE_BY_INTENT[path.intent];
    await firstValueFrom(this.apiClient.post<void>('/me/roles', { role }));
    await this.keycloak.updateToken(-1);
    if (!this.keycloak.tokenParsed?.realm_access?.roles.includes(role)) {
      throw new Error('The refreshed token does not carry the granted role.');
    }
    this.activeRole.setActiveRole(role);
    this.withStorage((storage) => storage.removeItem(STORAGE_KEY));
    return destinationFor(path);
  }

  private redirectUri(path: SignUpPath): string {
    return window.location.origin + returnUrlFor(path);
  }

  // Storage may be unavailable (private browsing, a blocked store): the path is then unknown on
  // return and the person confirms it.
  private withStorage<T>(action: (storage: Storage) => T): T | null {
    try {
      return action(sessionStorage);
    } catch {
      return null;
    }
  }
}
