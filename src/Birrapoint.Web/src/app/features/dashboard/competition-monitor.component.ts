import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { catchError, EMPTY, forkJoin, map, merge, of, Subject, switchMap } from 'rxjs';

import { ApiError } from '../../core/api/api-error';
import { errorMessage } from '../../core/api/error-messages';
import { CompetitionsApiService } from '../../core/api/competitions-api.service';
import { MonitoringApiService } from '../../core/api/monitoring-api.service';
import type { EntryEvaluationsResult, SampleProgress } from '../../core/api/monitoring-api.service';
import { TablesApiService } from '../../core/api/tables-api.service';
import type { TableJudge, TableSummary } from '../../core/api/tables-api.service';
import { burst, liveCompetition } from '../../core/realtime/live-competition';
import type {
  JudgeRemovedEvent,
  TableOrderFixedEvent,
} from '../../core/realtime/competition-hub.events';
import { BpPageShellComponent } from '../../core/layout/bp-page-shell/bp-page-shell.component';
import { PAGE_STYLES } from '../../core/layout/bp-page-shell/page.styles';
import {
  BpAlertComponent,
  BpBadgeComponent,
  BpButtonComponent,
  BpConfirmDialogComponent,
} from '../../shared/components';
import { competitionStateLabel, tableStateLabel } from '../../shared/competitions/state-labels';
import { EvaluationRecordComponent } from '../../shared/evaluations/evaluation-record.component';
import { reloadable } from './reloadable';

