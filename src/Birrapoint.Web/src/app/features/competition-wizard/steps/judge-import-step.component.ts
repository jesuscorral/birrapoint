import type { OnInit } from '@angular/core';
import {
  ChangeDetectionStrategy,
  Component,
  computed,
  effect,
  inject,
  input,
  output,
  signal,
} from '@angular/core';

import { ApiError } from '../../../core/api/api-error';
import { JudgeImportApiService } from '../../../core/api/judge-import-api.service';
import type {
  EditJudgeImportRowRequest,
  JudgeImportBatch,
  JudgeImportConsolidateResult,
  JudgeImportRowData,
  JudgeImportRowStatus,
} from '../../../core/api/judge-import-api.service';
import { BpAlertComponent } from '../../../shared/components/bp-alert/bp-alert.component';
import { BpButtonComponent } from '../../../shared/components/bp-button/bp-button.component';
import { BpFileDropzoneComponent } from '../../../shared/components/bp-file-dropzone/bp-file-dropzone.component';
import { BpInputComponent } from '../../../shared/components/bp-input/bp-input.component';
import { BpStepActionsComponent } from '../../../shared/components/bp-step-actions/bp-step-actions.component';
import { BpTextareaComponent } from '../../../shared/components/bp-textarea/bp-textarea.component';
// FR-061 / Session 2026-09-19 clarification: the read-only wizard replaces the whole upload flow
// with the competition's already-registered judges — GET /competitions/{id}/judges already has a
// client here (judge-management is the feature that owns judge provisioning/notification; this
// step only reads the same list judge-management itself displays, nothing sensitive beyond it).
import { JudgeManagementApiService } from '../../../core/api/judge-management-api.service';
import type {
  InvitationStatus,
  JudgeProfile,
  NotifyJudgesResult,
} from '../../../core/api/judge-management-api.service';

interface RowDraft {
  name: string;
  email: string;
  bjcpRank: string;
  bjcpId: string;
  preferredCategory: string;
  preferences: string;
}

const UNRESOLVED_STATUSES = new Set<JudgeImportRowStatus>(['Invalid']);

const STATUS_LABELS: Record<JudgeImportRowStatus, string> = {
  Valid: 'Válida',
  Invalid: 'Incompleta',
  Excluded: 'Excluida',
};

const INVITATION_STATUS_LABELS: Record<InvitationStatus, string> = {
  Pending: 'Pendiente',
  Sent: 'Enviada',
  Failed: 'Fallida',
};

// Reuses the same badge visual language as STATUS_LABELS above (status-badge--valid/--invalid):
// Sent maps onto the "valid"/green style, Failed onto "invalid"/red, Pending stays the neutral
// default badge (no modifier class).
const INVITATION_STATUS_CLASSES: Record<InvitationStatus, string> = {
  Pending: '',
  Sent: 'status-badge--valid',
  Failed: 'status-badge--invalid',
};

function toGenericApiError(error: unknown): ApiError {
  return error instanceof ApiError
    ? error
    : new ApiError({ status: 0, title: 'An unexpected error occurred.', urn: null });
}

function toDraft(data: JudgeImportRowData): RowDraft {
  return {
    name: data.name ?? '',
    email: data.email ?? '',
    bjcpRank: data.bjcpRank ?? '',
    bjcpId: data.bjcpId ?? '',
    preferredCategory: data.preferredCategory ?? '',
    preferences: data.preferences ?? '',
  };
}

function toEditRequest(draft: RowDraft): EditJudgeImportRowRequest {
  return {
    name: draft.name.trim() || null,
    email: draft.email.trim() || null,
    bjcpRank: draft.bjcpRank.trim() || null,
    bjcpId: draft.bjcpId.trim() || null,
    preferredCategory: draft.preferredCategory.trim() || null,
    preferences: draft.preferences.trim() || null,
  };
}

