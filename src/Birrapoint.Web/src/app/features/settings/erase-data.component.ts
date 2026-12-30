import {
  afterNextRender,
  ChangeDetectionStrategy,
  Component,
  computed,
  ElementRef,
  inject,
  Injector,
  signal,
} from '@angular/core';
import { FormsModule } from '@angular/forms';
import Keycloak from 'keycloak-js';
import { firstValueFrom } from 'rxjs';

import { ApiError } from '../../core/api/api-error';
import { ErasureApiService } from '../../core/api/erasure-api.service';
import type {
  BlockingCompetition,
  ErasurePreview,
  ErasureWithdrawal,
} from '../../core/api/erasure-api.service';
import { ActiveRoleService } from '../../core/auth/active-role.service';
import { db } from '../../core/offline/db';
import { BpButtonComponent } from '../../shared/components/bp-button/bp-button.component';
import { BpInputComponent } from '../../shared/components/bp-input/bp-input.component';

const WORD = 'BORRAR';

const REASONS: Record<BlockingCompetition['reason'], string> = {
  InEvaluation: 'se está evaluando',
  SendingResults: 'se están preparando o enviando los resultados',
};

const beersLabel = (count: number): string => (count === 1 ? '1 cerveza' : `${count} cervezas`);

function withdrawalLabel({ judge, beers }: ErasureWithdrawal): string {
  const parts = [
    ...(judge ? ['dejas de ser juez'] : []),
    ...(beers > 0 ? [`se retira${beers === 1 ? '' : 'n'} ${beersLabel(beers)}`] : []),
  ];
  return parts.join(' y ');
}

