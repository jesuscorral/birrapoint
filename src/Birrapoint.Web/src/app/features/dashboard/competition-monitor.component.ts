import type { OnDestroy, OnInit } from '@angular/core';
import {
  ChangeDetectionStrategy,
  Component,
  computed,
  effect,
  inject,
  signal,
} from '@angular/core';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { HubConnectionState } from '@microsoft/signalr';
import type { Subscription } from 'rxjs';
import { forkJoin } from 'rxjs';

import { ApiError } from '../../core/api/api-error';
import { CompetitionsApiService } from '../../core/api/competitions-api.service';
import type { CompetitionDetail } from '../../core/api/competitions-api.service';
import { EntriesApiService } from '../../core/api/entries-api.service';
import type { EntryListItem } from '../../core/api/entries-api.service';
import { MonitoringApiService } from '../../core/api/monitoring-api.service';
import type {
  EntryEvaluationsResult,
  TableProgressSummary,
} from '../../core/api/monitoring-api.service';
import { TablesApiService } from '../../core/api/tables-api.service';
import type { TableJudge, TableSummary } from '../../core/api/tables-api.service';
import { CompetitionHubService } from '../../core/realtime/competition-hub.service';
import type {
  EvaluationCompletedEvent,
  JudgeRemovedEvent,
  TableClosedEvent,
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

function toGenericApiError(error: unknown): ApiError {
  return error instanceof ApiError
    ? error
    : new ApiError({ status: 0, title: 'Ha ocurrido un error inesperado.', urn: null });
}

const EVALUATION_STATUSES: Record<string, string> = {
  Submitted: 'Enviada',
  PendingConsensus: 'Pendiente de consenso',
  Confirmed: 'Confirmada',
};

function errorMessage(error: ApiError): string {
  return error.detail ?? error.title;
}

// US9: live organizer monitoring dashboard. Table progress and closed state are updated
// in place from EvaluationCompleted/TableClosed hub notifications (FR-037's "no reload, no
// flicker" requirement) rather than a full refetch — the initial GETs remain the source of
// truth, the hub events are just notifications layered on top per contracts/signalr-hub.md.
//
// The sample drill-down (FR-038 Acceptance Scenario 2) is read-only: every judge's five scores,
// five comments, total, and status, plus the consolidated mean once the table has closed. It
// always fetches fresh via getEntryEvaluations on selection rather than caching TableClosed's
// consolidatedScores payload — simpler, and correctness only depends on one round trip per click.
@Component({
  selector: 'app-competition-monitor',
  imports: [
    RouterLink,
    BpPageShellComponent,
    BpAlertComponent,
    BpBadgeComponent,
    BpButtonComponent,
    BpConfirmDialogComponent,
  ],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <bp-page-shell>
      <a routerLink="/organizer/dashboard" class="page-link">&larr; Competiciones</a>

      @if (loadError(); as message) {
        <bp-alert type="error">{{ message }}</bp-alert>
      }

      @if (!loadError()) {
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
                <span class="table-progress-count"
                  >{{ row.completed }} / {{ row.expected }} ({{ row.percent }}%)</span
                >
              </div>

              @if (orderFixedNote(row.tableId); as note) {
                <p role="status" class="order-fixed-note">{{ note }}</p>
              }

              <ul class="sample-list" [attr.aria-label]="'Muestras de ' + row.name">
                @for (entry of samplesByTable().get(row.tableId) ?? []; track entry.id) {
                  <li>
                    <button
                      type="button"
                      class="sample-action"
                      [attr.data-entry-id]="entry.id"
                      (click)="onSelectSample(entry)"
                    >
                      {{ entry.blindCode }}
                    </button>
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
                <p class="evaluation-status">
                  Estado: {{ evaluationStatusLabel(evaluation.status) }}
                </p>
                <dl>
                  <dt>Aroma</dt>
                  <dd>{{ evaluation.scores.aroma }} — {{ evaluation.comments.aroma }}</dd>
                  <dt>Apariencia</dt>
                  <dd>{{ evaluation.scores.appearance }} — {{ evaluation.comments.appearance }}</dd>
                  <dt>Sabor</dt>
                  <dd>{{ evaluation.scores.flavor }} — {{ evaluation.comments.flavor }}</dd>
                  <dt>Sensación en boca</dt>
                  <dd>{{ evaluation.scores.mouthfeel }} — {{ evaluation.comments.mouthfeel }}</dd>
                  <dt>Impresión general</dt>
                  <dd>{{ evaluation.scores.overall }} — {{ evaluation.comments.overall }}</dd>
                </dl>
                <p class="evaluation-total">Total: {{ evaluation.total }}</p>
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
        display: flex;
        flex-wrap: wrap;
        gap: var(--spacing-2);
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

      .evaluation-audit h3,
      .evaluation-audit dt,
      .evaluation-total {
        font-weight: 700;
      }

      .evaluation-audit dd {
        margin: 0 0 var(--spacing-2);
      }
    `,
  ],
})
export class CompetitionMonitorComponent implements OnInit, OnDestroy {
  private readonly route = inject(ActivatedRoute);
  private readonly competitionsApi = inject(CompetitionsApiService);
  private readonly monitoringApi = inject(MonitoringApiService);
  private readonly entriesApi = inject(EntriesApiService);
  private readonly tablesApi = inject(TablesApiService);
  private readonly hub = inject(CompetitionHubService);

  private readonly competitionId = this.route.snapshot.paramMap.get('id')!;

  private evaluationCompletedSubscription: Subscription | null = null;
  private tableClosedSubscription: Subscription | null = null;
  private tableOrderFixedSubscription: Subscription | null = null;
  private judgeRemovedSubscription: Subscription | null = null;

  protected readonly competition = signal<CompetitionDetail | null>(null);
  protected readonly tableRows = signal<TableProgressSummary[]>([]);
  protected readonly entries = signal<EntryListItem[]>([]);
  protected readonly tables = signal<TableSummary[]>([]);
  protected readonly loadError = signal<string | null>(null);
  protected readonly orderFixedNotes = signal<Map<string, string>>(new Map());

  protected readonly confirmingRemoveJudge = signal<{
    tableId: string;
    tableName: string;
    judgeId: string;
    judgeDisplayName: string;
  } | null>(null);
  protected readonly removingJudge = signal(false);
  protected readonly removeJudgeError = signal<string | null>(null);

  protected readonly selectedEntry = signal<EntryListItem | null>(null);
  protected readonly entryEvaluations = signal<EntryEvaluationsResult | null>(null);
  protected readonly entryEvaluationsLoading = signal(false);
  protected readonly entryEvaluationsError = signal<string | null>(null);

  protected readonly samplesByTable = computed(() => {
    const map = new Map<string, EntryListItem[]>();
    for (const entry of this.entries()) {
      if (!entry.tastingTableId) {
        continue;
      }
      const list = map.get(entry.tastingTableId) ?? [];
      list.push(entry);
      map.set(entry.tastingTableId, list);
    }
    return map;
  });

  protected readonly judgesByTable = computed(() => {
    const map = new Map<string, TableJudge[]>();
    for (const table of this.tables()) {
      map.set(table.id, table.judges);
    }
    return map;
  });

  private hasConnectedBefore = false;

  constructor() {
    this.loadAll();

    // Events are notifications, not the source of truth (contracts/signalr-hub.md) — anything
    // missed while disconnected (a network blip) must be reconciled by re-fetching once the hub
    // reconnects, not left stale until a manual reload. Only re-fetches on a *re*-connect, not the
    // initial one (which loadAll() above already covers).
    effect(() => {
      if (this.hub.state() === HubConnectionState.Connected) {
        if (this.hasConnectedBefore) {
          this.loadAll();
        }
        this.hasConnectedBefore = true;
      }
    });
  }

  ngOnInit(): void {
    void this.connectToHub();
  }

  ngOnDestroy(): void {
    this.evaluationCompletedSubscription?.unsubscribe();
    this.tableClosedSubscription?.unsubscribe();
    this.tableOrderFixedSubscription?.unsubscribe();
    this.judgeRemovedSubscription?.unsubscribe();
    void this.hub.leaveCompetition(this.competitionId).catch(() => {
      // Best-effort: leaving on navigation-away is a courtesy, not a functional requirement.
    });
  }

  protected readonly competitionStateLabel = competitionStateLabel;
  protected readonly tableStateLabel = tableStateLabel;

  protected evaluationStatusLabel(status: string): string {
    return EVALUATION_STATUSES[status] ?? status;
  }

  protected orderFixedNote(tableId: string): string | null {
    return this.orderFixedNotes().get(tableId) ?? null;
  }

  protected onSelectSample(entry: EntryListItem): void {
    this.selectedEntry.set(entry);
    this.entryEvaluations.set(null);
    this.entryEvaluationsError.set(null);
    this.entryEvaluationsLoading.set(true);

    this.monitoringApi.getEntryEvaluations(this.competitionId, entry.id).subscribe({
      next: (result) => {
        this.entryEvaluationsLoading.set(false);
        this.entryEvaluations.set(result);
      },
      error: (error: unknown) => {
        this.entryEvaluationsLoading.set(false);
        this.entryEvaluationsError.set(errorMessage(toGenericApiError(error)));
      },
    });
  }

  protected onCloseDrillDown(): void {
    this.selectedEntry.set(null);
    this.entryEvaluations.set(null);
    this.entryEvaluationsError.set(null);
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
        this.tables.update((tables) =>
          tables.map((row) => (row.id === updated.id ? updated : row)),
        );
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
            next: (tables) => this.tables.set(tables),
          });
          return;
        }
        this.removeJudgeError.set(errorMessage(toGenericApiError(error)));
      },
    });
  }

  private loadAll(): void {
    this.loadError.set(null);
    forkJoin({
      competition: this.competitionsApi.getById(this.competitionId),
      progress: this.monitoringApi.getProgress(this.competitionId),
      entries: this.entriesApi.getEntries(this.competitionId),
      tables: this.tablesApi.getTables(this.competitionId),
    }).subscribe({
      next: ({ competition, progress, entries, tables }) => {
        this.competition.set(competition);
        this.tableRows.set(progress);
        this.entries.set(entries);
        this.tables.set(tables);
      },
      error: (error: unknown) => this.loadError.set(errorMessage(toGenericApiError(error))),
    });
  }

  private async connectToHub(): Promise<void> {
    try {
      await this.hub.start();
      await this.hub.joinCompetitionAsOrganizer(this.competitionId);
      this.evaluationCompletedSubscription = this.hub
        .on('EvaluationCompleted')
        .subscribe((event) => this.applyEvaluationCompleted(event));
      this.tableClosedSubscription = this.hub
        .on('TableClosed')
        .subscribe((event) => this.applyTableClosed(event));
      this.tableOrderFixedSubscription = this.hub
        .on('TableOrderFixed')
        .subscribe((event) => this.applyTableOrderFixed(event));
      this.judgeRemovedSubscription = this.hub
        .on('JudgeRemoved')
        .subscribe((event) => this.applyJudgeRemoved(event));
    } catch {
      // Realtime is a best-effort notification channel (contracts/signalr-hub.md): the dashboard
      // stays fully functional over REST without it — an organizer just won't see live progress
      // and will need to reload to pick up changes made elsewhere.
    }
  }

  private applyEvaluationCompleted(event: EvaluationCompletedEvent): void {
    this.tableRows.update((rows) =>
      rows.map((row) => (row.tableId === event.tableId ? { ...row, ...event.tableProgress } : row)),
    );
  }

  private applyTableClosed(event: TableClosedEvent): void {
    this.tableRows.update((rows) =>
      rows.map((row) => (row.tableId === event.tableId ? { ...row, state: 'Closed' } : row)),
    );
  }

  private applyJudgeRemoved(event: JudgeRemovedEvent): void {
    this.tables.update((tables) =>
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