@Component({
  selector: 'app-judge-import-step',
  imports: [
    BpButtonComponent,
    BpFileDropzoneComponent,
    BpStepActionsComponent,
    BpInputComponent,
    BpTextareaComponent,
    BpAlertComponent,
  ],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    @if (loading()) {
      <p class="step-lead" role="status">Cargando…</p>
    } @else if (readOnly()) {
      <p class="step-lead">Jueces registrados en esta competición.</p>

      @if (loadError(); as err) {
        <bp-alert type="error" title="No hemos podido cargar los datos">{{
          bannerMessage(err)
        }}</bp-alert>
      }

      <section class="registered-judges" aria-label="Jueces registrados">
        @if (registeredJudges().length === 0) {
          <p class="registered-judges__empty">No hay jueces registrados.</p>
        } @else {
          <ul class="registered-judges__list">
            @for (judge of registeredJudges(); track judge.id) {
              <li>
                <span class="registered-judges__name">{{ judge.displayName }}</span>
                <span class="registered-judges__email">{{ judge.email }}</span>
              </li>
            }
          </ul>
        }
      </section>

      <bp-step-actions (back)="back.emit()" (next)="onNext()" />
    } @else {
      <p class="step-lead">
        Sube el listado de jueces del club (formato .xlsx) para dar de alta sus perfiles en esta
        competición. Una vez consolidada la importación podrás notificarlos desde aquí mismo, o más
        adelante desde la gestión de jueces.
      </p>

      @if (loadError(); as err) {
        <bp-alert type="error" title="No hemos podido cargar los datos">{{
          bannerMessage(err)
        }}</bp-alert>
      }

      @if (consolidatedJudgesLoadError(); as err) {
        <bp-alert type="error" title="No hemos podido cargar el listado de jueces">{{
          bannerMessage(err)
        }}</bp-alert>
      }

      <!-- FR-059: the bulk-notify action targets the WHOLE competition roster server-side (both
           an import batch and any judge registered through other paths), so this table
           intentionally lists every registered judge (GET /competitions/{id}/judges) instead of
           only the rows of a batch currently open below — otherwise the confirm dialog's pending
           count and the visible rows would disagree. Rendered independently of whether an import
           batch is open below (it's fetched unconditionally on init, not just right after a
           consolidate in this session) so a revisited step still shows the roster/notify action
           even with no pending batch in view. -->
      @if (consolidatedJudges().length > 0) {
        <section class="consolidated-judges" aria-label="Jueces de la competición">
          <div class="consolidated-judges__toolbar">
            <bp-button
              type="button"
              [label]="'Notificar a todos los pendientes (' + pendingCount() + ')'"
              variant="secondary"
              [loading]="notifying()"
              [disabled]="pendingCount() === 0 || notifying()"
              (clicked)="onNotifyAll()"
            ></bp-button>
          </div>

          @if (notifyError(); as err) {
            <bp-alert type="error" title="No hemos podido notificar a los jueces">{{
              bannerMessage(err)
            }}</bp-alert>
          }
          @if (notifyResult(); as result) {
            <bp-alert type="success" title="Notificación en curso">
              @if (result.queued.length > 0) {
                Se enviarán {{ result.queued.length }} invitaciones en breve.
              } @else {
                No había jueces pendientes de notificar.
              }
            </bp-alert>
          }

          @if (resendError(); as err) {
            <bp-alert type="error" title="No hemos podido notificar al juez">{{
              bannerMessage(err)
            }}</bp-alert>
          }

          <table>
            <caption class="sr-only">
              Jueces registrados en esta competición
            </caption>
            <thead>
              <tr>
                <th scope="col">Email</th>
                <th scope="col">Nombre</th>
                <th scope="col">Estado de invitación</th>
                <th scope="col">Acción</th>
              </tr>
            </thead>
            <tbody>
              @for (judge of consolidatedJudges(); track judge.id) {
                <tr [attr.data-judge-email]="judge.email">
                  <td>{{ judge.email }}</td>
                  <td>{{ judge.displayName }}</td>
                  <td>
                    @if (judge.invitationStatus; as status) {
                      <span class="status-badge" [class]="invitationStatusClass(status)">
                        {{ invitationStatusLabel(status) }}
                      </span>
                    } @else {
                      <span class="status-badge">Solicitud propia</span>
                    }
                  </td>
                  <td>
                    @if (judge.invitationStatus) {
                      <bp-button
                        type="button"
                        label="Notificar"
                        variant="ghost"
                        [ariaLabel]="'Notificar a ' + judge.email"
                        [loading]="busyJudgeId() === judge.id"
                        [disabled]="busyJudgeId() === judge.id"
                        (clicked)="onResendJudge(judge.id)"
                      ></bp-button>
                    }
                  </td>
                </tr>
              }
            </tbody>
          </table>
        </section>
      }

      @if (!importBatch()) {
        <div class="upload-phase">
          <bp-file-dropzone
            inputId="judge-import-file"
            ariaLabel="Listado de jueces (.xlsx)"
            hint="Listado de jueces del club en formato .xlsx"
            [(file)]="selectedFile"
          ></bp-file-dropzone>

          @if (uploadError(); as err) {
            <bp-alert type="error" title="No hemos podido subir el archivo">{{
              bannerMessage(err)
            }}</bp-alert>
          }
        </div>

        <bp-step-actions (back)="back.emit()" (next)="onNext()">
          <bp-button
            type="button"
            label="Subir archivo"
            variant="secondary"
            [loading]="uploading()"
            [disabled]="!selectedFile() || uploading()"
            (clicked)="onUpload()"
          ></bp-button>
        </bp-step-actions>
      } @else {
        <section class="judge-import-rows" aria-label="Jueces importados">
          @for (row of importBatch()!.rows; track row.rowNumber; let i = $index) {
            <div class="judge-import-row">
              @if (editingIndex() === i) {
                <div class="judge-import-row__editor">
                  <div class="judge-import-row__grid">
                    <bp-input
                      [id]="'judge-row-name-' + i"
                      label="Nombre y apellidos"
                      [required]="true"
                      [value]="editDraft()?.name ?? ''"
                      (valueChange)="updateDraft('name', $event)"
                    ></bp-input>
                    <bp-input
                      [id]="'judge-row-email-' + i"
                      label="Correo electrónico"
                      type="email"
                      [required]="true"
                      [value]="editDraft()?.email ?? ''"
                      (valueChange)="updateDraft('email', $event)"
                    ></bp-input>
                    <bp-input
                      [id]="'judge-row-rank-' + i"
                      label="Rango BJCP"
                      [value]="editDraft()?.bjcpRank ?? ''"
                      (valueChange)="updateDraft('bjcpRank', $event)"
                    ></bp-input>
                    <bp-input
                      [id]="'judge-row-bjcpid-' + i"
                      label="BJCP ID"
                      [value]="editDraft()?.bjcpId ?? ''"
                      (valueChange)="updateDraft('bjcpId', $event)"
                    ></bp-input>
                    <bp-input
                      [id]="'judge-row-category-' + i"
                      label="Categoría preferida"
                      [value]="editDraft()?.preferredCategory ?? ''"
                      (valueChange)="updateDraft('preferredCategory', $event)"
                    ></bp-input>
                  </div>

                  <bp-textarea
                    [id]="'judge-row-preferences-' + i"
                    label="Preferencias"
                    [value]="editDraft()?.preferences ?? ''"
                    (valueChange)="updateDraft('preferences', $event)"
                  ></bp-textarea>

                  @if (rowError(); as err) {
                    <bp-alert type="error" title="No hemos podido guardar la fila">{{
                      bannerMessage(err)
                    }}</bp-alert>
                  }

                  <div class="judge-import-row__editor-actions">
                    <bp-button
                      type="button"
                      label="Cancelar"
                      variant="ghost"
                      [disabled]="rowSaving()"
                      (clicked)="stopEditing()"
                    ></bp-button>
                    <bp-button
                      type="button"
                      label="Guardar fila"
                      variant="primary"
                      [loading]="rowSaving()"
                      (clicked)="saveRow(i)"
                    ></bp-button>
                  </div>
                </div>
              } @else {
                <div class="judge-import-row__summary">
                  <span class="judge-import-row__number">#{{ row.rowNumber }}</span>
                  <span class="judge-import-row__name">{{ row.data.name || '(sin nombre)' }}</span>
                  <span class="judge-import-row__email">{{ row.data.email || 'Sin correo' }}</span>
                  <span class="status-badge" [class]="'status-badge--' + row.status.toLowerCase()">
                    {{ statusLabel(row.status) }}
                  </span>
                  @if (row.status !== 'Excluded') {
                    <bp-button
                      type="button"
                      label="Editar"
                      variant="ghost"
                      (clicked)="startEditing(i)"
                    ></bp-button>
                    <bp-button
                      type="button"
                      label="Excluir"
                      variant="secondary"
                      [ariaLabel]="'Excluir fila #' + row.rowNumber"
                      [loading]="rowSaving()"
                      (clicked)="excludeRow(i)"
                    ></bp-button>
                  } @else {
                    <span class="judge-import-row__excluded-label">Fila excluida</span>
                  }
                </div>
                @if (row.status !== 'Valid' && row.status !== 'Excluded' && row.error) {
                  <p class="judge-import-row__error">{{ row.error }}</p>
                }
              }
            </div>
          }
        </section>

        <p class="import-unresolved-hint">
          {{ unresolvedCount() }} fila(s) necesitan corrección antes de poder consolidar.
        </p>

        @if (consolidateError(); as err) {
          <bp-alert type="error" title="No hemos podido consolidar">{{
            bannerMessage(err)
          }}</bp-alert>
        }

        @if (consolidateResult(); as result) {
          <bp-alert type="success" title="Importación consolidada">
            Creados: {{ result.created.length }}. Actualizados: {{ result.updated.length }}.
            Excluidos: {{ result.excluded }}.
            @if (skippedDuplicates() > 0) {
              Omitidos: {{ skippedDuplicates() }} (correos duplicados en el archivo).
            }
            @if (skippedApplicants()) {
              Sin dar de alta porque ya tienen una solicitud: {{ skippedApplicants() }}. Decide en
              «Solicitudes de jueces».
            }
          </bp-alert>
        }

        <bp-step-actions (back)="back.emit()" (next)="onNext()">
          @if (!consolidateResult()) {
            <bp-button
              type="button"
              label="Consolidar"
              variant="secondary"
              [loading]="consolidating()"
              [disabled]="unresolvedCount() > 0 || consolidating()"
              (clicked)="onConsolidate()"
            ></bp-button>
          }
        </bp-step-actions>
      }
    }
  `,
  styles: [
    `
      .step-lead {
        margin: 0 0 var(--spacing-6);
        color: var(--color-bp-text-muted);
        font-size: 0.9375rem;
      }

      .upload-phase {
        display: flex;
        flex-direction: column;
        gap: var(--spacing-4);
      }

      .judge-import-rows {
        display: flex;
        flex-direction: column;
        gap: var(--spacing-3);
        margin-bottom: var(--spacing-4);
      }

      .judge-import-row {
        border: 1px solid var(--color-bp-border);
        border-radius: var(--radius-md);
        padding: var(--spacing-3) var(--spacing-4);
      }

      .judge-import-row__summary {
        display: flex;
        align-items: center;
        gap: var(--spacing-3);
        flex-wrap: wrap;
      }

      .judge-import-row__number {
        color: var(--color-bp-text-muted);
        font-weight: 600;
      }

      .judge-import-row__name {
        flex: 1 1 auto;
        font-weight: 600;
        color: var(--color-bp-text);
      }

      .judge-import-row__email {
        color: var(--color-bp-text-muted);
        font-size: 0.875rem;
      }

      .status-badge {
        font-size: 0.75rem;
        font-weight: 700;
        padding: 2px var(--spacing-2);
        border-radius: var(--radius-sm);
        background: var(--color-bp-hueso-200);
        color: var(--color-bp-text);
      }

      .status-badge--valid {
        background: var(--color-bp-exito-50);
        color: #245a3b;
      }

      .status-badge--excluded {
        background: var(--color-bp-hueso-200);
      }

      .status-badge--invalid {
        background: var(--color-bp-danger-50);
        color: #7b1e17;
      }

      .judge-import-row__excluded-label {
        color: var(--color-bp-text-muted);
        font-size: 0.875rem;
      }

      .judge-import-row__error {
        margin: var(--spacing-2) 0 0;
        font-size: 0.8125rem;
        font-weight: 500;
        color: var(--color-bp-danger-600);
      }

      .judge-import-row__grid {
        display: grid;
        grid-template-columns: 1fr 1fr;
        gap: 0 var(--spacing-4);
      }

      @media (max-width: 480px) {
        .judge-import-row__grid {
          grid-template-columns: 1fr;
        }
      }

      .judge-import-row__editor-actions {
        display: flex;
        justify-content: flex-end;
        gap: var(--spacing-2);
        margin-top: var(--spacing-4);
      }

      .import-unresolved-hint {
        color: var(--color-bp-text-muted);
        font-size: 0.875rem;
        margin: 0 0 var(--spacing-4);
      }

      .registered-judges__empty {
        color: var(--color-bp-text-muted);
        font-size: 0.875rem;
      }

      .registered-judges__list {
        list-style: none;
        margin: 0 0 var(--spacing-4);
        padding: 0;
        display: flex;
        flex-direction: column;
        gap: var(--spacing-2);
      }

      .registered-judges__list li {
        display: flex;
        align-items: center;
        gap: var(--spacing-3);
        flex-wrap: wrap;
        font-size: 0.875rem;
      }

      .registered-judges__name {
        font-weight: 600;
        color: var(--color-bp-text);
      }

      .registered-judges__email {
        color: var(--color-bp-text-muted);
      }

      .consolidated-judges {
        margin-bottom: var(--spacing-6);
      }

      .consolidated-judges__toolbar {
        display: flex;
        justify-content: flex-end;
        margin-bottom: var(--spacing-3);
      }

      .consolidated-judges table {
        width: 100%;
        border-collapse: collapse;
        font-size: 0.875rem;
      }

      .consolidated-judges th,
      .consolidated-judges td {
        text-align: left;
        padding: var(--spacing-2) var(--spacing-3);
        border-bottom: 1px solid var(--color-bp-border);
      }

      .consolidated-judges th {
        color: var(--color-bp-text-muted);
        font-weight: 600;
      }
    `,
  ],
})
export class JudgeImportStepComponent implements OnInit {
  private readonly judgeImportApi = inject(JudgeImportApiService);
  private readonly judgeManagementApi = inject(JudgeManagementApiService);

  readonly competitionId = input.required<string>();
  // Hoisted onto the wizard (see competition-wizard.component.ts) so a pending judge-roster
  // import batch survives navigating to another wizard step and back, same FR-054-style
  // survive-navigation reasoning as importId for step 4 — this step is destroyed and recreated on
  // every wizard step navigation, so it cannot hold that state locally. There is no revalidate
  // endpoint here (no field resolves against data that can change out from under the batch), so
  // returning to this step simply re-fetches the batch's current state.
  readonly judgeImportId = input<string | null>(null);
  readonly judgeImportIdChange = output<string>();
  // FR-061 / Session 2026-09-19 clarification: the wizard is read-only once the competition is
  // InEvaluation or Finalized. The whole upload flow is skipped in favour of listing the judges
  // already registered for this competition, and "Siguiente" advances without persisting.
  readonly readOnly = input(false);
  readonly saved = output<void>();
  readonly back = output<void>();
  readonly dirtyChange = output<boolean>();
  // Drives the stepper marker colour in the wizard shell (green once every row of any pending
  // batch resolves, amber while rows still need a fix).
  readonly statusChange = output<'complete' | 'partial'>();

  protected readonly loading = signal(false);
  protected readonly loadError = signal<ApiError | null>(null);

  protected readonly selectedFile = signal<File | null>(null);
  protected readonly uploading = signal(false);
  protected readonly uploadError = signal<ApiError | null>(null);

  protected readonly importBatch = signal<JudgeImportBatch | null>(null);
  protected readonly registeredJudges = signal<JudgeProfile[]>([]);

  protected readonly editingIndex = signal<number | null>(null);
  protected readonly editDraft = signal<RowDraft | null>(null);
  protected readonly rowSaving = signal(false);
  protected readonly rowError = signal<ApiError | null>(null);

  protected readonly consolidating = signal(false);
  protected readonly consolidateError = signal<ApiError | null>(null);
  protected readonly consolidateResult = signal<JudgeImportConsolidateResult | null>(null);

  // Populated from GET /competitions/{id}/judges right after a successful consolidation — the
  // whole competition roster, not just this batch (see the template comment above the table for
  // why). Drives both the notify table and the bulk-notify button's pending count.
  protected readonly consolidatedJudges = signal<JudgeProfile[]>([]);
  protected readonly consolidatedJudgesLoadError = signal<ApiError | null>(null);

  protected readonly notifying = signal(false);
  protected readonly notifyError = signal<ApiError | null>(null);
  protected readonly notifyResult = signal<NotifyJudgesResult | null>(null);

  protected readonly busyJudgeId = signal<string | null>(null);
  protected readonly resendError = signal<ApiError | null>(null);

  protected readonly skippedDuplicates = computed(
    () =>
      this.consolidateResult()?.skipped.filter((skip) => skip.reason === 'duplicate-in-list')
        .length ?? 0,
  );

  protected readonly skippedApplicants = computed(() =>
    (this.consolidateResult()?.skipped ?? [])
      .filter((skip) => skip.reason === 'has-application')
      .map((skip) => skip.email)
      .join(', '),
  );

  protected readonly pendingCount = computed(
    () => this.consolidatedJudges().filter((judge) => judge.invitationStatus === 'Pending').length,
  );

  protected readonly unresolvedCount = computed(
    () => this.importBatch()?.rows.filter((row) => UNRESOLVED_STATUSES.has(row.status)).length ?? 0,
  );

  protected readonly isDirty = computed(
    () =>
      this.editingIndex() !== null || (this.selectedFile() !== null && this.importBatch() === null),
  );

  // Importing judges is optional — nothing here is a required field — so the only thing that can
  // be "missing" is a row this step itself flagged as invalid. Complete whenever there's no
  // pending batch row left to fix; partial only while unresolvedCount() > 0.
  protected readonly judgeImportStatus = computed<'complete' | 'partial'>(() =>
    this.unresolvedCount() === 0 ? 'complete' : 'partial',
  );

  constructor() {
    effect(() => {
      this.dirtyChange.emit(this.isDirty());
    });
    effect(() => {
      this.statusChange.emit(this.judgeImportStatus());
    });
  }

  ngOnInit(): void {
    if (this.readOnly()) {
      this.loading.set(true);
      this.loadRegisteredJudges();
      return;
    }

    // judgeImportId only survives an in-session step navigation (hoisted on the wizard shell, see
    // its own comment) — it's gone after a reload or a fresh login, so it can't be relied on to
    // tell "no roster yet" apart from "roster exists, just not in memory anymore". Always refetch
    // the competition's already-registered judges here too, same as the read-only branch above,
    // so a revisited step shows the roster (and the notify table/button) instead of looking like
    // nothing was ever imported.
    this.loadConsolidatedJudges();

    const judgeImportId = this.judgeImportId();
    if (!judgeImportId) {
      return;
    }

    this.loading.set(true);
    this.judgeImportApi.getImport(this.competitionId(), judgeImportId).subscribe({
      next: (batch) => {
        this.loading.set(false);
        this.importBatch.set(batch);
      },
      error: (error: unknown) => {
        this.loading.set(false);
        this.loadError.set(toGenericApiError(error));
      },
    });
  }

  protected statusLabel(status: JudgeImportRowStatus): string {
    return STATUS_LABELS[status];
  }

  protected bannerMessage(error: ApiError): string {
    if (error.errors) {
      return Object.values(error.errors)[0]?.[0] ?? error.detail ?? error.title;
    }
    return error.detail ?? error.title;
  }

  // "Siguiente": uploads the selected file if one is chosen and not yet processed; otherwise
  // consolidates a fully-resolved pending batch; otherwise there's nothing left to do at this
  // step, so it simply advances (emits saved). An unresolved batch (or none at all) never blocks
  // navigation — see judgeImportStatus() above for how that's surfaced instead, via the stepper
  // marker.
  protected onNext(): void {
    if (this.readOnly()) {
      this.saved.emit();
      return;
    }
    if (this.uploading() || this.rowSaving() || this.consolidating()) {
      return;
    }
    if (this.selectedFile() && !this.importBatch()) {
      this.onUpload();
      return;
    }
    if (this.importBatch() && !this.consolidateResult() && this.unresolvedCount() === 0) {
      this.onConsolidate();
      return;
    }
    this.saved.emit();
  }

  protected onUpload(): void {
    const file = this.selectedFile();
    if (!file || this.uploading()) {
      return;
    }

    this.uploading.set(true);
    this.uploadError.set(null);

    this.judgeImportApi.upload(this.competitionId(), file).subscribe({
      next: (batch) => {
        this.uploading.set(false);
        this.importBatch.set(batch);
        this.consolidateResult.set(null);
        this.judgeImportIdChange.emit(batch.importId);
      },
      error: (error: unknown) => {
        this.uploading.set(false);
        this.uploadError.set(toGenericApiError(error));
      },
    });
  }

  protected startEditing(index: number): void {
    const batch = this.importBatch();
    if (!batch) {
      return;
    }
    this.editingIndex.set(index);
    this.editDraft.set(toDraft(batch.rows[index].data));
    this.rowError.set(null);
  }

  protected stopEditing(): void {
    this.editingIndex.set(null);
    this.editDraft.set(null);
    this.rowError.set(null);
  }

  protected updateDraft<K extends keyof RowDraft>(field: K, value: string): void {
    this.editDraft.update((draft) => (draft ? { ...draft, [field]: value } : draft));
  }

  protected saveRow(index: number): void {
    const batch = this.importBatch();
    const draft = this.editDraft();
    if (!batch || !draft || this.rowSaving()) {
      return;
    }

    const row = batch.rows[index];
    this.rowSaving.set(true);
    this.rowError.set(null);

    this.judgeImportApi
      .editRow(this.competitionId(), batch.importId, row.rowNumber, toEditRequest(draft))
      .subscribe({
        next: (updatedRow) => {
          this.rowSaving.set(false);
          this.importBatch.set({
            ...batch,
            rows: batch.rows.map((r, i) => (i === index ? updatedRow : r)),
          });
          this.stopEditing();
        },
        error: (error: unknown) => {
          this.rowSaving.set(false);
          this.rowError.set(toGenericApiError(error));
        },
      });
  }

  protected excludeRow(index: number): void {
    const batch = this.importBatch();
    if (!batch || this.rowSaving()) {
      return;
    }

    const row = batch.rows[index];
    this.rowSaving.set(true);
    this.rowError.set(null);

    this.judgeImportApi.excludeRow(this.competitionId(), batch.importId, row.rowNumber).subscribe({
      next: (updatedRow) => {
        this.rowSaving.set(false);
        this.importBatch.set({
          ...batch,
          rows: batch.rows.map((r, i) => (i === index ? updatedRow : r)),
        });
        this.stopEditing();
      },
      error: (error: unknown) => {
        this.rowSaving.set(false);
        this.rowError.set(toGenericApiError(error));
      },
    });
  }

  protected onConsolidate(): void {
    const batch = this.importBatch();
    if (!batch || this.unresolvedCount() > 0 || this.consolidating()) {
      return;
    }

    this.consolidating.set(true);
    this.consolidateError.set(null);

    this.judgeImportApi.consolidate(this.competitionId(), batch.importId).subscribe({
      next: (result) => {
        this.consolidating.set(false);
        this.consolidateResult.set(result);
        this.loadConsolidatedJudges();
      },
      error: (error: unknown) => {
        this.consolidating.set(false);
        this.consolidateError.set(toGenericApiError(error));
      },
    });
  }

  // Accepting or rejecting an application changes the roster this step lists.
  reloadRoster(): void {
    if (this.readOnly()) {
      this.loadRegisteredJudges();
    } else {
      this.loadConsolidatedJudges();
    }
  }

  private loadRegisteredJudges(): void {
    this.judgeManagementApi.getJudges(this.competitionId()).subscribe({
      next: (judges) => {
        this.loading.set(false);
        this.registeredJudges.set(judges);
      },
      error: (error: unknown) => {
        this.loading.set(false);
        this.loadError.set(toGenericApiError(error));
      },
    });
  }

  private loadConsolidatedJudges(): void {
    this.consolidatedJudgesLoadError.set(null);
    this.judgeManagementApi.getJudges(this.competitionId()).subscribe({
      next: (judges) => this.consolidatedJudges.set(judges),
      error: (error: unknown) => {
        this.consolidatedJudgesLoadError.set(toGenericApiError(error));
      },
    });
  }

  protected invitationStatusLabel(status: InvitationStatus): string {
    return INVITATION_STATUS_LABELS[status];
  }

  protected invitationStatusClass(status: InvitationStatus): string {
    return `status-badge ${INVITATION_STATUS_CLASSES[status]}`.trim();
  }

  // FR-059: single bulk action covering the whole competition roster (both provisioning paths),
  // mirroring judge-management.component.ts's onNotify — not reversible and emails every pending
  // judge in one click, so it requires an explicit confirmation naming the affected count first.
  protected onNotifyAll(): void {
    if (this.notifying()) {
      return;
    }

    const pending = this.pendingCount();
    if (!window.confirm(`Se enviarán invitaciones a ${pending} juez(es) pendientes. ¿Continuar?`)) {
      return;
    }

    this.notifying.set(true);
    this.notifyError.set(null);
    this.notifyResult.set(null);

    // The POST only enqueues SendInvitation jobs — it doesn't deliver them synchronously — so the
    // roster is deliberately not refetched here; refetching would show rows still "Pendiente"
    // right under a message saying they were notified.
    this.judgeManagementApi.notifyJudges(this.competitionId()).subscribe({
      next: (result) => {
        this.notifying.set(false);
        this.notifyResult.set(result);
      },
      error: (error: unknown) => {
        this.notifying.set(false);
        this.notifyError.set(toGenericApiError(error));
      },
    });
  }

  protected onResendJudge(judgeId: string): void {
    if (this.busyJudgeId() === judgeId) {
      return;
    }

    // Unlike the bulk action (server-side restricted to Pending, so it can never disturb a judge
    // who's already working), a per-row resend regenerates the temp password for ANY status,
    // including Sent — invalidating credentials the judge may already be using. Confirm first so
    // that case isn't a silent surprise.
    const judge = this.consolidatedJudges().find((j) => j.id === judgeId);
    if (
      judge?.invitationStatus === 'Sent' &&
      !window.confirm(
        `${judge.email} ya recibió sus credenciales. Volver a notificarle generará una contraseña ` +
          'nueva e invalidará la anterior. ¿Continuar?',
      )
    ) {
      return;
    }

    this.busyJudgeId.set(judgeId);
    this.resendError.set(null);

    this.judgeManagementApi.resendInvitation(this.competitionId(), judgeId).subscribe({
      next: () => {
        this.busyJudgeId.set(null);
        this.loadConsolidatedJudges();
      },
      error: (error: unknown) => {
        this.busyJudgeId.set(null);
        this.resendError.set(toGenericApiError(error));
      },
    });
  }
}
