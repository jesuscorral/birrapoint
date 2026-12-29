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
import { ActivatedRoute, RouterLink } from '@angular/router';

import { ApiError } from '../../core/api/api-error';
import { EntryPaymentsApiService } from '../../core/api/entry-payments-api.service';
import type { EntryPayment } from '../../core/api/entry-payments-api.service';
import { BpPageShellComponent } from '../../core/layout/bp-page-shell/bp-page-shell.component';
import { ExternalNavigation } from '../../core/navigation/external-navigation.service';
import { afterLiveRegionRendered } from '../../shared/a11y/after-live-region-rendered';
import { formatCents } from '../../shared/competitions/price';
import { formatInstant } from '../../shared/competitions/public-competition-format';
import { BpButtonComponent } from '../../shared/components/bp-button/bp-button.component';
import { BpConfirmDialogComponent } from '../../shared/components/bp-confirm-dialog/bp-confirm-dialog.component';
import { beerTitle } from './brewer-format';
import { BREWER_PAGE_STYLES } from './brewer.styles';
import {
  continueErrorMessage,
  withdrawPaymentErrorMessage,
  withdrawPaymentQuestion,
} from './payment-messages';

const CHECK_EVERY_MS = 3000;
// Two minutes: a late confirmation must not keep a forgotten page asking for ever.
const MAX_CHECKS = 40;

