import {
  afterNextRender,
  ChangeDetectionStrategy,
  Component,
  computed,
  DestroyRef,
  ElementRef,
  inject,
  Injector,
  signal,
} from '@angular/core';
import type { OnInit } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';

import { ApiError } from '../../core/api/api-error';
import { PaymentAccountApiService } from '../../core/api/payment-account-api.service';
import type { PaymentAccountStatus } from '../../core/api/payment-account-api.service';
import { BpPageShellComponent } from '../../core/layout/bp-page-shell/bp-page-shell.component';
import { ExternalNavigation } from '../../core/navigation/external-navigation.service';
import { afterLiveRegionRendered } from '../../shared/a11y/after-live-region-rendered';
import { BpButtonComponent } from '../../shared/components/bp-button/bp-button.component';

interface AccountView {
  name: string;
  explanation: string;
  // What the button that goes to Stripe says; none when nothing is left to do there.
  action?: string;
  canRefresh?: boolean;
}

function viewOf(status: PaymentAccountStatus): AccountView {
  if (!status.connected) {
    return {
      name: 'Sin conectar',
      explanation: 'Conecta una cuenta de Stripe para poder cobrar las inscripciones.',
      action: 'Conectar con Stripe',
    };
  }
  if (status.chargesEnabled) {
    return {
      name: 'Lista para cobrar',
      explanation:
        'Ya puedes cobrar. Los cobros, las devoluciones y las disputas se gestionan en tu panel de Stripe.',
    };
  }
  if (!status.detailsSubmitted) {
    return {
      name: 'Incompleta',
      explanation: 'Faltan datos por completar en Stripe. Puedes seguir donde lo dejaste.',
      action: 'Continuar en Stripe',
    };
  }
  // Also an account that Stripe disabled later: both look the same from here.
  return {
    name: 'En revisión',
    explanation:
      'Ahora no puedes cobrar. Stripe está revisando tus datos o necesita más información.',
    action: 'Continuar en Stripe',
    canRefresh: true,
  };
}

function connectErrorMessage(error: unknown): { message: string; canRetry: boolean } {
  if (error instanceof ApiError) {
    if (error.urn === 'urn:birrapoint:payments-unavailable' && !error.extensions['retryable']) {
      return {
        message: 'Los pagos no están disponibles en este momento. Contacta con BirraPoint.',
        canRetry: false,
      };
    }
    if (error.urn === 'urn:birrapoint:email-not-verified') {
      return {
        message: 'Verifica tu dirección de correo, vuelve a entrar e inténtalo de nuevo.',
        canRetry: true,
      };
    }
    if (error.status === 429) {
      return {
        message: 'Has hecho demasiados intentos. Espera un minuto y vuelve a probar.',
        canRetry: true,
      };
    }
  }
  return {
    message: 'No se ha podido conectar con Stripe. Inténtalo de nuevo.',
    canRetry: true,
  };
}

