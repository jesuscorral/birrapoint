import { ChangeDetectionStrategy, Component, inject, signal } from '@angular/core';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import Keycloak from 'keycloak-js';

import { parseSignUpPath, SignUpPathService } from '../../../core/auth/signup-path.service';
import type { SignUpIntent } from '../../../core/auth/signup-path.service';
import { BpPublicPageComponent } from '../../../shared/components/bp-public-page/bp-public-page.component';
import { PUBLIC_PAGE_STYLES } from '../../../shared/components/bp-public-page/bp-public-page.styles';

type State = 'working' | 'confirm' | 'error' | 'invalid' | 'signedOut';

const ROLE_NAME: Record<SignUpIntent, string> = {
  organizer: 'organizador',
  judge: 'juez',
  brewer: 'cervecero',
};

// Where every sign-up path comes back to (ADR-0049). Opening the address alone never grants a role
// (FR-199): without a path started in this tab the person confirms it.
@Component({
  selector: 'app-auth-return',
  imports: [RouterLink, BpPublicPageComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { lang: 'es' },
  template: `
    <bp-public-page>
      <!-- Always in the DOM: a live region only announces changes made after it exists. -->
      <p class="muted" role="status">{{ state() === 'working' ? 'Activando tu acceso…' : '' }}</p>

      @switch (state()) {
        @case ('working') {
          <h1>Un momento</h1>
        }
        @case ('confirm') {
          <h1>Confirma tu acceso</h1>
          <p class="text">Vamos a añadir a tu cuenta el acceso como {{ roleName }}.</p>
          <button type="button" class="action" (click)="grant()">Confirmar</button>
        }
        @case ('error') {
          <h1>No se ha completado</h1>
          <p class="error" role="alert">
            No hemos podido activar tu acceso como {{ roleName }}. Comprueba tu conexión e inténtalo
            de nuevo.
          </p>
          <button type="button" class="retry" (click)="grant()">Reintentar</button>
        }
        @case ('signedOut') {
          <h1>Inicia sesión</h1>
          <p class="text" role="status">
            Para continuar como {{ roleName }} tienes que iniciar sesión.
          </p>
          <button type="button" class="action" (click)="signIn()">Iniciar sesión</button>
        }
        @case ('invalid') {
          <h1>Este enlace no es válido</h1>
          <p class="text" role="alert">No se ha cambiado nada en tu cuenta.</p>
        }
      }

      @if (state() !== 'working') {
        <p><a routerLink="/concursos" class="text-link">Ver concursos publicados</a></p>
      }
    </bp-public-page>
  `,
  styles: [
    PUBLIC_PAGE_STYLES,
    `
      .text {
        margin: 0 0 var(--spacing-4);
      }
    `,
  ],
})
export class AuthReturnComponent {
  private readonly signUp = inject(SignUpPathService);
  private readonly keycloak = inject(Keycloak);
  private readonly router = inject(Router);

  private readonly path = (() => {
    const query = inject(ActivatedRoute).snapshot.queryParamMap;
    return parseSignUpPath(query.get('intent'), query.get('competition'));
  })();

  protected readonly roleName = this.path ? ROLE_NAME[this.path.intent] : '';
  protected readonly state = signal<State>('working');

  constructor() {
    if (!this.path) {
      this.state.set('invalid');
    } else if (!this.keycloak.authenticated) {
      this.state.set('signedOut');
    } else if (this.signUp.isStarted(this.path)) {
      void this.grant();
    } else {
      this.state.set('confirm');
    }
  }

  protected async grant(): Promise<void> {
    if (!this.path) {
      return;
    }
    // A failed refresh may have ended the session.
    if (!this.keycloak.authenticated) {
      this.state.set('signedOut');
      return;
    }
    this.state.set('working');
    try {
      const destination = await this.signUp.grant(this.path);
      await this.router.navigateByUrl(destination, { replaceUrl: true });
    } catch {
      this.state.set('error');
    }
  }

  protected signIn(): void {
    if (this.path) {
      this.signUp.signIn(this.path);
    }
  }
}
