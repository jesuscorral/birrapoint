import type { OnDestroy, OnInit } from '@angular/core';
import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { ActivatedRoute, RouterLink } from '@angular/router';
import type { Subscription } from 'rxjs';

import { errorMessage } from '../../core/api/error-messages';
import { DispatchApiService } from '../../core/api/dispatch-api.service';
import type { DispatchStatusRow } from '../../core/api/dispatch-api.service';
import { CompetitionHubService } from '../../core/realtime/competition-hub.service';
import type { DispatchProgressEvent } from '../../core/realtime/competition-hub.events';
import type { BadgeTone } from '../../shared/components/bp-badge/bp-badge.component';
import { BpPageShellComponent } from '../../core/layout/bp-page-shell/bp-page-shell.component';
import { PAGE_STYLES } from '../../core/layout/bp-page-shell/page.styles';
import { BpAlertComponent, BpBadgeComponent, BpButtonComponent } from '../../shared/components';
import { downloadBlob } from '../../shared/download-blob';

const JOB_TYPE_LABEL: Record<string, string> = {
  GeneratePdfs: 'Creando los PDF',
  BundleZip: 'Creando el ZIP',
  SendResultEmail: 'Enviando correos',
};

const STATUSES: Record<string, { label: string; tone: BadgeTone }> = {
  Pending: { label: 'Pendiente', tone: 'warning' },
  Running: { label: 'En curso', tone: 'info' },
  Completed: { label: 'Completado', tone: 'success' },
  Failed: { label: 'Fallido', tone: 'danger' },
};

function statusLabel(status: string): string {
  return STATUSES[status]?.label ?? status;
}

// The technical detail of a failed email goes below this sentence, marked as English (FR-377).
function failureLabel(status: string): string {
  return status === 'Failed' ? 'No se ha podido enviar el correo.' : 'Un intento anterior falló.';
}