// US9, US89: live progress of every table and beer. REST is the source of truth and hub events are notifications
// (contracts/signalr-hub.md): each one reads the progress again, without reloading the page (FR-037, FR-387).
//
// The detail of a beer (FR-038) is read-only, fetched on selection and again on each event.
@Component({
  selector: 'app-competition-monitor',
  imports: [
    RouterLink,
    BpPageShellComponent,
    BpAlertComponent,
    BpBadgeComponent,
    BpButtonComponent,
    BpConfirmDialogComponent,
    EvaluationRecordComponent,
  ],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <bp-page-shell>
      <a routerLink="/organizer/dashboard" class="page-link">&larr; Competiciones</a>

      @if (loadError(); as message) {
        <bp-alert type="error">{{ message }}</bp-alert>
      }

      @if (setup() && progress()) {
        @if (competition(); as comp) {
          <h1>{{ comp.name }}</h1>
          <p class="competition-meta">
            {{ comp.venue }} &middot; {{ competitionStateLabel(comp.state) }}
          </p>
          <p>
            <a [routerLink]="['/organizer', 'competitions', comp.id]" class="page-link"
              >Ver configuración</a
            >
          </p>
          @if (comp.state === 'Finalized') {
            <p>
              <a
                [routerLink]="['/organizer', 'competitions', comp.id, 'dispatch']"
                class="page-link"
                >Resultados y envío</a
              >
            </p>
          }
        }

        @if (removeJudgeError(); as message) {
          <bp-alert type="error">{{ message }}</bp-alert>
        }

        <ul class="table-progress-list">
          @for (row of tableRows(); track row.tableId) {
            <li class="table-progress-row card" [attr.data-table-id]="row.tableId">
              <div class="table-progress-header">
                <span class="table-name">{{ row.name }}</span>
                <bp-badge
                  [class]="'badge badge--' + row.state.toLowerCase()"
                  [tone]="row.state === 'Open' ? 'success' : 'neutral'"
                  >{{ tableStateLabel(row.state) }}</bp-badge
                >
                @if (row.expected > 0) {
                  <span class="table-progress-count"
                    >{{ row.completed }} / {{ row.expected }} ({{ row.percent }}%)</span
                  >
                } @else {
                  <span class="table-progress-count">{{ missing(row.tableId, row.samples) }}</span>
                }
              </div>
              <a
                class="page-link"
                [routerLink]="[
                  '/organizer',
                  'competitions',
                  competitionId,
                  'monitor',
                  'tables',
                  row.tableId,
                ]"
                [attr.aria-label]="'Ver por juez y cerveza: ' + row.name"
                >Ver por juez y cerveza</a
              >

              @if (orderFixedNote(row.tableId); as note) {
                <p role="status" class="order-fixed-note">{{ note }}</p>
              }

              <ul class="sample-list" [attr.aria-label]="'Muestras de ' + row.name">
                @for (sample of row.samples; track sample.beerEntryId) {
                  <li>
                    <button
                      type="button"
                      class="sample-action"
                      [attr.data-entry-id]="sample.beerEntryId"
                      (click)="onSelectSample(sample)"
                    >
                      {{ sample.blindCode }}
                    </button>
                    &ngsp;<span class="sample-style"
                      >{{ sample.styleCode }} {{ sample.styleName }}</span
                    >&ngsp; <span>{{ sample.completed }} de {{ sample.expected }}</span
                    >&ngsp;
                    @if (sample.hasOpenDiscrepancy) {
                      <bp-badge tone="warning">Discrepancia abierta</bp-badge>
                    }
                  </li>
                }
              </ul>

              <ul class="judge-list" [attr.aria-label]="'Jueces de ' + row.name">
                @for (judge of judgesByTable().get(row.tableId) ?? []; track judge.id) {
                  <li class="judge-row" [attr.data-judge-id]="judge.id">
                    <span class="judge-name">{{ judge.displayName }}</span>
                    @if (row.state === 'Open') {
                      <bp-button
                        class="remove-judge-action"
                        label="Eliminar"
                        variant="secondary"
                        [ariaLabel]="'Eliminar a ' + judge.displayName + ' de ' + row.name"
                        (clicked)="onRequestRemoveJudge(row.tableId, row.name, judge)"
                      />
                    }
                  </li>
                }
              </ul>
            </li>
          }
        </ul>
      }

      @if (confirmingRemoveJudge(); as target) {
        <bp-confirm-dialog
          heading="Confirmar eliminar juez"
          confirmLabel="Confirmar eliminar juez"
          [message]="
            target.judgeDisplayName +
            ' dejará de tener acceso a ' +
            target.tableName +
            ' ahora mismo y no se puede deshacer. Las evaluaciones que ya ha enviado siguen siendo válidas. ¿Continuar?'
          "
          [busy]="removingJudge()"
          (confirmed)="onConfirmRemoveJudge()"
          (cancelled)="onCancelRemoveJudge()"
        />
      }

      @if (selectedEntry(); as entry) {
        <section [attr.aria-label]="'Evaluaciones de ' + entry.blindCode" class="drill-down card">
          <h2>{{ entry.blindCode }}</h2>
          <bp-button label="Cerrar" variant="secondary" (clicked)="onCloseDrillDown()" />

          @if (entryEvaluationsLoading()) {
            <p role="status">Cargando…</p>
          }
          @if (entryEvaluationsError(); as message) {
            <bp-alert type="error">{{ message }}</bp-alert>
          }
          @if (entryEvaluations(); as result) {
            <p class="consolidated-mean">
              Media consolidada:
              {{ result.consolidatedMean !== null ? result.consolidatedMean : 'mesa sin cerrar' }}
            </p>

            @for (evaluation of result.evaluations; track $index) {
              <article class="evaluation-audit">
                <h3>{{ evaluation.judgeDisplayName }}</h3>
                @if (evaluation.removed) {
                  <bp-badge>Retirado</bp-badge>
                }
                <app-evaluation-record [evaluation]="evaluation" />
              </article>
            }
          }
        </section>
      }
    </bp-page-shell>
  `,
  styles: [
    PAGE_STYLES,
    `
      .competition-meta {
        margin: 0;
        color: var(--color-bp-text-muted);
      }

      .table-progress-list {
        list-style: none;
        margin: var(--spacing-4) 0 0;
        padding: 0;
        display: flex;
        flex-direction: column;
        gap: var(--spacing-3);
      }

      .table-progress-header {
        display: flex;
        flex-wrap: wrap;
        align-items: center;
        gap: var(--spacing-3);
      }

      .table-name {
        font-weight: 700;
        color: var(--color-bp-text);
      }

      .table-progress-count {
        margin-left: auto;
        color: var(--color-bp-text-muted);
      }

      .order-fixed-note {
        margin: var(--spacing-2) 0 0;
        color: var(--color-bp-info-800);
        font-size: 0.875rem;
      }

      .sample-list {
        list-style: none;
        margin: var(--spacing-3) 0 0;
        padding: 0;
        display: grid;
        grid-template-columns: repeat(auto-fill, minmax(min(100%, 22rem), 1fr));
        gap: var(--spacing-2) var(--spacing-4);
      }

      .sample-list li {
        display: flex;
        flex-wrap: wrap;
        align-items: center;
        gap: var(--spacing-2);
      }

      .sample-style {
        color: var(--color-bp-text-muted);
      }

      .sample-action {
        min-height: 44px;
        padding: 0 var(--spacing-4);
        border: 1.5px solid var(--color-bp-border-strong);
        border-radius: var(--radius-md);
        background: var(--color-bp-surface);
        color: var(--color-bp-text);
        font-weight: 600;
        cursor: pointer;
      }

      .sample-action:hover {
        background: var(--color-bp-cobre-50);
        border-color: var(--color-bp-cobre-400);
      }

      .sample-action:focus-visible {
        outline: 2px solid var(--color-bp-cobre-700);
        outline-offset: 2px;
      }

      .judge-list {
        list-style: none;
        margin: var(--spacing-3) 0 0;
        padding: 0;
        display: flex;
        flex-direction: column;
        gap: var(--spacing-2);
      }

      .judge-row {
        display: flex;
        align-items: center;
        gap: var(--spacing-3);
      }

      .remove-judge-action {
        margin-left: auto;
      }

      .drill-down {
        margin-top: var(--spacing-6);
      }

      .consolidated-mean {
        margin: var(--spacing-3) 0;
        font-weight: 600;
      }

      .evaluation-audit {
        border-top: 1px solid var(--color-bp-border);
        padding-top: var(--spacing-3);
        margin-top: var(--spacing-3);
      }

      .evaluation-audit h3 {
        font-weight: 700;
      }
    `,
  ],
})
export class CompetitionMonitorComponent {
  private readonly competitionsApi = inject(CompetitionsApiService);
  private readonly monitoringApi = inject(MonitoringApiService);
  private readonly tablesApi = inject(TablesApiService);

  protected readonly competitionId = inject(ActivatedRoute).snapshot.paramMap.get('id')!;
  private readonly live = liveCompetition(this.competitionId);
  private readonly judgeRemovedHere = new Subject<void>();
  /** The beer whose detail is open changed, or there is none any more. */
  private readonly detailRequested = new Subject<void>();

  // The names of the beers are not asked for: judges can be near the screen (FR-389).
  private readonly loadedSetup = reloadable(this.live.connected$, () =>
    forkJoin({
      competition: this.competitionsApi.getById(this.competitionId),
      tables: this.tablesApi.getTables(this.competitionId),
    }),
  );
  private readonly loadedProgress = reloadable(
    merge(this.live.events$.pipe(burst()), this.live.connected$, this.judgeRemovedHere),
    () => this.monitoringApi.getProgress(this.competitionId),
  );

  protected readonly setup = this.loadedSetup.data.asReadonly();
  protected readonly progress = this.loadedProgress.data.asReadonly();
  protected readonly competition = computed(() => this.setup()?.competition ?? null);
  private readonly tables = computed(() => this.setup()?.tables ?? []);
  protected readonly tableRows = computed(() => this.progress() ?? []);
  protected readonly loadError = computed(
    () => this.loadedSetup.error() ?? this.loadedProgress.error(),
  );
  protected readonly orderFixedNotes = signal<Map<string, string>>(new Map());

  protected readonly confirmingRemoveJudge = signal<{
    tableId: string;
    tableName: string;
    judgeId: string;
    judgeDisplayName: string;
  } | null>(null);
  protected readonly removingJudge = signal(false);
  protected readonly removeJudgeError = signal<string | null>(null);

  protected readonly selectedEntry = signal<SampleProgress | null>(null);
  protected readonly entryEvaluations = signal<EntryEvaluationsResult | null>(null);
  protected readonly entryEvaluationsLoading = signal(false);
  protected readonly entryEvaluationsError = signal<string | null>(null);

  protected readonly judgesByTable = computed(() => {
    const map = new Map<string, TableJudge[]>();
    for (const table of this.tables()) {
      map.set(table.id, table.judges);
    }
    return map;
  });

  constructor() {
    this.live.events$.pipe(takeUntilDestroyed()).subscribe((event) => {
      if (event.name === 'TableOrderFixed') {
        this.applyTableOrderFixed(event.payload);
      } else if (event.name === 'JudgeRemoved') {
        this.applyJudgeRemoved(event.payload);
      }
    });

    // The open detail follows the judging too (FR-387); what it shows stays until the new answer arrives.
    merge(this.detailRequested, this.live.refresh$)
      .pipe(
        switchMap(() => {
          const entry = this.selectedEntry();
          return entry ? this.loadDetail(entry.beerEntryId) : EMPTY;
        }),
        takeUntilDestroyed(),
      )
      .subscribe((apply) => apply());
  }

  private loadDetail(beerEntryId: string) {
    return this.monitoringApi.getEntryEvaluations(this.competitionId, beerEntryId).pipe(
      map((result) => () => {
        this.entryEvaluationsLoading.set(false);
        this.entryEvaluationsError.set(null);
        this.entryEvaluations.set(result);
      }),
      catchError((error: unknown) =>
        of(() => {
          this.entryEvaluationsLoading.set(false);
          this.entryEvaluationsError.set(errorMessage(error));
        }),
      ),
    );
  }

  protected readonly competitionStateLabel = competitionStateLabel;
  protected readonly tableStateLabel = tableStateLabel;

  /** What a table without anything to evaluate lacks. */
  protected missing(tableId: string, samples: SampleProgress[]): string {
    return [
      (this.judgesByTable().get(tableId) ?? []).length === 0 ? 'Sin jueces' : null,
      samples.length === 0 ? 'Sin cervezas' : null,
    ]
      .filter((text) => text !== null)
      .join('. ');
  }

  protected orderFixedNote(tableId: string): string | null {
    return this.orderFixedNotes().get(tableId) ?? null;
  }

  protected onSelectSample(entry: SampleProgress): void {
    this.selectedEntry.set(entry);
    this.entryEvaluations.set(null);
    this.entryEvaluationsError.set(null);
    this.entryEvaluationsLoading.set(true);
    this.detailRequested.next();
  }

  protected onCloseDrillDown(): void {
    this.selectedEntry.set(null);
    this.entryEvaluations.set(null);
    this.entryEvaluationsError.set(null);
    this.detailRequested.next();
  }

  protected onRequestRemoveJudge(tableId: string, tableName: string, judge: TableJudge): void {
    this.removeJudgeError.set(null);
    this.confirmingRemoveJudge.set({
      tableId,
      tableName,
      judgeId: judge.id,
      judgeDisplayName: judge.displayName,
    });
  }

  protected onCancelRemoveJudge(): void {
    this.confirmingRemoveJudge.set(null);
  }

  // US12: optimistic on success — the PUT response is the source of truth for whether the
  // removal happened at all (a 404 rejects it below), so once it succeeds there's nothing left to
  // reconcile by re-fetching the whole table list just to drop one judge from one row.
  protected onConfirmRemoveJudge(): void {
    const target = this.confirmingRemoveJudge();
    if (!target || this.removingJudge()) {
      return;
    }
    const table = this.tables().find((candidate) => candidate.id === target.tableId);
    if (!table) {
      this.confirmingRemoveJudge.set(null);
      return;
    }
    this.removingJudge.set(true);
    this.removeJudgeError.set(null);

    this.tablesApi.removeJudge(this.competitionId, table, target.judgeId).subscribe({
      next: (updated) => {
        this.removingJudge.set(false);
        this.confirmingRemoveJudge.set(null);
        // The response is the authoritative TableSummary (ADR-0030) — replace, don't filter.
        this.updateTables((tables) => tables.map((row) => (row.id === updated.id ? updated : row)));
        this.judgeRemovedHere.next();
      },
      error: (error: unknown) => {
        this.removingJudge.set(false);
        this.confirmingRemoveJudge.set(null);
        if (error instanceof ApiError && error.status === 409) {
          // Our cached table was stale (changed elsewhere): re-fetch so a retry sends fresh state.
          this.removeJudgeError.set(
            'Esta mesa ha cambiado mientras tanto. La lista se ha actualizado: inténtalo de nuevo.',
          );
          this.tablesApi.getTables(this.competitionId).subscribe({
            next: (tables) => this.updateTables(() => tables),
          });
          return;
        }
        this.removeJudgeError.set(errorMessage(error));
      },
    });
  }

  private updateTables(change: (tables: TableSummary[]) => TableSummary[]): void {
    this.loadedSetup.data.update((setup) => setup && { ...setup, tables: change(setup.tables) });
  }

  private applyJudgeRemoved(event: JudgeRemovedEvent): void {
    this.updateTables((tables) =>
      tables.map((table) =>
        table.id === event.tableId
          ? { ...table, judges: table.judges.filter((judge) => judge.id !== event.judgeId) }
          : table,
      ),
    );
  }

  private applyTableOrderFixed(event: TableOrderFixedEvent): void {
    this.orderFixedNotes.update((notes) => {
      const next = new Map(notes);
      next.set(event.tableId, `Orden fijado por ${event.fixedByDisplayName}.`);
      return next;
    });
  }
}
