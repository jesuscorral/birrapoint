import type { CdkDragDrop } from '@angular/cdk/drag-drop';
import { CdkDrag, CdkDragHandle, CdkDropList, moveItemInArray } from '@angular/cdk/drag-drop';
import type { OnDestroy, OnInit } from '@angular/core';
import {
  ChangeDetectionStrategy,
  Component,
  computed,
  effect,
  inject,
  signal,
  untracked,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { HubConnectionState } from '@microsoft/signalr';
import type { Subscription } from 'rxjs';
import { catchError, filter, forkJoin, merge, of, Subject, switchMap } from 'rxjs';

import { ApiError } from '../../core/api/api-error';
import { SyncService } from '../../core/offline/sync.service';
import { CompetitionHubService } from '../../core/realtime/competition-hub.service';
import type {
  DiscrepancyRaisedEvent,
  DiscrepancyResolvedEvent,
  JudgeRemovedEvent,
  TableClosedEvent,
  TableOrderFixedEvent,
  TableProgressChangedEvent,
} from '../../core/realtime/competition-hub.events';
import { BpPageShellComponent } from '../../core/layout/bp-page-shell/bp-page-shell.component';
import { PAGE_STYLES } from '../../core/layout/bp-page-shell/page.styles';
import {
  BpAlertComponent,
  BpBadgeComponent,
  BpButtonComponent,
  BpConfirmDialogComponent,
} from '../../shared/components';
import { DiscrepancyApiService } from '../discrepancy/discrepancy-api.service';
import { TastingOrderApiService } from './tasting-order-api.service';
import type {
  CloseBlocker,
  CloseReadiness,
  JudgeSample,
  JudgeTableMember,
  JudgeTableSummary,
} from './tasting-order-api.service';

function toGenericApiError(error: unknown): ApiError {
  return error instanceof ApiError
    ? error
    : new ApiError({ status: 0, title: 'Ha ocurrido un error inesperado.', urn: null });
}

function errorMessage(error: ApiError): string {
  return error.detail ?? error.title;
}

function describeCloseBlocker({ code, blindCodes }: CloseBlocker): string {
  switch (code) {
    case 'evaluations-incomplete':
      return `faltan evaluaciones de ${blindCodes.join(', ')}`;
    case 'order-not-fixed':
      return 'el orden de cata no está fijado';
    case 'discrepancy-open':
      return `discrepancias sin resolver en ${blindCodes.join(', ')}`;
    case 'table-closed':
      return 'ya está cerrada';
  }
}

function swap<T>(items: T[], a: number, b: number): T[] {
  const next = [...items];
  [next[a], next[b]] = [next[b], next[a]];
  return next;
}

// US6: blind per-table sample/tasting-order view. Only ever renders blindCode/styleCode/
// styleName/abvPercent from JudgeSample — the BR-01/FR-019 anonymity boundary — never any entrant
// field. Session 2026-09-20: added abvPercent per sample, and a read-only "other judges at this
// table" section (GET /me/tables/{tableId}/judges) — purely informational, no editing capability
// hangs off either judge's own row here.
//
// Reordering: while the order isn't fixed, samples can be reordered via CDK drag-and-drop
// (`cdkDragHandle`-restricted, not the whole row) or the Move up/down buttons — FR-020's
// keyboard-accessible equivalent, built alongside the drag gesture rather than after it.
// Unlike the judge/beer tokens on the table board (where the whole draggable element IS the only interactive
// target, so a pointer-movement threshold cleanly disambiguates a click-to-open from a
// drag-start), each row here already has two independent interactive buttons nested inside it —
// `cdkDragHandle` restricts the drag surface to a dedicated handle so button clicks are never in
// contention with drag detection in the first place, rather than resolved heuristically.
//
// Fixing: a one-shot, irreversible action gated by an explicit confirm step. Once fixed (locally,
// or via a live `TableOrderFixed` hub notification for another judge fixing it while this table is
// open), the list becomes read-only and shows who fixed it.
@Component({
  selector: 'app-judge-table-order',
  imports: [
    RouterLink,
    CdkDropList,
    CdkDrag,
    CdkDragHandle,
    BpPageShellComponent,
    BpAlertComponent,
    BpBadgeComponent,
    BpButtonComponent,
    BpConfirmDialogComponent,
  ],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <bp-page-shell homeLink="/judge/tables">
      <a routerLink="/judge/tables" class="page-link">&larr; Mis mesas</a>
      <h1>{{ tableName() }}</h1>

      @if (loadError(); as message) {
        <bp-alert type="error">{{ message }}</bp-alert>
      }

      @if (!loadError()) {
        @if (openDiscrepancyCount() > 0) {
          <p role="status" class="discrepancy-banner">
            {{ openDiscrepancyCount() }} discrepancia{{
              openDiscrepancyCount() === 1 ? '' : 's'
            }}
            abierta{{ openDiscrepancyCount() === 1 ? '' : 's' }} en esta mesa.
            <a [routerLink]="['/judge', 'tables', tableId, 'discrepancies']">Resolver ahora</a>
          </p>
        }

        @if (otherJudges().length > 0) {
          <section class="table-mates card" aria-label="Otros jueces de esta mesa">
            <h2>Otros jueces de esta mesa</h2>
            <ul>
              @for (member of otherJudges(); track $index) {
                <li>
                  {{ member.displayName }}
                  @if (member.bjcpRank) {
                    <span class="table-mate-rank">({{ member.bjcpRank }})</span>
                  }
                </li>
              }
            </ul>
          </section>
        }

        @if (tableClosed()) {
          <p role="status" class="order-status order-status--closed">
            Mesa cerrada. Las puntuaciones han quedado bloqueadas de forma permanente.
          </p>
        } @else if (orderFixed()) {
          <p role="status" class="order-status order-status--fixed">
            Orden fijado{{ fixedByDisplayName() ? ' por ' + fixedByDisplayName() : '' }}.
          </p>
        } @else if (samples().length > 0) {
          <p class="order-status">
            Arrastra para reordenar, o usa los botones de subir/bajar. Fijar el orden es permanente.
          </p>
        }

        @if (fixError(); as message) {
          <bp-alert type="error">{{ message }}</bp-alert>
        }

        @if (loading()) {
          <p role="status">Cargando…</p>
        } @else if (samples().length === 0) {
          <p>Todavía no hay cervezas asignadas a esta mesa.</p>
        } @else {
          <ol
            class="sample-order-list"
            aria-label="Orden de cata"
            cdkDropList
            [cdkDropListDisabled]="orderFixed()"
            (cdkDropListDropped)="onDrop($event)"
          >
            @for (sample of samples(); track sample.beerEntryId; let i = $index) {
              <li class="sample-row" cdkDrag [cdkDragDisabled]="orderFixed()">
                @if (!orderFixed()) {
                  <span class="drag-handle" cdkDragHandle aria-hidden="true">&#10021;</span>
                }
                <span class="sample-position">{{ i + 1 }}</span>
                <div class="sample-info">
                  <span class="sample-blind-code">{{ sample.blindCode }}</span>
                  <span class="sample-style">{{ sample.styleName }} ({{ sample.styleCode }})</span>
                  <span class="sample-abv">{{ sample.abvPercent }}% ABV</span>
                </div>

                @if (orderFixed()) {
                  <span class="sample-evaluation-status">
                    @switch (sample.evaluationStatus) {
                      @case ('Submitted') {
                        <bp-badge class="badge--done" tone="success">Enviada</bp-badge>
                      }
                      @case ('PendingConsensus') {
                        <bp-badge class="badge--pending-consensus" tone="danger"
                          >Pendiente de consenso</bp-badge
                        >
                      }
                      @default {
                        @if (sample.beerEntryId === firstReachableEntryId()) {
                          <a
                            [routerLink]="[
                              '/judge',
                              'tables',
                              tableId,
                              'samples',
                              sample.beerEntryId,
                            ]"
                            class="evaluate-action"
                          >
                            Evaluar
                          </a>
                        } @else {
                          <bp-badge class="badge--locked">Bloqueada</bp-badge>
                        }
                      }
                    }
                  </span>
                }

                @if (!orderFixed()) {
                  <span class="sample-move-controls">
                    <bp-button
                      label="↑"
                      variant="secondary"
                      [ariaLabel]="'Subir ' + sample.blindCode"
                      [disabled]="!canMoveUp(i)"
                      (clicked)="onMoveUp(i)"
                    />
                    <bp-button
                      label="↓"
                      variant="secondary"
                      [ariaLabel]="'Bajar ' + sample.blindCode"
                      [disabled]="!canMoveDown(i)"
                      (clicked)="onMoveDown(i)"
                    />
                  </span>
                }
              </li>
            }
          </ol>

          @if (!orderFixed()) {
            <bp-button label="Fijar orden" [disabled]="fixing()" (clicked)="onRequestFix()" />
          }

          @if (!tableClosed()) {
            <div class="close-table">
              <!-- aria-disabled, not disabled: the button must keep focus and clicks to explain itself. -->
              <bp-button
                label="Cerrar mesa"
                [disabled]="closing()"
                [ariaDisabled]="!canCloseTable()"
                (clicked)="onRequestClose()"
              />
              @if (closeMessage(); as message) {
                <bp-alert type="error">
                  {{ message.text }}
                  @if (message.discrepancy) {
                    <a [routerLink]="['/judge', 'tables', tableId, 'discrepancies']">
                      Resolver discrepancias
                    </a>
                  }
                </bp-alert>
              }
            </div>
          }
        }
      }

      @if (confirmingFix()) {
        <bp-confirm-dialog
          heading="Confirmar fijar orden de cata"
          message="Esto bloquea el orden de cata para todos los jueces de esta mesa y no se puede deshacer. ¿Continuar?"
          confirmLabel="Confirmar fijar orden"
          [busy]="fixing()"
          (confirmed)="onConfirmFix()"
          (cancelled)="onCancelFixConfirm()"
        />
      }

      @if (confirmingClose()) {
        <bp-confirm-dialog
          heading="Confirmar cierre de mesa"
          message="Esto bloquea la mesa y sus puntuaciones de forma permanente para todos los jueces y no se puede deshacer. ¿Continuar?"
          confirmLabel="Confirmar cierre de mesa"
          [busy]="closing()"
          (confirmed)="onConfirmClose()"
          (cancelled)="onCancelCloseConfirm()"
        />
      }
    </bp-page-shell>
  `,
  styles: [
    PAGE_STYLES,
    `
      .discrepancy-banner {
        background: var(--color-bp-danger-50);
        color: var(--color-bp-danger-800);
        border: 1px solid var(--color-bp-danger-200);
        padding: var(--spacing-3) var(--spacing-4);
        border-radius: var(--radius-md);
        font-weight: 600;
      }

      .discrepancy-banner a,
      .close-table a {
        display: inline-flex;
        align-items: center;
        min-height: 44px;
        font-weight: 600;
        text-decoration: underline;
      }

      .table-mates {
        margin: var(--spacing-4) 0;
      }

      .table-mates h2 {
        font-size: 1rem;
        margin-bottom: var(--spacing-2);
      }

      .table-mates ul {
        list-style: none;
        margin: 0;
        padding: 0;
        display: flex;
        flex-direction: column;
        gap: var(--spacing-1);
      }

      .table-mate-rank {
        color: var(--color-bp-text-muted);
        font-size: 0.875rem;
      }

      .order-status {
        margin: var(--spacing-3) 0;
        color: var(--color-bp-text-muted);
      }

      .order-status--fixed {
        color: var(--color-bp-exito-800);
        font-weight: 600;
      }

      .order-status--closed {
        color: var(--color-bp-info-800);
        font-weight: 600;
      }

      .sample-order-list {
        list-style: none;
        margin: var(--spacing-4) 0;
        padding: 0;
        display: flex;
        flex-direction: column;
        gap: var(--spacing-2);
      }

      .sample-row {
        display: flex;
        flex-wrap: wrap;
        align-items: center;
        gap: var(--spacing-3);
        padding: var(--spacing-3) var(--spacing-4);
        border: 1px solid var(--color-bp-border);
        border-radius: var(--radius-lg);
        background: var(--color-bp-surface);
      }

      .drag-handle {
        display: inline-flex;
        align-items: center;
        justify-content: center;
        min-width: 44px;
        min-height: 44px;
        margin-left: calc(-1 * var(--spacing-3));
        cursor: grab;
        color: var(--color-bp-text-muted);
      }

      .sample-position {
        font-weight: 700;
        min-width: 1.5rem;
        color: var(--color-bp-cobre-700);
      }

      /* Below this width the buttons go to their own line instead of squeezing the style name. */
      .sample-info {
        flex: 1 1 8rem;
        min-width: 0;
        display: flex;
        flex-wrap: wrap;
        align-items: baseline;
        gap: 0 var(--spacing-3);
      }

      .sample-blind-code {
        font-weight: 700;
        color: var(--color-bp-text);
      }

      .sample-abv {
        color: var(--color-bp-text-muted);
        font-size: 0.875rem;
      }

      .sample-move-controls {
        margin-left: auto;
        display: flex;
        gap: var(--spacing-2);
      }

      .sample-evaluation-status {
        margin-left: auto;
      }

      .evaluate-action {
        display: inline-flex;
        align-items: center;
        min-height: 44px;
        padding: 0 var(--spacing-5);
        border-radius: var(--radius-md);
        background: var(--color-bp-cobre-600);
        color: var(--color-bp-text-on-action);
        text-decoration: none;
        font-weight: 600;
      }

      .evaluate-action:hover {
        background: var(--color-bp-cobre-700);
      }

      .evaluate-action:focus-visible {
        outline: 2px solid var(--color-bp-cobre-700);
        outline-offset: 2px;
      }

      .close-table {
        display: flex;
        flex-direction: column;
        align-items: flex-start;
        gap: var(--spacing-3);
        margin-top: var(--spacing-4);
      }
    `,
  ],
})
export class JudgeTableOrderComponent implements OnInit, OnDestroy {
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  private readonly api = inject(TastingOrderApiService);
  private readonly discrepancyApi = inject(DiscrepancyApiService);
  private readonly hub = inject(CompetitionHubService);
  private readonly syncService = inject(SyncService);

  protected readonly tableId = this.route.snapshot.paramMap.get('tableId')!;
  private hubSubscription: Subscription | null = null;
  private tableClosedSubscription: Subscription | null = null;
  private tableProgressSubscription: Subscription | null = null;
  private discrepancySubscription: Subscription | null = null;
  private judgeRemovedSubscription: Subscription | null = null;

  protected readonly tableSummary = signal<JudgeTableSummary | null>(null);
  protected readonly samples = signal<JudgeSample[]>([]);
  protected readonly otherJudges = signal<JudgeTableMember[]>([]);
  protected readonly orderFixed = signal(false);
  protected readonly fixedByDisplayName = signal<string | null>(null);
  protected readonly loadError = signal<string | null>(null);
  protected readonly loading = signal(true);
  protected readonly openDiscrepancyCount = signal(0);

  protected readonly confirmingFix = signal(false);
  protected readonly fixing = signal(false);
  protected readonly fixError = signal<string | null>(null);

  // Seeded from the initial GET /me/tables load and flipped on this judge's own successful close,
  // a 409 table-closed race (someone else closed it first), or a live TableClosed hub event — see
  // handleCloseError()/applyTableClosedEvent() below. Not purely derived from `samples()` because
  // it must also reflect a table that was *already* closed before this judge ever opened it.
  protected readonly tableClosed = signal(false);
  protected readonly confirmingClose = signal(false);
  protected readonly closing = signal(false);
  protected readonly closeError = signal<string | null>(null);
  protected readonly closeErrorDiscrepancy = signal(false);

  protected readonly tableName = computed(() => this.tableSummary()?.name ?? 'Mesa');

  // FR-178: the server decides with the rules of the close command, because it is the only one that
  // knows the other judges' progress. Null until loaded, or when it could not be.
  private readonly closeReadiness = signal<CloseReadiness | null>(null);
  private readonly closeReadinessFailed = signal(false);
  private readonly closeReasonsRequested = signal(false);
  private readonly closeReadinessRequests = new Subject<void>();

  protected readonly canCloseTable = computed(() => this.closeReadiness()?.canClose ?? false);

  protected readonly closeMessage = computed(() => {
    const error = this.closeError();
    if (error) {
      return { text: error, discrepancy: this.closeErrorDiscrepancy() };
    }
    if (!this.closeReasonsRequested() || this.canCloseTable()) {
      return null;
    }
    const readiness = this.closeReadiness();
    if (!readiness) {
      if (!this.closeReadinessFailed()) {
        return null;
      }
      return {
        text: 'No se ha podido comprobar si la mesa se puede cerrar. Inténtalo de nuevo.',
        discrepancy: false,
      };
    }
    return {
      text: `No se puede cerrar la mesa: ${readiness.reasons.map(describeCloseBlocker).join('; ')}.`,
      discrepancy: readiness.reasons.some((reason) => reason.code === 'discrepancy-open'),
    };
  });

  // FR-022 strict sequencing, once the order is fixed: the only sample a judge may *start*
  // evaluating right now is the first one (in the fixed order) still NotStarted. `samples()`
  // already reflects that order directly (both before and after fixing — the drag/move handlers
  // above mutate it in place, and the fix/hub-event paths replace it with the server's own
  // ordering) — no separate re-sort by sequenceOrder is needed here.
  protected readonly firstReachableEntryId = computed(
    () =>
      this.samples().find((sample) => sample.evaluationStatus === 'NotStarted')?.beerEntryId ??
      null,
  );

  constructor() {
    this.loadAll();
    this.watchCloseReadiness();
    this.refreshCloseReadiness();

    // Events sent while the connection was down are lost, so ask again once it is back.
    let reconnecting = false;
    effect(() => {
      const state = this.hub.state();
      if (reconnecting && state === HubConnectionState.Connected) {
        untracked(() => this.onTableProgress());
      }
      reconnecting = state === HubConnectionState.Reconnecting;
    });
  }

  ngOnInit(): void {
    void this.connectToHub();
  }

  ngOnDestroy(): void {
    this.hubSubscription?.unsubscribe();
    this.tableClosedSubscription?.unsubscribe();
    this.tableProgressSubscription?.unsubscribe();
    this.discrepancySubscription?.unsubscribe();
    this.judgeRemovedSubscription?.unsubscribe();
    void this.hub.leaveTable(this.tableId).catch(() => {
      // Best-effort: leaving on navigation-away is a courtesy, not a functional requirement.
    });
  }

  protected onDrop(event: CdkDragDrop<unknown>): void {
    if (this.orderFixed() || event.previousIndex === event.currentIndex) {
      return;
    }
    this.samples.update((current) => {
      const next = [...current];
      moveItemInArray(next, event.previousIndex, event.currentIndex);
      return next;
    });
  }

  protected canMoveUp(index: number): boolean {
    return !this.orderFixed() && index > 0;
  }

  protected canMoveDown(index: number): boolean {
    return !this.orderFixed() && index < this.samples().length - 1;
  }

  protected onMoveUp(index: number): void {
    if (!this.canMoveUp(index)) {
      return;
    }
    this.samples.update((current) => swap(current, index, index - 1));
  }

  protected onMoveDown(index: number): void {
    if (!this.canMoveDown(index)) {
      return;
    }
    this.samples.update((current) => swap(current, index, index + 1));
  }

  protected onRequestFix(): void {
    this.fixError.set(null);
    this.confirmingFix.set(true);
  }

  protected onCancelFixConfirm(): void {
    this.confirmingFix.set(false);
  }

  protected onConfirmFix(): void {
    if (this.fixing()) {
      return;
    }
    this.fixing.set(true);
    this.fixError.set(null);

    const orderedBeerEntryIds = this.samples().map((sample) => sample.beerEntryId);
    this.api.fixOrder(this.tableId, orderedBeerEntryIds).subscribe({
      next: (samples) => {
        this.fixing.set(false);
        this.confirmingFix.set(false);
        this.samples.set(samples);
        this.orderFixed.set(true);
        this.refreshFixedBy();
        this.refreshCloseReadiness();
      },
      error: (error: unknown) => {
        this.fixing.set(false);
        this.confirmingFix.set(false);
        this.handleFixError(error);
      },
    });
  }

  protected onRequestClose(): void {
    this.closeError.set(null);
    if (!this.canCloseTable()) {
      this.closeReasonsRequested.set(true);
      this.refreshCloseReadiness();
      return;
    }
    this.confirmingClose.set(true);
  }

  protected onCancelCloseConfirm(): void {
    this.confirmingClose.set(false);
  }

  protected onConfirmClose(): void {
    if (this.closing()) {
      return;
    }
    this.closing.set(true);
    this.closeError.set(null);

    this.api.closeTable(this.tableId).subscribe({
      next: () => {
        this.closing.set(false);
        this.confirmingClose.set(false);
        this.tableClosed.set(true);
      },
      error: (error: unknown) => {
        this.closing.set(false);
        this.confirmingClose.set(false);
        this.handleCloseError(error);
      },
    });
  }

  // The state behind the close reasons changed: a message about the previous state is stale.
  private onTableProgress(): void {
    this.closeError.set(null);
    this.refreshCloseReadiness();
  }

  private refreshCloseReadiness(): void {
    this.closeReadinessRequests.next();
  }

  // The latest request wins: an older response arriving last must not overwrite a newer state.
  private watchCloseReadiness(): void {
    this.closeReadinessRequests
      .pipe(
        // Errors are handled per request, so a failure does not end the stream.
        switchMap(() => this.api.getCloseReadiness(this.tableId).pipe(catchError(() => of(null)))),
        takeUntilDestroyed(),
      )
      .subscribe((readiness) => {
        this.closeReadiness.set(readiness);
        this.closeReadinessFailed.set(readiness === null);
        if (readiness?.canClose) {
          this.closeReasonsRequested.set(false);
        }
      });
  }

  private async connectToHub(): Promise<void> {
    try {
      await this.hub.start();
      await this.hub.joinTable(this.tableId);
      this.hubSubscription = this.hub
        .on('TableOrderFixed')
        .pipe(filter((event) => event.tableId === this.tableId))
        .subscribe((event) => {
          this.applyOrderFixedEvent(event);
          this.onTableProgress();
        });
      this.tableProgressSubscription = this.hub
        .on('TableProgressChanged')
        .pipe(filter((event: TableProgressChangedEvent) => event.tableId === this.tableId))
        .subscribe(() => this.onTableProgress());
      this.tableClosedSubscription = this.hub
        .on('TableClosed')
        .pipe(filter((event: TableClosedEvent) => event.tableId === this.tableId))
        .subscribe(() => this.tableClosed.set(true));
      this.discrepancySubscription = merge(
        this.hub
          .on('DiscrepancyRaised')
          .pipe(filter((event: DiscrepancyRaisedEvent) => event.tableId === this.tableId)),
        this.hub
          .on('DiscrepancyResolved')
          .pipe(filter((event: DiscrepancyResolvedEvent) => event.tableId === this.tableId)),
      ).subscribe(() => {
        this.refreshDiscrepancyCount();
        this.onTableProgress();
      });
      this.judgeRemovedSubscription = this.hub
        .on('JudgeRemoved')
        .pipe(filter((event: JudgeRemovedEvent) => event.tableId === this.tableId))
        .subscribe(() => this.handleJudgeRemovedEvent());
      // FR-179: a change made before the group was joined and subscribed raised no event here.
      this.refreshCloseReadiness();
    } catch {
      // Realtime is a best-effort notification channel (contracts/signalr-hub.md): the samples
      // view stays fully functional over REST without it — a judge just won't see another
      // judge's fix (or close) live and will pick it up on next load instead.
    }
  }

  private loadAll(): void {
    this.loadError.set(null);
    this.loading.set(true);
    forkJoin({
      tables: this.api.getMyTables(),
      samples: this.api.getTableSamples(this.tableId),
      // Best-effort: this section is purely informational (Session 2026-09-20), so a failure here
      // must not blank the whole judging screen — fall back to an empty list instead.
      otherJudges: this.api.getTableJudges(this.tableId).pipe(catchError(() => of([]))),
      discrepancies: this.discrepancyApi.getDiscrepancies(this.tableId),
    }).subscribe({
      next: ({ tables, samples, otherJudges, discrepancies }) => {
        const summary = tables.find((table) => table.tableId === this.tableId) ?? null;
        this.tableSummary.set(summary);
        this.samples.set(samples);
        this.otherJudges.set(otherJudges);
        this.orderFixed.set(summary?.orderFixed ?? false);
        this.fixedByDisplayName.set(summary?.orderFixedBy ?? null);
        this.tableClosed.set(summary?.tableState === 'Closed');
        this.openDiscrepancyCount.set(discrepancies.length);
        this.loading.set(false);
      },
      error: (error: unknown) => {
        this.loadError.set(errorMessage(toGenericApiError(error)));
        this.loading.set(false);
      },
    });
  }

  // On a live DiscrepancyRaised/DiscrepancyResolved event: re-fetch rather than derive the count
  // from the event payload — same "events are notifications, not the source of truth" convention
  // as everywhere else in this component.
  private refreshDiscrepancyCount(): void {
    this.discrepancyApi.getDiscrepancies(this.tableId).subscribe({
      next: (discrepancies) => this.openDiscrepancyCount.set(discrepancies.length),
      error: () => {
        // Best-effort: a failure here only leaves the banner's count stale until next load.
      },
    });
  }

  // Refetches, rather than assumes, who fixed the order — mirrors table-management's "refetch
  // for full correctness" convention: the live TableOrderFixed hub event already carries
  // fixedByDisplayName for free when the connection is up, but this call keeps the label correct
  // even if the realtime channel is degraded or unavailable at the moment of this judge's own fix.
  private refreshFixedBy(): void {
    this.api.getMyTables().subscribe({
      next: (tables) => {
        const summary = tables.find((table) => table.tableId === this.tableId) ?? null;
        this.tableSummary.set(summary);
        this.fixedByDisplayName.set(summary?.orderFixedBy ?? null);
      },
      error: () => {
        // Best-effort: the order is already locked (authoritative from the fixOrder response
        // above) — a failure here only leaves the "fixed by" label blank, not a functional issue.
      },
    });
  }

  private applyOrderFixedEvent(event: TableOrderFixedEvent): void {
    const sequenceByEntryId = new Map(
      event.orderedSamples.map((sample) => [sample.beerEntryId, sample.sequenceOrder]),
    );
    this.samples.update((current) =>
      [...current]
        .map((sample) => ({
          ...sample,
          sequenceOrder: sequenceByEntryId.get(sample.beerEntryId) ?? sample.sequenceOrder,
        }))
        .sort(
          (a, b) =>
            (a.sequenceOrder ?? Number.MAX_SAFE_INTEGER) -
            (b.sequenceOrder ?? Number.MAX_SAFE_INTEGER),
        ),
    );
    this.orderFixed.set(true);
    this.fixedByDisplayName.set(event.fixedByDisplayName);
    this.confirmingFix.set(false);
    this.fixError.set(null);
  }

  private handleFixError(error: unknown): void {
    const apiError = toGenericApiError(error);

    if (apiError.urn === 'urn:birrapoint:order-already-fixed') {
      const fixedBy = (apiError.extensions['fixedBy'] as string | null | undefined) ?? null;
      this.fixError.set(
        fixedBy ? `El orden ya ha sido fijado por ${fixedBy}.` : 'El orden ya ha sido fijado.',
      );
      this.orderFixed.set(true);
      this.fixedByDisplayName.set(fixedBy);
      // We lost the race: reconcile the local order against whatever was actually fixed rather
      // than leaving the pre-race local reordering on screen.
      this.api.getTableSamples(this.tableId).subscribe({
        next: (samples) => this.samples.set(samples),
        error: () => {
          // Best-effort reconciliation: the order is locked either way; a failure here only
          // means the locally-visible order may briefly differ from the server's until reload.
        },
      });
      return;
    }

    if (apiError.urn === 'urn:birrapoint:invalid-state-transition') {
      this.fixError.set('Esta mesa todavía no está abierta para fijar el orden.');
      return;
    }

    this.fixError.set(errorMessage(apiError));
  }

  private handleCloseError(error: unknown): void {
    const apiError = toGenericApiError(error);
    this.closeErrorDiscrepancy.set(false);
    this.refreshCloseReadiness();

    if (apiError.urn === 'urn:birrapoint:table-closed') {
      // We lost the race: someone else at this table closed it first. That's the outcome this
      // judge wanted too, just not via their own click — treat it as success, not an error.
      this.tableClosed.set(true);
      return;
    }

    if (apiError.urn === 'urn:birrapoint:evaluations-incomplete') {
      const missing = (apiError.extensions['missing'] as string[] | undefined) ?? [];
      this.closeError.set(`Todavía queda por evaluar: ${missing.join(', ')}.`);
      return;
    }

    if (apiError.urn === 'urn:birrapoint:discrepancy-open') {
      const blindCodes = (apiError.extensions['blindCodes'] as string[] | undefined) ?? [];
      this.closeError.set(`Discrepancias sin resolver en: ${blindCodes.join(', ')}.`);
      this.closeErrorDiscrepancy.set(true);
      return;
    }

    this.closeError.set(errorMessage(apiError));
  }

  // US12: a JudgeRemoved event for this table doesn't say whether it was *this* judge — the
  // anonymity-driven judge-facing DTOs never carry this session's own judgeId (BR-01/FR-019
  // adjacent), so there's nothing to compare the event's judgeId against. Instead, re-verify this
  // session's own membership: once RemovedAt is set server-side, every judge-workspace endpoint for
  // that judge/table starts 404ing (a pre-existing membership guard) — if that happens now, it was
  // this judge; otherwise it was someone else at the same table and this session is unaffected.
  private handleJudgeRemovedEvent(): void {
    this.api.getTableSamples(this.tableId).subscribe({
      next: () => {
        // Still a member — the removed judge was someone else at this table. Refresh the
        // informational tablemates list so it drops the judge who just left.
        this.refreshOtherJudges();
        this.onTableProgress();
      },
      error: (error: unknown) => {
        if (toGenericApiError(error).status === 404) {
          void this.handleEjected();
        }
      },
    });
  }

  private refreshOtherJudges(): void {
    this.api
      .getTableJudges(this.tableId)
      .pipe(catchError(() => of(this.otherJudges())))
      .subscribe((members) => this.otherJudges.set(members));
  }

  private async handleEjected(): Promise<void> {
    // Fire-and-forget the purge from this judge's own perspective: navigation away must not wait
    // on it, and a failure here only leaves the stale row for the next lazy-discovery 404 purge
    // in SyncService's background replay to clean up instead.
    void this.syncService.rejectOutboxForTable(this.tableId).catch(() => {
      // Best-effort: see comment above.
    });
    await this.router.navigate(['/judge', 'tables'], {
      state: { ejected: true, tableName: this.tableName() },
    });
  }
}
