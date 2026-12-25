import {
  afterNextRender,
  ChangeDetectionStrategy,
  Component,
  DestroyRef,
  ElementRef,
  inject,
  Injector,
  signal,
} from '@angular/core';
import type { OnInit } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { RouterLink } from '@angular/router';

import { ApiError } from '../../core/api/api-error';
import { JudgeApplicationsApiService } from '../../core/api/judge-applications-api.service';
import type { MyJudgeApplication } from '../../core/api/judge-applications-api.service';
import { BpPageShellComponent } from '../../core/layout/bp-page-shell/bp-page-shell.component';
import { BpButtonComponent } from '../../shared/components/bp-button/bp-button.component';
import { BpConfirmDialogComponent } from '../../shared/components/bp-confirm-dialog/bp-confirm-dialog.component';
import {
  APPLICATION_STATUS_LABEL,
  SELECTION_CLOSED_MESSAGE,
} from '../../shared/competitions/judge-application-status';
import { formatInstantDate } from '../../shared/competitions/public-competition-format';

// Every application the signed-in judge has sent (FR-218), with withdrawal of pending ones (FR-219).
@Component({
  selector: 'app-judge-applications',
  imports: [RouterLink, BpPageShellComponent, BpButtonComponent, BpConfirmDialogComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { lang: 'es' },
  template: `
    <bp-page-shell homeLink="/judge/tables">
      <div class="content">
        <a routerLink="/judge/tables" class="text-link">Mis mesas</a>
        <h1>Mis solicitudes</h1>

        <p class="announcement" role="status">{{ announcement() }}</p>
        <div role="alert">
          @if (actionError(); as message) {
            <p class="error">{{ message }}</p>
          }
        </div>

        @if (loadFailed()) {
          <p class="error" role="alert">
            No se han podido cargar tus solicitudes. Comprueba tu conexión e inténtalo de nuevo.
          </p>
          <bp-button label="Reintentar" (clicked)="load()" />
        } @else if (items(); as list) {
          @if (list.length === 0) {
            <p>Todavía no has enviado ninguna solicitud.</p>
            <a routerLink="/concursos" class="text-link">Ver concursos publicados</a>
          } @else {
            <ul class="list">
              @for (item of list; track item.id) {
                <li class="card">
                  <h2 [id]="'application-' + item.id" tabindex="-1">
                    <a [routerLink]="['/concursos', item.competitionSlug]" class="text-link">{{
                      item.competitionName
                    }}</a>
                  </h2>
                  <p>
                    Estado: <strong>{{ statusLabel(item) }}</strong>
                  </p>
                  <p class="muted">Enviada el {{ formatDate(item.submittedAt) }}</p>
                  @if (item.decidedAt) {
                    <p class="muted">Respondida el {{ formatDate(item.decidedAt) }}</p>
                  }
                  @if (item.status === 'Pending') {
                    @if (item.selectionClosed) {
                      <p>{{ selectionClosedMessage }}</p>
                    }
                    <bp-button
                      label="Retirar solicitud"
                      variant="secondary"
                      [ariaLabel]="'Retirar solicitud: ' + item.competitionName"
                      [loading]="busyId() === item.id"
                      (clicked)="confirming.set(item)"
                    />
                  }
                </li>
              }
            </ul>
          }
        } @else {
          <p>Cargando…</p>
        }
      </div>
    </bp-page-shell>

    @if (confirming(); as item) {
      <bp-confirm-dialog
        heading="Retirar solicitud"
        [message]="
          '¿Retirar tu solicitud a ' +
          item.competitionName +
          '? La organización ya no podrá aceptarla.'
        "
        confirmLabel="Sí, retirar"
        (confirmed)="withdraw(item)"
        (cancelled)="confirming.set(null)"
      />
    }
  `,
  styles: `
    .content {
      width: 100%;
      max-width: 40rem;
      margin: 0 auto;
      overflow-wrap: anywhere;
    }

    h1 {
      font-family: 'Fraunces', serif;
      font-size: 1.75rem;
      font-weight: 600;
      color: var(--color-bp-text);
      margin: 0 0 var(--spacing-4);
    }

    h2 {
      font-size: 1.125rem;
      font-weight: 600;
      margin: 0 0 var(--spacing-2);
    }

    h2:focus-visible,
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

    .list {
      list-style: none;
      margin: 0;
      padding: 0;
      display: flex;
      flex-direction: column;
      gap: var(--spacing-3);
    }

    .card {
      background: var(--color-bp-surface);
      border: 1px solid var(--color-bp-border);
      border-radius: var(--radius-lg);
      padding: var(--spacing-4);
    }

    .card p {
      margin: 0 0 var(--spacing-2);
    }

    .muted {
      color: var(--color-bp-text-muted);
    }

    .announcement {
      margin: 0 0 var(--spacing-2);
    }

    .error {
      color: var(--color-bp-danger-600);
      background: var(--color-bp-danger-50);
      border-radius: var(--radius-md);
      padding: var(--spacing-3) var(--spacing-4);
    }
  `,
})
export class JudgeApplicationsComponent implements OnInit {
  private readonly api = inject(JudgeApplicationsApiService);
  private readonly destroyRef = inject(DestroyRef);
  private readonly injector = inject(Injector);
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);

  protected readonly selectionClosedMessage = SELECTION_CLOSED_MESSAGE;
  protected readonly items = signal<MyJudgeApplication[] | null>(null);
  protected readonly loadFailed = signal(false);
  protected readonly announcement = signal('');
  protected readonly actionError = signal<string | null>(null);
  protected readonly busyId = signal<string | null>(null);
  protected readonly confirming = signal<MyJudgeApplication | null>(null);

  ngOnInit(): void {
    this.load();
  }

  protected load(): void {
    this.loadFailed.set(false);
    this.api
      .listMine()
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (items) => this.items.set(items),
        error: () => this.loadFailed.set(true),
      });
  }

  protected statusLabel(item: MyJudgeApplication): string {
    return APPLICATION_STATUS_LABEL[item.status];
  }

  protected formatDate(instant: string): string {
    return formatInstantDate(instant);
  }

  protected withdraw(item: MyJudgeApplication): void {
    this.confirming.set(null);
    if (this.busyId()) {
      return;
    }
    this.busyId.set(item.id);
    this.announcement.set('');
    this.actionError.set(null);
    this.api
      .withdraw(item.id)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: () => {
          this.busyId.set(null);
          this.items.update(
            (list) =>
              list?.map((other) =>
                other.id === item.id ? { ...other, status: 'Withdrawn' as const } : other,
              ) ?? null,
          );
          this.announcement.set(`Has retirado tu solicitud a ${item.competitionName}.`);
          this.focusItem(item.id);
        },
        error: (error: unknown) => {
          this.busyId.set(null);
          if (
            error instanceof ApiError &&
            error.urn === 'urn:birrapoint:invalid-state-transition'
          ) {
            this.actionError.set(
              `No se ha podido retirar: la organización ya ha respondido (${item.competitionName}).`,
            );
            this.load();
          } else {
            this.actionError.set('No se ha podido retirar la solicitud. Inténtalo de nuevo.');
          }
        },
      });
  }

  private focusItem(id: string): void {
    afterNextRender(
      () => this.host.nativeElement.querySelector<HTMLElement>(`#application-${id}`)?.focus(),
      { injector: this.injector },
    );
  }
}
