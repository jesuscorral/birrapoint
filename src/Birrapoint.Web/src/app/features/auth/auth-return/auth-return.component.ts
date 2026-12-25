import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import Keycloak from 'keycloak-js';

import { parseSignUpPath, SignUpPathService } from '../../../core/auth/signup-path.service';
import type { SignUpIntent } from '../../../core/auth/signup-path.service';
import { afterLiveRegionRendered } from '../../../shared/a11y/after-live-region-rendered';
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
      <h1>{{ heading[state()] }}</h1>

      <!-- Always in the DOM and empty at first: a live region only announces later changes. -->
      <p class="text" role="status">{{ announcement() }}</p>

      @switch (state()) {
        @case ('confirm') {
          <button type="button" class="action" (click)="grant()">Confirmar</button>
        }
        @case ('error') {
          <p class="error" role="alert">
            No hemos podido activar tu acceso como {{ roleName }}. Comprueba tu conexión e inténtalo
            de nuevo.
          </p>
          <button type="button" class="retry" (click)="grant()">Reintentar</button>
        }
        @case ('signedOut') {
          <button type="button" class="action" (click)="signIn()">Iniciar sesión</button>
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

      .text:empty {
        margin: 0;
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
  protected readonly heading: Record<State, string> = {
    working: 'Un momento',
    confirm: 'Confirma tu acceso',
    error: 'No se ha completado',
    invalid: 'Este enlace no es válido',
    signedOut: 'Inicia sesión',
  };

  private readonly rendered = signal(false);

  // What the permanent live region says. The failure has its own alert.
  protected readonly announcement = computed(() => {
    if (!this.rendered()) {
      return '';
    }
    switch (this.state()) {
      case 'working':
        return 'Activando tu acceso…';
      case 'confirm':
        return `Vamos a añadir a tu cuenta el acceso como ${this.roleName}.`;
      case 'signedOut':
        return `Para continuar como ${this.roleName} tienes que iniciar sesión.`;
      case 'invalid':
        return 'No se ha cambiado nada en tu cuenta.';
      default:
        return '';
    }
  });

  constructor() {
    if (!this.path) {
      this.state.set('invalid');
    } else if (!this.keycloak.authenticated) {
      this.state.set('signedOut');
    } else if (!this.signUp.isStarted(this.path)) {
      this.state.set('confirm');
    }
    // Still 'working' means this tab started the path: grant without asking (FR-199).
    afterLiveRegionRendered(() => {
      this.rendered.set(true);
      if (this.state() === 'working') {
        this.grant();
      }
    });
  }

  protected grant(): void {
    if (!this.path) {
      return;
    }
    // A failed refresh may have ended the session.
    if (!this.keycloak.authenticated) {
      this.state.set('signedOut');
      return;
    }
    this.state.set('working');
    this.signUp
      .grant(this.path)
      .then((destination) => this.router.navigateByUrl(destination, { replaceUrl: true }))
      .catch(() => this.state.set('error'));
  }

  protected signIn(): void {
    if (this.path) {
      this.signUp.signIn(this.path);
    }
  }
}