// "Borrar mis datos" (US81, US82). It first tells what will happen (FR-347) and then asks for the
// word (FR-348). The server decides everything: this only shows its answer.
@Component({
  selector: 'app-erase-data',
  imports: [FormsModule, BpButtonComponent, BpInputComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { lang: 'es' },
  template: `
    <section aria-labelledby="erase-title">
      <h2 id="erase-title" tabindex="-1">Borrar mis datos</h2>

      <!-- Always in the DOM: a live region only announces later changes. -->
      <div role="alert">
        @if (problem(); as message) {
          <p class="error">{{ message }}</p>
        }
      </div>

      @if (preview(); as info) {
        @if (info.blockedBy.length > 0) {
          <p>
            Ahora no puedes borrar tus datos, porque participas en
            {{ info.blockedBy.length === 1 ? 'un concurso' : 'concursos' }} que aún te
            {{ info.blockedBy.length === 1 ? 'necesita' : 'necesitan' }}:
          </p>
          <ul>
            @for (competition of info.blockedBy; track competition.id) {
              <li>
                <strong>{{ competition.name }}</strong
                >: {{ reasons[competition.reason] }}.
              </li>
            }
          </ul>
          <p>Vuelve a intentarlo cuando se hayan enviado los resultados.</p>
          <div class="actions">
            <bp-button label="Cerrar" variant="secondary" (clicked)="close()" />
          </div>
        } @else {
          <h3>Qué se borra</h3>
          <ul>
            <li>
              Tu nombre, tu correo, tu teléfono, tu fecha de nacimiento, tus números de ACCE y BJCP,
              tus preferencias y tus alergias.
            </li>
            <li>Los nombres, los ingredientes y los colaboradores de tus cervezas.</li>
            <li>
              @if (info.keepsAccount) {
                Tus roles de juez y de cervecero. Tu cuenta sigue abierta, porque organizas
                concursos.
              } @else {
                Tu cuenta de BirraPoint. No podrás volver a entrar con ella.
              }
            </li>
          </ul>

          <h3>Qué se conserva, sin tu nombre</h3>
          <ul>
            <li>
              Las puntuaciones y los comentarios de los concursos terminados, como «Juez anónimo» o
              «Participante eliminado».
            </li>
            <li>El importe y la fecha de los pagos.</li>
          </ul>

          @if (info.withdrawals.length > 0) {
            <h3>Concursos que abandonas</h3>
            <ul>
              @for (competition of info.withdrawals; track competition.id) {
                <li>
                  <strong>{{ competition.name }}</strong
                  >: {{ withdrawalLabel(competition) }}.
                </li>
              }
            </ul>
          }

          @if (info.paidBeers > 0) {
            <p class="warning">
              Has pagado {{ beersLabel(info.paidBeers) }} que se
              {{ info.paidBeers === 1 ? 'retirará' : 'retirarán' }}. BirraPoint no devuelve el
              dinero: si quieres pedirlo, habla antes con la organización.
            </p>
          }

          <p class="warning">
            No se puede deshacer. Tampoco podemos retirar los correos que ya se enviaron ni los
            archivos que otras personas ya descargaron.
          </p>

          <form (ngSubmit)="erase()">
            <bp-input
              id="erase-word"
              name="word"
              autocomplete="off"
              label="Escribe BORRAR para confirmar"
              [required]="true"
              [hasError]="wordMissing()"
              errorMessage="Escribe BORRAR, en mayúsculas."
              [ngModel]="word()"
              (ngModelChange)="word.set($event)"
            />
            <div class="actions">
              <bp-button type="submit" label="Borrar mis datos para siempre" [loading]="busy()" />
              <bp-button
                label="Cancelar"
                variant="secondary"
                [disabled]="busy()"
                (clicked)="close()"
              />
            </div>
          </form>
        }
      } @else {
        <p>
          Puedes borrar tus datos de juez y de cervecero. Antes de confirmar verás qué se borra y
          qué se conserva.
        </p>
        <bp-button
          label="Ver qué se borra"
          variant="secondary"
          [loading]="busy()"
          (clicked)="open()"
        />
      }
    </section>
  `,
  styles: `
    section {
      margin-top: var(--spacing-8);
      padding: var(--spacing-6);
      background: var(--color-bp-surface);
      border: 1px solid var(--color-bp-border);
      border-radius: var(--radius-lg);
      color: var(--color-bp-text);
      line-height: 1.5;
      overflow-wrap: anywhere;
    }

    h2,
    h3 {
      margin: 0 0 var(--spacing-2);
      font-weight: 600;
    }

    h2 {
      font-size: 1.25rem;
    }

    h2:focus {
      outline: none;
    }

    h3 {
      font-size: 1rem;
    }

    p,
    ul {
      margin: 0 0 var(--spacing-4);
    }

    ul {
      padding-left: var(--spacing-5);
      list-style: disc;
    }

    .warning {
      padding-left: var(--spacing-3);
      border-left: 4px solid var(--color-bp-danger-600);
    }

    .error {
      padding: var(--spacing-3) var(--spacing-4);
      color: var(--color-bp-danger-600);
      background: var(--color-bp-danger-50);
      border-radius: var(--radius-md);
    }

    .actions {
      display: flex;
      flex-wrap: wrap;
      gap: var(--spacing-3);
    }
  `,
})
export class EraseDataComponent {
  private readonly api = inject(ErasureApiService);
  private readonly keycloak = inject(Keycloak);
  private readonly activeRole = inject(ActiveRoleService);
  private readonly element = inject<ElementRef<HTMLElement>>(ElementRef);
  private readonly injector = inject(Injector);

  protected readonly reasons = REASONS;
  protected readonly beersLabel = beersLabel;
  protected readonly withdrawalLabel = withdrawalLabel;

  protected readonly preview = signal<ErasurePreview | null>(null);
  protected readonly problem = signal<string | null>(null);
  protected readonly busy = signal(false);
  protected readonly word = signal('');
  private readonly submitted = signal(false);
  protected readonly wordMissing = computed(() => this.submitted() && this.word() !== WORD);

  protected async open(): Promise<void> {
    this.problem.set(null);
    await this.load('No hemos podido consultar tus datos. Inténtalo de nuevo.');
  }

  protected close(): void {
    this.preview.set(null);
    this.problem.set(null);
    this.word.set('');
    this.submitted.set(false);
    this.focus('#erase-title');
  }

  protected async erase(): Promise<void> {
    if (this.busy()) {
      return;
    }
    this.submitted.set(true);
    if (this.word() !== WORD) {
      this.focus('#erase-word');
      return;
    }

    this.busy.set(true);
    this.problem.set(null);
    try {
      await firstValueFrom(this.api.erase(WORD));
    } catch (error) {
      await this.explain(error);
      return;
    }

    // Evaluations that were never sent, and the drafts, are the person's too.
    await Promise.allSettled([db.drafts.clear(), db.outbox.clear()]);
    this.activeRole.clearActiveRole();
    await this.keycloak.logout({ redirectUri: window.location.origin + '/cuenta-borrada' });
  }

  private async explain(error: unknown): Promise<void> {
    const urn = error instanceof ApiError ? error.urn : null;
    if (urn === 'urn:birrapoint:erasure-blocked') {
      // The state changed since the page was read.
      await this.load('Uno de tus concursos te necesita ahora. No se ha borrado nada.');
      this.problem.set('Uno de tus concursos te necesita ahora. No se ha borrado nada.');
      return;
    }

    this.busy.set(false);
    if (urn === 'urn:birrapoint:payments-unavailable') {
      this.problem.set(
        'Tienes un pago sin terminar y no hemos podido cancelarlo. No se ha borrado nada. Inténtalo dentro de unos minutos.',
      );
    } else {
      // The answer may have been lost on the way; repeating it is harmless.
      this.problem.set('No hemos podido confirmar el borrado. Inténtalo de nuevo.');
    }
  }

  private async load(failure: string): Promise<void> {
    this.busy.set(true);
    try {
      this.preview.set(await firstValueFrom(this.api.preview()));
      this.focus('#erase-title');
    } catch {
      this.problem.set(failure);
    } finally {
      this.busy.set(false);
    }
  }

  private focus(selector: string): void {
    afterNextRender(
      () => this.element.nativeElement.querySelector<HTMLElement>(selector)?.focus(),
      { injector: this.injector },
    );
  }
}