// "Cobros": the organizer's own Stripe account (US65, US66). Stripe comes back here with
// `?stripe=return` or, when its link is no longer valid, `?stripe=expired`.
@Component({
  selector: 'app-organizer-payments',
  imports: [RouterLink, BpPageShellComponent, BpButtonComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  // Coming back with the browser's button can restore the page as it was left, with the button busy.
  host: { lang: 'es', '(window:pageshow)': 'connecting.set(false)' },
  template: `
    <bp-page-shell>
      <div class="content">
        <a routerLink="/organizer/dashboard" class="text-link">Volver a los concursos</a>
        <h1 tabindex="-1">Cobros</h1>

        <!-- Always in the DOM and empty at first: a live region only announces later changes. -->
        <p class="announcement" role="status">{{ announcement() }}</p>
        <div role="alert">
          @if (expired()) {
            <p class="error">
              El enlace de Stripe ha caducado. Si te falta algo por completar, continúa con otro.
            </p>
          }
          @if (problem(); as message) {
            <p class="error">{{ message }}</p>
          }
        </div>

        @if (loadFailed()) {
          <bp-button label="Reintentar" (clicked)="retry()" />
        }
        @if (view(); as account) {
          <section class="card" aria-labelledby="account-heading">
            <h2 id="account-heading">Tu cuenta de Stripe</h2>
            <p class="state">
              Estado: <strong>{{ account.name }}</strong>
            </p>
            <p>{{ account.explanation }}</p>
            @if (!status()?.connected) {
              <p>
                Solo se admiten cuentas de España, y el país no se puede cambiar después. Los datos
                fiscales y bancarios se los das a Stripe; BirraPoint no los ve ni los guarda. Las
                comisiones de Stripe corren de tu cuenta.
              </p>
            }
            <div class="actions">
              @if (account.action && canConnect()) {
                <bp-button
                  [label]="account.action"
                  [loading]="connecting()"
                  [disabled]="connecting()"
                  (clicked)="connect()"
                />
              }
              @if (account.canRefresh) {
                <bp-button
                  label="Actualizar estado"
                  variant="secondary"
                  [loading]="refreshing()"
                  [disabled]="refreshing()"
                  (clicked)="refresh()"
                />
              }
            </div>
          </section>
        }
      </div>
    </bp-page-shell>
  `,
  styles: `
    .content {
      width: 100%;
      max-width: 48rem;
      margin: 0 auto;
    }

    h1,
    h2 {
      font-family: 'Fraunces', serif;
      font-weight: 600;
      color: var(--color-bp-text);
    }

    h1 {
      font-size: 1.75rem;
      margin: 0 0 var(--spacing-4);
    }

    h2 {
      font-size: 1.25rem;
      margin: 0 0 var(--spacing-3);
    }

    h1:focus-visible,
    a:focus-visible {
      outline: 2px solid var(--color-bp-cobre-700);
      outline-offset: 2px;
    }

    .text-link {
      display: inline-flex;
      align-items: center;
      min-height: 44px;
      font-weight: 600;
      color: var(--color-bp-cobre-700);
    }

    .card {
      background: var(--color-bp-surface);
      border: 1px solid var(--color-bp-border);
      border-radius: var(--radius-lg);
      padding: var(--spacing-6);
    }

    .card p {
      margin: 0 0 var(--spacing-3);
    }

    .actions {
      display: flex;
      flex-wrap: wrap;
      gap: var(--spacing-4);
    }

    .announcement:not(:empty) {
      margin: 0 0 var(--spacing-3);
    }

    .error {
      color: var(--color-bp-danger-600);
      background: var(--color-bp-danger-50);
      border-radius: var(--radius-md);
      padding: var(--spacing-3) var(--spacing-4);
      margin: 0 0 var(--spacing-3);
    }
  `,
})
export class OrganizerPaymentsComponent implements OnInit {
  private readonly api = inject(PaymentAccountApiService);
  private readonly external = inject(ExternalNavigation);
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  private readonly destroyRef = inject(DestroyRef);
  private readonly injector = inject(Injector);
  private readonly host: HTMLElement = inject(ElementRef).nativeElement;

  protected readonly status = signal<PaymentAccountStatus | null>(null);
  protected readonly view = computed(() => {
    const status = this.status();
    return status ? viewOf(status) : null;
  });
  protected readonly loadFailed = signal(false);
  protected readonly expired = signal(false);
  protected readonly problem = signal<string | null>(null);
  protected readonly canConnect = signal(true);
  protected readonly connecting = signal(false);
  protected readonly refreshing = signal(false);

  private readonly news = signal('');
  private readonly rendered = signal(false);
  protected readonly announcement = computed(() => {
    if (!this.rendered()) {
      return '';
    }
    return this.status() || this.loadFailed() ? this.news() : 'Cargando el estado de tu cuenta…';
  });

  constructor() {
    afterLiveRegionRendered(() => this.rendered.set(true));
  }

  ngOnInit(): void {
    const outcome = this.route.snapshot.queryParamMap.get('stripe');
    if (outcome) {
      // A reload or a shared address must not repeat the return.
      void this.router.navigate([], {
        relativeTo: this.route,
        queryParams: {},
        replaceUrl: true,
      });
    }
    // Stripe also uses the expired address for a link that was already visited, so the organizer may have finished.
    this.expired.set(outcome === 'expired');
    if (outcome === 'return' || outcome === 'expired') {
      this.refresh();
      return;
    }
    this.load();
  }

  protected retry(): void {
    this.loadFailed.set(false);
    this.problem.set(null);
    // The button goes away, so the focus needs a new place.
    this.focusHeading();
    this.load();
  }

  protected connect(): void {
    if (this.connecting()) {
      return;
    }
    this.connecting.set(true);
    this.expired.set(false);
    this.problem.set(null);
    this.api
      .connect()
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        // Stays busy while the browser leaves.
        next: ({ url }) => this.external.go(url),
        error: (error: unknown) => {
          const { message, canRetry } = connectErrorMessage(error);
          this.connecting.set(false);
          this.problem.set(message);
          this.canConnect.set(canRetry);
          if (!canRetry) {
            this.focusHeading();
          }
        },
      });
  }

  // Asks Stripe; when that fails, what is stored is still worth showing.
  protected refresh(): void {
    if (this.refreshing()) {
      return;
    }
    const byRequest = this.status() !== null;
    this.refreshing.set(true);
    this.problem.set(null);
    this.news.set('');
    this.api
      .refresh()
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (status) => {
          this.refreshing.set(false);
          this.status.set(status);
          if (status.connected && !status.refreshed) {
            this.problem.set(
              'No se ha podido consultar tu cuenta en Stripe. Este es el último estado conocido.',
            );
          } else {
            this.news.set(`Estado de tu cuenta: ${viewOf(status).name}.`);
          }
          if (byRequest && !viewOf(status).canRefresh) {
            this.focusHeading();
          }
        },
        error: () => {
          this.refreshing.set(false);
          if (byRequest) {
            this.problem.set('No se ha podido actualizar el estado. Inténtalo de nuevo.');
          } else {
            this.load();
          }
        },
      });
  }

  private load(): void {
    this.api
      .get()
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (status) => this.status.set(status),
        error: () => {
          this.loadFailed.set(true);
          this.problem.set(
            'No se ha podido cargar el estado de tu cuenta. Comprueba tu conexión e inténtalo de nuevo.',
          );
        },
      });
  }

  private focusHeading(): void {
    afterNextRender(() => this.host.querySelector<HTMLElement>('h1')?.focus(), {
      injector: this.injector,
    });
  }
}
