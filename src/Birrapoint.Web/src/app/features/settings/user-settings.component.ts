import { ChangeDetectionStrategy, Component, inject, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import Keycloak from 'keycloak-js';
import type { KeycloakProfile } from 'keycloak-js';

import { ActiveRoleService } from '../../core/auth/active-role.service';
import type { AppRole } from '../../core/auth/active-role.service';
import { effectiveRole, heldAppRoles, landingPathFor } from '../../core/auth/role-landing';
import { BpPageShellComponent } from '../../core/layout/bp-page-shell/bp-page-shell.component';
import { EraseDataComponent } from './erase-data.component';

const BACK_LABELS: Record<AppRole, string> = {
  ORGANIZER: 'Volver a competiciones',
  JUDGE: 'Volver a mis mesas',
  BREWER: 'Volver a mis cervezas',
};

// A settings page for the identity data the app actually has access to. Identity is
// Keycloak-only (constitution Principle VII — no custom login/user-data backend), so every field
// here comes straight from keycloak-js: loadUserProfile() for the profile attributes, and
// tokenParsed.realm_access.roles for the realm role(s). There are no custom Keycloak user
// attributes configured in this realm (infra/keycloak/birrapoint-realm.json), so this is the
// complete, honest set of "everything we have" about the user — not a generic attributes dump.
//
// Reachable from every workspace (top-level /settings, settingsGuard) — the "back" link/label adapts to the caller's effective workspace instead of
// always pointing at the organizer dashboard.
@Component({
  selector: 'app-user-settings',
  imports: [BpPageShellComponent, RouterLink, EraseDataComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <bp-page-shell [homeLink]="backLink().href">
      <div class="settings-shell">
        <!-- An anchor, not a button: this is navigation, so it gets open-in-new-tab, the link role
             and Enter-to-follow for free. The wizard's own "back to list" is a button only because
             it has to run the FR-007 unsaved-changes guard first; this screen has no form of its own. -->
        <a [routerLink]="backLink().href" class="back-to-list-link">
          <span aria-hidden="true">←</span> {{ backLink().label }}
        </a>

        <h1>Tu cuenta</h1>

        @if (loadError(); as message) {
          <p role="alert">{{ message }}</p>
        }

        @if (profile(); as user) {
          <dl class="profile-details">
            <div>
              <dt>Nombre</dt>
              <dd>{{ user.firstName || '—' }}</dd>
            </div>
            <div>
              <dt>Apellidos</dt>
              <dd>{{ user.lastName || '—' }}</dd>
            </div>
            <div>
              <dt>Correo electrónico</dt>
              <dd>
                {{ user.email || '—' }}
                @if (user.emailVerified) {
                  <span class="verified-badge">Verificado</span>
                }
              </dd>
            </div>
            <div>
              <dt>Usuario</dt>
              <dd>{{ user.username || '—' }}</dd>
            </div>
            <div>
              <dt>Rol(es)</dt>
              <dd>{{ rolesLabel() }}</dd>
            </div>
            @if (memberSinceLabel(); as since) {
              <div>
                <dt>Miembro desde</dt>
                <dd>{{ since }}</dd>
              </div>
            }
          </dl>
        }

        @if (canErase()) {
          <app-erase-data />
        }
      </div>
    </bp-page-shell>
  `,
  styles: `
    .settings-shell {
      padding: var(--spacing-8) var(--spacing-6);
      max-width: 40rem;
      margin: 0 auto;
    }

    /* Same treatment as the wizard's "Volver al listado", so the one way back out of a screen
       looks the same wherever the organizer meets it. */
    .back-to-list-link {
      display: inline-block;
      padding: var(--spacing-2) 0;
      font-size: 0.875rem;
      font-weight: 600;
      color: var(--color-bp-text-muted);
      text-decoration: underline;
      text-underline-offset: 3px;
    }

    .back-to-list-link:hover {
      color: var(--color-bp-text);
    }

    .back-to-list-link:focus-visible {
      outline: 2px solid var(--color-bp-cobre-500);
      outline-offset: 2px;
      border-radius: var(--radius-sm);
    }

    h1 {
      font-family: 'Fraunces', serif;
      font-size: 1.75rem;
      font-weight: 600;
      letter-spacing: -0.02em;
      color: var(--color-bp-text);
      margin: 0 0 var(--spacing-6);
    }

    .profile-details {
      background: var(--color-bp-surface);
      border: 1px solid var(--color-bp-border);
      border-radius: var(--radius-lg);
      padding: var(--spacing-6);
      margin: 0;
      display: grid;
      gap: var(--spacing-4);
    }

    .profile-details dt {
      font-size: 0.8125rem;
      font-weight: 600;
      color: var(--color-bp-text-muted);
    }

    .profile-details dd {
      margin: 0;
      color: var(--color-bp-text);
    }

    .verified-badge {
      display: inline-flex;
      align-items: center;
      margin-left: var(--spacing-2);
      padding: 1px 8px;
      font-size: 0.75rem;
      font-weight: 700;
      letter-spacing: 0.02em;
      border-radius: var(--radius-full);
      background: var(--color-bp-exito-50);
      color: var(--color-bp-exito-600);
    }

    [role='alert'] {
      color: var(--color-bp-danger-600);
      background: var(--color-bp-danger-50);
      border: 1px solid var(--color-bp-danger-200);
      border-radius: var(--radius-md);
      padding: var(--spacing-3) var(--spacing-4);
      margin-bottom: var(--spacing-4);
    }
  `,
})
export class UserSettingsComponent {
  private readonly keycloak = inject(Keycloak);
  private readonly activeRole = inject(ActiveRoleService);

  protected readonly profile = signal<KeycloakProfile | null>(null);
  protected readonly loadError = signal<string | null>(null);

  constructor() {
    this.keycloak
      .loadUserProfile()
      .then((profile) => this.profile.set(profile))
      .catch(() =>
        this.loadError.set(
          'No hemos podido cargar los datos de tu cuenta. Vuelve a intentarlo en unos instantes.',
        ),
      );
  }

  protected rolesLabel(): string {
    const appRoles = heldAppRoles(this.keycloak.tokenParsed?.realm_access?.roles ?? []);
    return appRoles.length > 0 ? appRoles.join(', ') : '—';
  }

  /** Only a judge or a brewer has data to erase here (FR-346). */
  protected canErase(): boolean {
    const held = heldAppRoles(this.keycloak.tokenParsed?.realm_access?.roles ?? []);
    return held.includes('JUDGE') || held.includes('BREWER');
  }

  protected memberSinceLabel(): string | null {
    const timestamp = this.profile()?.createdTimestamp;
    return timestamp ? new Date(timestamp).toLocaleDateString() : null;
  }

  // Back to the workspace in use. With several roles and no choice yet (a direct link to
  // /settings), back to the role picker instead of guessing.
  protected backLink(): { href: string; label: string } {
    const held = heldAppRoles(this.keycloak.tokenParsed?.realm_access?.roles ?? []);
    const role = effectiveRole(held, this.activeRole.getActiveRole());

    if (role) {
      return { href: landingPathFor(role), label: BACK_LABELS[role] };
    }
    return held.length > 1
      ? { href: '/select-role', label: 'Elegir rol' }
      : { href: '/', label: 'Volver al inicio' };
  }
}
