import { ChangeDetectionStrategy, Component, inject } from '@angular/core';
import { Router } from '@angular/router';
import Keycloak from 'keycloak-js';

import type { AppRole } from '../../../core/auth/active-role.service';
import { ActiveRoleService } from '../../../core/auth/active-role.service';
import { heldAppRoles, landingPathFor } from '../../../core/auth/role-landing';
import { BpButtonComponent } from '../../../shared/components/bp-button/bp-button.component';

// Shown once per session to an account holding several application roles (resolveRoleLandingUrlTree
// redirects here while ActiveRoleService has no choice) — lets them pick which workspace to enter,
// among the ones they hold. Purely a frontend UX partition: the choice is session-scoped and never
// affects backend authorization, which enforces the real Keycloak roles on every endpoint
// (Principle VII).
@Component({
  selector: 'app-role-select',
  imports: [BpButtonComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="role-select">
      <h1>¿Cómo quieres entrar?</h1>
      <p class="role-select__lead">
        Tu cuenta tiene varios accesos. Puedes cambiar de vista más adelante.
      </p>

      <div class="role-select__options">
        @for (role of roles; track role; let first = $first) {
          <bp-button
            type="button"
            [label]="labels[role]"
            [variant]="first ? 'primary' : 'secondary'"
            (clicked)="chooseRole(role)"
          ></bp-button>
        }
      </div>
    </div>
  `,
  styles: `
    .role-select {
      min-height: 100vh;
      display: grid;
      place-items: center;
      text-align: center;
      padding: var(--spacing-12);
      background: var(--color-bp-hueso-50);
    }

    .role-select__lead {
      color: var(--color-bp-text-muted);
      max-width: 40ch;
      margin: 0 0 var(--spacing-6);
    }

    .role-select__options {
      display: flex;
      gap: var(--spacing-4);
      justify-content: center;
      flex-wrap: wrap;
    }
  `,
})
export class RoleSelectComponent {
  private readonly activeRole = inject(ActiveRoleService);
  private readonly router = inject(Router);

  protected readonly labels: Record<AppRole, string> = {
    ORGANIZER: 'Organizador',
    JUDGE: 'Juez',
    BREWER: 'Cervecero',
  };
  protected readonly roles = heldAppRoles(inject(Keycloak).tokenParsed?.realm_access?.roles ?? []);

  protected chooseRole(role: AppRole): void {
    this.activeRole.setActiveRole(role);
    void this.router.navigateByUrl(landingPathFor(role));
  }
}
