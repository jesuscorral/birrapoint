import {
  afterNextRender,
  ChangeDetectionStrategy,
  Component,
  DestroyRef,
  effect,
  ElementRef,
  inject,
  Injector,
  input,
  output,
  signal,
} from '@angular/core';
import type { OnInit } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';

import { ApiError } from '../../../core/api/api-error';
import { JudgeApplicationsApiService } from '../../../core/api/judge-applications-api.service';
import type {
  JudgeApplicationReview,
  JudgeDecision,
} from '../../../core/api/judge-applications-api.service';
import { BpButtonComponent } from '../../../shared/components/bp-button/bp-button.component';
import { describeAllergies } from '../../../shared/judges/allergies';
import { APPLICATION_STATUS_LABEL } from '../../../shared/competitions/judge-application-status';

const STATUS_CLASS = {
  Pending: 'badge',
  Accepted: 'badge badge--accepted',
  Rejected: 'badge badge--rejected',
  Withdrawn: 'badge',
} as const;

function tableNames(error: ApiError): string {
  const tables = (error.extensions['tables'] ?? []) as { name: string }[];
  return tables.map((table) => table.name).join(', ');
}

// Applications of judges to this competition, with the organizer's decision (FR-220 to FR-223).
@Component({
  selector: 'app-judge-applications-review',
  imports: [BpButtonComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { lang: 'es' },
  template: `
    <section class="review" aria-labelledby="judge-applications-title">
      <h2 id="judge-applications-title">Solicitudes de jueces</h2>

      <p class="announcement" role="status">{{ announcement() }}</p>
      <div role="alert">
        @if (errorMessage(); as message) {
          <p class="error">{{ message }}</p>
        }
      </div>

      @if (loadFailed()) {
        <p class="error" role="alert">No se han podido cargar las solicitudes.</p>
        <bp-button label="Reintentar" variant="secondary" (clicked)="load()" />
      } @else if (items(); as list) {
        @if (list.length === 0) {
          <p class="muted">Todavía no hay solicitudes.</p>
        } @else {
          <div
            class="table-scroll"
            role="group"
            aria-labelledby="judge-applications-title"
            tabindex="0"
          >
            <table>
              <caption class="sr-only">
                Solicitudes de jueces
              </caption>
              <thead>
                <tr>
                  <th scope="col">Juez</th>
                  <th scope="col">Rango BJCP</th>
                  <th scope="col">BJCP ID</th>
                  <th scope="col">Categoría preferida</th>
                  <th scope="col">Preferencias</th>
                  <th scope="col">Alergias e intolerancias</th>
                  <th scope="col">Estado</th>
                  @if (!readOnly() && !frozen()) {
                    <th scope="col">Decisión</th>
                  }
                </tr>
              </thead>
              <tbody>
                @for (item of list; track item.id) {
                  <tr>
                    <th scope="row" [id]="'applicant-' + item.id" tabindex="-1">
                      {{ item.displayName }}
                      <span class="email">{{ item.email }}</span>
                    </th>
                    <td>{{ item.bjcpRank || '—' }}</td>
                    <td>{{ item.bjcpId || '—' }}</td>
                    <td>{{ item.preferredCategory || '—' }}</td>
                    <td class="preferences">{{ item.preferences || '—' }}</td>
                    <td class="preferences">
                      {{ allergiesText(item) }}
                    </td>
                    <td>
                      <span [class]="statusClass(item)">{{ statusLabel(item) }}</span>
                    </td>
                    @if (!readOnly() && !frozen()) {
                      <td class="actions">
                        @if (item.status === 'Pending' || item.status === 'Rejected') {
                          <bp-button
                            label="Aceptar"
                            size="sm"
                            [ariaLabel]="'Aceptar a ' + item.displayName"
                            [disabled]="busy()"
                            (clicked)="decide(item, 'Accepted')"
                          />
                        }
                        @if (item.status === 'Pending' || item.status === 'Accepted') {
                          <bp-button
                            label="Rechazar"
                            size="sm"
                            variant="secondary"
                            [ariaLabel]="'Rechazar a ' + item.displayName"
                            [disabled]="busy()"
                            (clicked)="decide(item, 'Rejected')"
                          />
                        }
                      </td>
                    }
                  </tr>
                }
              </tbody>
            </table>
          </div>
        }
      } @else {
        <p class="muted">Cargando solicitudes…</p>
      }
    </section>
  `,
  styles: `
    .review {
      margin-bottom: var(--spacing-8);
    }

    h2 {
      font-family: 'Fraunces', serif;
      font-size: 1.25rem;
      font-weight: 600;
      margin: 0 0 var(--spacing-3);
    }

    .announcement {
      margin: 0 0 var(--spacing-2);
      color: var(--color-bp-text);
    }

    .muted,
    .email {
      color: var(--color-bp-text-muted);
    }

    .email {
      display: block;
      font-weight: 400;
    }

    .table-scroll {
      overflow-x: auto;
    }

    table {
      width: 100%;
      border-collapse: collapse;
      font-size: 0.875rem;
    }

    th,
    td {
      text-align: left;
      vertical-align: top;
      padding: var(--spacing-2) var(--spacing-3);
      border-bottom: 1px solid var(--color-bp-border);
    }

    /* Free text and addresses may have no spaces: without this one long word widens the table
       and pushes the decision buttons out of view. */
    tbody th,
    td.preferences {
      overflow-wrap: anywhere;
      min-width: 7.5rem;
    }

    thead th {
      color: var(--color-bp-text-muted);
      font-weight: 600;
    }

    th:focus-visible,
    .table-scroll:focus-visible {
      outline: 2px solid var(--color-bp-cobre-700);
      outline-offset: -2px;
    }

    .actions {
      white-space: nowrap;
    }

    .badge {
      font-size: 0.75rem;
      font-weight: 700;
      padding: 2px var(--spacing-2);
      border-radius: var(--radius-sm);
      background: var(--color-bp-hueso-200);
      color: var(--color-bp-text);
    }

    .badge--accepted {
      background: var(--color-bp-exito-50);
      color: var(--color-bp-exito-800);
    }

    .badge--rejected {
      background: var(--color-bp-danger-50);
      color: var(--color-bp-danger-800);
    }

    .error {
      color: var(--color-bp-danger-800);
      background: var(--color-bp-danger-50);
      border-radius: var(--radius-md);
      padding: var(--spacing-3) var(--spacing-4);
    }
  `,
})
export class JudgeApplicationsReviewComponent implements OnInit {
  private readonly api = inject(JudgeApplicationsApiService);
  private readonly destroyRef = inject(DestroyRef);
  private readonly injector = inject(Injector);
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);

  readonly competitionId = input.required<string>();
  readonly readOnly = input(false);
  // Whether the competition has at least one accepted judge; only sent once the list is known.
  readonly hasAcceptedChange = output<boolean>();

  protected readonly items = signal<JudgeApplicationReview[] | null>(null);
  protected readonly loadFailed = signal(false);
  protected readonly busy = signal(false);
  // The application whose declaration is being read again after a decision.
  private readonly rereading = signal<string | null>(null);
  // Set when the API says the evaluation has started while this screen was open.
  protected readonly frozen = signal(false);
  protected readonly announcement = signal('');
  protected readonly errorMessage = signal<string | null>(null);

  constructor() {
    effect(() => {
      const items = this.items();
      if (items) {
        this.hasAcceptedChange.emit(items.some((item) => item.status === 'Accepted'));
      }
    });
  }

  ngOnInit(): void {
    this.load();
  }

  protected load(loaded?: (items: JudgeApplicationReview[]) => void): void {
    this.loadFailed.set(false);
    this.api
      .list(this.competitionId())
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (items) => {
          this.items.set(items);
          this.endRereading();
          loaded?.(items);
        },
        error: () => {
          // Rows from before the failure may be out of date, so a retry must not show them.
          this.items.set(null);
          this.loadFailed.set(true);
          this.endRereading();
        },
      });
  }

  // The API does not show the declaration of a rejected or withdrawn application (FR-256), so
  // nothing may be claimed about it.
  protected allergiesText(item: JudgeApplicationReview): string {
    if (item.status === 'Rejected' || item.status === 'Withdrawn') {
      return 'No se muestran';
    }
    if (this.rereading() === item.id) {
      return 'Cargando…';
    }
    return item.allergies ? describeAllergies(item.allergies) : 'No declaradas';
  }

  protected statusLabel(item: JudgeApplicationReview): string {
    return APPLICATION_STATUS_LABEL[item.status];
  }

  protected statusClass(item: JudgeApplicationReview): string {
    return STATUS_CLASS[item.status];
  }

  protected decide(item: JudgeApplicationReview, decision: JudgeDecision): void {
    if (this.busy()) {
      return;
    }
    this.busy.set(true);
    this.announcement.set('');
    this.errorMessage.set(null);
    this.api
      .decide(this.competitionId(), item.id, decision)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: () => {
          // What was declared was not sent while rejected; read it before another decision.
          if (item.status === 'Rejected') {
            this.rereading.set(item.id);
            this.load();
          } else {
            this.busy.set(false);
          }
          this.items.update(
            (list) =>
              list?.map((other) =>
                other.id === item.id ? { ...other, status: decision } : other,
              ) ?? null,
          );
          const result = decision === 'Accepted' ? 'aceptada' : 'rechazada';
          this.announcement.set(`Solicitud de ${item.displayName} ${result}.`);
          this.focusApplicant(item.id);
        },
        error: (error: unknown) => {
          this.busy.set(false);
          this.onDecisionError(item, error);
        },
      });
  }

  private endRereading(): void {
    if (this.rereading()) {
      this.rereading.set(null);
      this.busy.set(false);
    }
  }

  private onDecisionError(item: JudgeApplicationReview, error: unknown): void {
    const urn = error instanceof ApiError ? error.urn : null;
    if (urn === 'urn:birrapoint:judge-seated') {
      this.errorMessage.set(
        `No se puede rechazar a ${item.displayName} mientras esté en una mesa: ` +
          `${tableNames(error as ApiError)}. Quita primero a esta persona de la mesa.`,
      );
    } else if (urn === 'urn:birrapoint:selection-frozen') {
      this.frozen.set(true);
      this.errorMessage.set(
        'La selección de jueces está cerrada porque la competición ya está en evaluación.',
      );
    } else if (urn === 'urn:birrapoint:invalid-state-transition') {
      this.load((items) => this.explainRefusedChange(item, items));
    } else {
      this.errorMessage.set('No se ha podido guardar la decisión. Inténtalo de nuevo.');
    }
    this.focusApplicant(item.id);
  }

  // The API answers the same for a withdrawn application and for an email another accepted judge
  // of the competition already uses, so the reloaded status tells them apart.
  private explainRefusedChange(
    item: JudgeApplicationReview,
    items: JudgeApplicationReview[],
  ): void {
    const current = items.find((other) => other.id === item.id);
    this.errorMessage.set(
      current?.status === 'Withdrawn'
        ? `${item.displayName} ha retirado su solicitud.`
        : `Otro juez aceptado de esta competición ya usa el correo ${item.email}.`,
    );
    this.focusApplicant(item.id);
  }

  private focusApplicant(id: string): void {
    afterNextRender(
      () => this.host.nativeElement.querySelector<HTMLElement>(`#applicant-${id}`)?.focus(),
      { injector: this.injector },
    );
  }
}