// One payment of the brewer, where Stripe comes back to (US70, US71). The `checkout` marker in the
// address only chooses the first words: the state always comes from the API (FR-304).
@Component({
  selector: 'app-brewer-payment',
  imports: [RouterLink, BpPageShellComponent, BpButtonComponent, BpConfirmDialogComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  // Coming back with the browser's button can restore the page as it was left, with the button busy.
  host: { lang: 'es', '(window:pageshow)': 'opening.set(false)' },
  template: `
    <bp-page-shell homeLink="/brewer/entries">
      <div class="content">
        <a routerLink="/brewer/entries" class="text-link">Volver a Mis cervezas</a>
        <h1 tabindex="-1">Pago de la inscripción</h1>

        <!-- Always in the DOM and empty at first: a live region only announces later changes. -->
        <p class="announcement" role="status">{{ status() }}</p>
        <div role="alert">
          @if (problem(); as message) {
            <p class="error">{{ message }}</p>
          }
        </div>

        @if (phase() === 'failed') {
          <bp-button label="Reintentar" (clicked)="retry()" />
        }
        @if (payment(); as item) {
          <section class="card" aria-labelledby="payment-competition">
            <h2 id="payment-competition">{{ item.competitionName }}</h2>
            <ul>
              @for (beer of item.beers; track beer.id) {
                <li>{{ beerTitle(beer) }}</li>
              }
            </ul>
            <p>
              {{ item.beers.length }} × {{ cents(item.pricePerBeerCents) }} =
              <strong>{{ cents(item.totalCents) }}</strong>
            </p>
            @if (item.canContinue) {
              <p>Tus plazas se guardan hasta el {{ instant(item.payUntil) }}.</p>
            }
            @if (item.status === 'Pending') {
              <div class="actions">
                @if (item.canContinue) {
                  <bp-button
                    label="Continuar al pago"
                    [loading]="opening()"
                    [disabled]="busy()"
                    (clicked)="continue()"
                  />
                }
                <bp-button
                  label="Retirar las cervezas"
                  variant="secondary"
                  [loading]="withdrawing()"
                  [disabled]="busy()"
                  (clicked)="confirming.set(true)"
                />
              </div>
              @if (stoppedChecking()) {
                <p>Todavía no hay novedades de este pago.</p>
                <bp-button label="Comprobar ahora" variant="secondary" (clicked)="checkNow()" />
              }
            } @else if (item.status === 'Expired' || item.status === 'Cancelled') {
              <a class="text-link" [routerLink]="['/concursos', item.competitionSlug, 'cervezas']"
                >Volver a inscribir cervezas</a
              >
            }
          </section>
        }
      </div>
    </bp-page-shell>

    @if (confirming() && payment(); as item) {
      <bp-confirm-dialog
        heading="Retirar las cervezas"
        [message]="question(item)"
        confirmLabel="Retirar cervezas"
        (confirmed)="withdraw()"
        (cancelled)="confirming.set(false)"
      />
    }
  `,
  styles: [
    BREWER_PAGE_STYLES,
    `
      .card h2 {
        margin-top: 0;
      }

      .card ul {
        margin: 0 0 var(--spacing-3);
        padding-left: var(--spacing-5);
        list-style: disc;
      }

      .actions {
        margin: var(--spacing-4) 0;
      }
    `,
  ],
})
export class BrewerPaymentComponent implements OnInit {
  private readonly api = inject(EntryPaymentsApiService);
  private readonly external = inject(ExternalNavigation);
  private readonly destroyRef = inject(DestroyRef);
  private readonly injector = inject(Injector);
  private readonly host: HTMLElement = inject(ElementRef).nativeElement;
  private readonly route = inject(ActivatedRoute).snapshot;
  private readonly id = this.route.paramMap.get('id') ?? '';
  private readonly backFromPaying = this.route.queryParamMap.get('checkout') === 'success';

  protected readonly beerTitle = beerTitle;
  protected readonly cents = formatCents;
  protected readonly instant = formatInstant;

  protected readonly phase = signal<'loading' | 'notFound' | 'failed' | 'ready'>('loading');
  protected readonly payment = signal<EntryPayment | null>(null);
  protected readonly problem = signal<string | null>(null);
  protected readonly opening = signal(false);
  protected readonly withdrawing = signal(false);
  protected readonly busy = computed(() => this.opening() || this.withdrawing());
  protected readonly confirming = signal(false);
  protected readonly stoppedChecking = signal(false);

  private readonly rendered = signal(false);
  private timer: ReturnType<typeof setTimeout> | undefined;
  private checks = 0;

  protected readonly status = computed(() => {
    if (!this.rendered()) {
      return '';
    }
    switch (this.phase()) {
      case 'loading':
        return 'Cargando el pago…';
      case 'notFound':
        return 'Este pago no existe.';
      case 'failed':
        return '';
      default:
        return this.describe(this.payment()!);
    }
  });

  constructor() {
    afterLiveRegionRendered(() => this.rendered.set(true));
    this.destroyRef.onDestroy(() => clearTimeout(this.timer));
  }

  ngOnInit(): void {
    this.load();
  }

  // The button goes away with the error, so the focus needs a new place.
  protected retry(): void {
    this.problem.set(null);
    this.phase.set('loading');
    this.load();
    this.focusTitle();
  }

  protected checkNow(): void {
    this.stoppedChecking.set(false);
    this.checks = 0;
    this.focusTitle();
    this.load();
  }

  protected question(item: EntryPayment): string {
    return withdrawPaymentQuestion(item.beers, item.competitionName);
  }

  protected continue(): void {
    if (this.busy()) {
      return;
    }
    this.problem.set(null);
    this.opening.set(true);
    this.api
      .openCheckout(this.id)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        // Stays busy while the browser leaves.
        next: ({ checkoutUrl }) => this.external.go(checkoutUrl),
        error: (error: unknown) => {
          this.opening.set(false);
          this.problem.set(continueErrorMessage(error));
          this.load();
        },
      });
  }

  protected withdraw(): void {
    this.confirming.set(false);
    if (this.busy()) {
      return;
    }
    this.problem.set(null);
    this.withdrawing.set(true);
    // The buttons are disabled meanwhile, which would drop the focus.
    this.focusTitle();
    this.api
      .cancel(this.id)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: () => {
          this.withdrawing.set(false);
          this.load();
        },
        error: (error: unknown) => {
          this.withdrawing.set(false);
          this.problem.set(withdrawPaymentErrorMessage(error));
          this.load();
        },
      });
  }

  private load(): void {
    clearTimeout(this.timer);
    this.api
      .get(this.id)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (payment) => this.show(payment),
        error: (error: unknown) => {
          if (error instanceof ApiError && error.status === 404) {
            this.payment.set(null);
            this.phase.set('notFound');
          } else if (this.payment()) {
            // What is shown stays; the next check may work.
            this.scheduleCheck();
          } else {
            this.phase.set('failed');
            this.problem.set(
              'No se ha podido cargar el pago. Comprueba tu conexión e inténtalo de nuevo.',
            );
          }
        },
      });
  }

  private show(payment: EntryPayment): void {
    const before = this.payment();
    if (before && before.canContinue !== payment.canContinue && this.buttonHasFocus()) {
      this.focusTitle();
    }
    this.payment.set(payment);
    this.phase.set('ready');
    if (payment.status === 'Pending') {
      this.scheduleCheck();
    } else {
      this.stoppedChecking.set(false);
      this.confirming.set(false);
    }
  }

  private scheduleCheck(): void {
    clearTimeout(this.timer);
    if (this.checks >= MAX_CHECKS) {
      this.stoppedChecking.set(true);
      return;
    }
    this.checks++;
    this.timer = setTimeout(() => this.load(), CHECK_EVERY_MS);
  }

  private describe(payment: EntryPayment): string {
    switch (payment.status) {
      case 'Paid':
        return 'Pago confirmado: tus cervezas están inscritas.';
      case 'Expired':
        return 'Este pago ha caducado y las plazas han quedado libres. Si llegaste a pagar, no pagues otra vez: se confirmará o te avisaremos.';
      case 'RefundDue':
        return 'Hemos recibido tu pago, pero tus cervezas no se han inscrito, porque llegó cuando ya no se podían aceptar. La organización ya está avisada y tiene que devolverte el dinero. No pagues otra vez.';
      case 'Cancelled':
        return 'Has retirado estas cervezas antes de pagar.';
      default:
        if (this.backFromPaying && this.stoppedChecking()) {
          return 'La confirmación de tu pago está tardando más de lo normal. Si ya has pagado, no tienes que hacerlo otra vez: vuelve a comprobarlo en unos minutos.';
        }
        if (this.backFromPaying) {
          return 'Estamos esperando la confirmación de tu pago. Si ya has pagado, no tienes que hacerlo otra vez: esta página se actualizará sola.';
        }
        return payment.canContinue
          ? 'El pago está pendiente: tus cervezas no estarán inscritas hasta que se confirme.'
          : 'El plazo para pagar ha terminado. Si has pagado a tiempo, se confirmará en unos minutos.';
    }
  }

  // Actions go away with the state, and the focus with them.
  private buttonHasFocus(): boolean {
    const focused = document.activeElement;
    return focused instanceof HTMLButtonElement && this.host.contains(focused);
  }

  private focusTitle(): void {
    afterNextRender(() => this.host.querySelector<HTMLElement>('h1')?.focus(), {
      injector: this.injector,
    });
  }
}