// US10: post-Finalized results & dispatch screen. There is no cheap standalone "is the ZIP
// ready" check in the contract (contracts/rest-api.md GET .../results/archive is the readiness
// check *and* the download in one call, returning the full blob body either way) — probing it on
// load would mean eagerly fetching a potentially large archive just to find out. Readiness is
// therefore driven by two signals instead: the live DispatchProgress BundleZip/Completed event
// (exact, but only observed while this page is open during the pipeline), and — for a page loaded
// after the pipeline already finished, with no live event to catch — a fallback proxy: every
// participant's email reaching a terminal status (Completed/Failed) implies BundleZip already ran,
// since the pipeline is strictly GeneratePdfs -> BundleZip -> SendResultEmail. This proxy
// is conservative (the ZIP may in fact be ready earlier, mid-email-sending) but never wrong in the
// unsafe direction. The archive endpoint itself is only ever called on an explicit user click.
@Component({
  selector: 'app-results-dispatch',
  imports: [
    RouterLink,
    BpPageShellComponent,
    BpAlertComponent,
    BpBadgeComponent,
    BpButtonComponent,
  ],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <bp-page-shell>
      <a [routerLink]="['/organizer', 'competitions', competitionId, 'monitor']" class="page-link"
        >&larr; Seguimiento</a
      >

      <h1>Resultados y envío</h1>

      @if (loadError(); as message) {
        <bp-alert type="error">{{ message }}</bp-alert>
      }
      @if (retryError(); as message) {
        <bp-alert type="error">{{ message }}</bp-alert>
      }

      @if (pipelineStageLabel(); as label) {
        <div role="status" class="pipeline-stage">
          {{ label }}
          @if (pipelineEvent()?.detail; as detail) {
            <span class="technical-detail" lang="en">{{ detail }}</span>
          }
        </div>
      }

      <div class="archive-actions">
        <bp-button
          label="Descargar resultados (ZIP)"
          [disabled]="!archiveReady() || downloading()"
          (clicked)="onDownload()"
        />
        <bp-button label="Actualizar estado" variant="secondary" (clicked)="onRefresh()" />
        @if (archiveNotReadyMessage(); as message) {
          <p role="status">{{ message }}</p>
        }
      </div>

      @if (!loadError()) {
        @if (failedParticipantIds().length > 1) {
          <bp-button
            label="Reintentar todos los fallidos"
            variant="secondary"
            [disabled]="retryingAll()"
            (clicked)="onRetryAllFailed()"
          />
        }

        <div class="dispatch-scroll card">
          <table class="dispatch-table">
            <thead>
              <tr>
                <th scope="col">Correo</th>
                <th scope="col">Estado</th>
                <th scope="col">Intentos</th>
                <th scope="col">Último error</th>
                <th scope="col">Acción</th>
              </tr>
            </thead>
            <tbody>
              @for (row of rows(); track row.participantId) {
                <tr [attr.data-participant-id]="row.participantId">
                  <td>{{ row.email }}</td>
                  <td>
                    <span class="badge"
                      ><bp-badge [tone]="statusTone(row.status)">{{
                        statusLabel(row.status)
                      }}</bp-badge></span
                    >
                  </td>
                  <td>{{ row.attempts }}</td>
                  <td>
                    @if (row.lastError; as detail) {
                      {{ failureLabel(row.status) }}
                      <span class="technical-detail" lang="en">{{ detail }}</span>
                    } @else {
                      —
                    }
                  </td>
                  <td>
                    @if (row.status === 'Failed') {
                      <bp-button
                        label="Reintentar"
                        variant="secondary"
                        [disabled]="isRetrying(row.participantId)"
                        (clicked)="onRetry(row)"
                      />
                    }
                  </td>
                </tr>
              }
            </tbody>
          </table>
        </div>
      }
    </bp-page-shell>
  `,
  styles: [
    PAGE_STYLES,
    `
      .pipeline-stage {
        color: var(--color-bp-info-800);
        font-weight: 600;
      }

      .technical-detail {
        display: block;
        color: var(--color-bp-text-muted);
        font-size: 0.875rem;
        font-weight: 400;
      }

      .archive-actions {
        display: flex;
        flex-wrap: wrap;
        align-items: center;
        gap: var(--spacing-3);
        margin: var(--spacing-4) 0;
      }

      .dispatch-scroll {
        margin-top: var(--spacing-4);
        overflow-x: auto;
      }

      .dispatch-table {
        width: 100%;
        border-collapse: collapse;
      }

      .dispatch-table th,
      .dispatch-table td {
        text-align: left;
        padding: var(--spacing-2) var(--spacing-3);
        border-bottom: 1px solid var(--color-bp-border);
      }
    `,
  ],
})
export class ResultsDispatchComponent implements OnInit, OnDestroy {
  private readonly route = inject(ActivatedRoute);
  private readonly dispatchApi = inject(DispatchApiService);
  private readonly hub = inject(CompetitionHubService);

  protected readonly competitionId = this.route.snapshot.paramMap.get('id')!;

  private dispatchProgressSubscription: Subscription | null = null;

  protected readonly rows = signal<DispatchStatusRow[]>([]);
  protected readonly loadError = signal<string | null>(null);

  protected readonly retryError = signal<string | null>(null);
  protected readonly retryingParticipantIds = signal<Set<string>>(new Set());
  protected readonly retryingAll = signal(false);

  protected readonly pipelineEvent = signal<DispatchProgressEvent | null>(null);
  protected readonly archiveReadyFromHub = signal(false);
  protected readonly downloading = signal(false);
  protected readonly archiveNotReadyMessage = signal<string | null>(null);

  protected readonly failedParticipantIds = computed(() =>
    this.rows()
      .filter((row) => row.status === 'Failed')
      .map((row) => row.participantId),
  );

  protected readonly archiveReady = computed(() => {
    if (this.archiveReadyFromHub()) {
      return true;
    }
    const rows = this.rows();
    return (
      rows.length > 0 && rows.every((row) => row.status === 'Completed' || row.status === 'Failed')
    );
  });

  protected readonly pipelineStageLabel = computed(() => {
    const event = this.pipelineEvent();
    if (!event) {
      return null;
    }
    if (event.jobType === 'SendResultEmail' && event.detail) {
      return failureLabel(event.status);
    }
    const label = JOB_TYPE_LABEL[event.jobType] ?? event.jobType;
    return `${label}: ${statusLabel(event.status)}`;
  });

  constructor() {
    this.loadAll();
  }

  ngOnInit(): void {
    void this.connectToHub();
  }

  ngOnDestroy(): void {
    this.dispatchProgressSubscription?.unsubscribe();
    void this.hub.leaveCompetition(this.competitionId).catch(() => {
      // Best-effort: leaving on navigation-away is a courtesy, not a functional requirement.
    });
  }

  protected readonly statusLabel = statusLabel;
  protected readonly failureLabel = failureLabel;

  protected statusTone(status: string): BadgeTone {
    return STATUSES[status]?.tone ?? 'neutral';
  }

  protected isRetrying(participantId: string): boolean {
    return this.retryingParticipantIds().has(participantId);
  }

  protected onRefresh(): void {
    this.loadAll();
  }

  protected onRetry(row: DispatchStatusRow): void {
    if (this.isRetrying(row.participantId)) {
      return;
    }
    this.retryError.set(null);
    this.retryingParticipantIds.update((ids) => new Set(ids).add(row.participantId));

    this.dispatchApi.retryDispatch(this.competitionId, [row.participantId]).subscribe({
      next: () => {
        this.clearRetrying(row.participantId);
        this.loadAll();
      },
      error: (error: unknown) => {
        this.clearRetrying(row.participantId);
        this.retryError.set(errorMessage(error));
      },
    });
  }

  protected onRetryAllFailed(): void {
    const participantIds = this.failedParticipantIds();
    if (participantIds.length === 0 || this.retryingAll()) {
      return;
    }
    this.retryError.set(null);
    this.retryingAll.set(true);

    this.dispatchApi.retryDispatch(this.competitionId, participantIds).subscribe({
      next: () => {
        this.retryingAll.set(false);
        this.loadAll();
      },
      error: (error: unknown) => {
        this.retryingAll.set(false);
        this.retryError.set(errorMessage(error));
      },
    });
  }

  protected onDownload(): void {
    if (this.downloading()) {
      return;
    }
    this.downloading.set(true);
    this.archiveNotReadyMessage.set(null);

    this.dispatchApi.downloadResultsArchive(this.competitionId).subscribe({
      next: (result) => {
        this.downloading.set(false);
        if (result.ready) {
          downloadBlob(result.blob, `resultados-${this.competitionId}.zip`);
        } else {
          this.archiveNotReadyMessage.set(
            `El archivo de resultados todavía se está creando (${statusLabel(result.status).toLowerCase()}). Inténtalo en unos minutos.`,
          );
        }
      },
      error: (error: unknown) => {
        this.downloading.set(false);
        this.archiveNotReadyMessage.set(errorMessage(error));
      },
    });
  }

  private clearRetrying(participantId: string): void {
    this.retryingParticipantIds.update((ids) => {
      const next = new Set(ids);
      next.delete(participantId);
      return next;
    });
  }

  private loadAll(): void {
    this.loadError.set(null);
    this.dispatchApi.getDispatchStatus(this.competitionId).subscribe({
      next: (rows) => this.rows.set(rows),
      error: (error: unknown) => this.loadError.set(errorMessage(error)),
    });
  }

  private async connectToHub(): Promise<void> {
    try {
      await this.hub.start();
      await this.hub.joinCompetitionAsOrganizer(this.competitionId);
      this.dispatchProgressSubscription = this.hub
        .on('DispatchProgress')
        .subscribe((event) => this.applyDispatchProgress(event));
    } catch {
      // Realtime is a best-effort notification channel (contracts/signalr-hub.md): the screen
      // stays fully functional over REST without it via the manual "Refresh status" action.
    }
  }

  private applyDispatchProgress(event: DispatchProgressEvent): void {
    this.pipelineEvent.set(event);
    if (event.jobType === 'BundleZip' && event.status === 'Completed') {
      this.archiveReadyFromHub.set(true);
    }
  }
}
