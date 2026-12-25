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
import Keycloak from 'keycloak-js';

import { ApiError } from '../../core/api/api-error';
import { JudgeApplicationsApiService } from '../../core/api/judge-applications-api.service';
import type {
  JudgeApplicationForm,
  JudgeProfileData,
  OwnJudgeApplication,
} from '../../core/api/judge-applications-api.service';
import { PublicCompetitionsApiService } from '../../core/api/public-competitions-api.service';
import { AllergiesFieldComponent } from '../../shared/judges/allergies-field.component';
import {
  emptyAllergyDraft,
  isDeclared,
  toAllergyInput,
  toDeclaration,
} from '../../shared/judges/allergies';
import type { AllergyErrors } from '../../shared/judges/allergies';
import {
  ALLERGY_CONSENT_VERSION,
  CONSENT_OUTDATED_MESSAGE,
  CONSENT_REQUIRED_MESSAGE,
} from '../../shared/judges/allergy-consent-text';
import { allergyErrorsFrom, allergyErrorTarget } from '../../shared/judges/allergy-errors';
import { afterLiveRegionRendered } from '../../shared/a11y/after-live-region-rendered';
import { BpButtonComponent } from '../../shared/components/bp-button/bp-button.component';
import { BpConfirmDialogComponent } from '../../shared/components/bp-confirm-dialog/bp-confirm-dialog.component';
import { BpInputComponent } from '../../shared/components/bp-input/bp-input.component';
import { BpPublicPageComponent } from '../../shared/components/bp-public-page/bp-public-page.component';
import { PUBLIC_PAGE_STYLES } from '../../shared/components/bp-public-page/bp-public-page.styles';
import { BpTextareaComponent } from '../../shared/components/bp-textarea/bp-textarea.component';
import {
  APPLICATION_STATUS_LABEL,
  SELECTION_CLOSED_MESSAGE,
} from '../../shared/competitions/judge-application-status';
import {
  formatInstantDate,
  registrationMessage,
} from '../../shared/competitions/public-competition-format';

type Field = keyof JudgeProfileData;
type Draft = Record<Field, string>;

const FIELDS: Record<Field, { id: string; max: number }> = {
  bjcpRank: { id: 'judge-rank', max: 100 },
  bjcpId: { id: 'judge-bjcp-id', max: 50 },
  preferredCategory: { id: 'judge-category', max: 200 },
  preferences: { id: 'judge-preferences', max: 2000 },
};

const STATUS_MESSAGE = {
  Pending: 'Tu solicitud está pendiente de respuesta.',
  Accepted: 'La organización ha aceptado tu solicitud.',
  Rejected: 'La organización no ha aceptado tu solicitud.',
  Withdrawn: 'Has retirado tu solicitud.',
} as const;

function statusMessage(mine: OwnJudgeApplication): string {
  return mine.status === 'Pending' && mine.selectionClosed
    ? SELECTION_CLOSED_MESSAGE
    : STATUS_MESSAGE[mine.status];
}

function toDraft(profile: JudgeProfileData): Draft {
  return {
    bjcpRank: profile.bjcpRank ?? '',
    bjcpId: profile.bjcpId ?? '',
    preferredCategory: profile.preferredCategory ?? '',
    preferences: profile.preferences ?? '',
  };
}

function toProfile(draft: Draft): JudgeProfileData {
  return {
    bjcpRank: draft.bjcpRank.trim() || null,
    bjcpId: draft.bjcpId.trim() || null,
    preferredCategory: draft.preferredCategory.trim() || null,
    preferences: draft.preferences.trim() || null,
  };
}

// Judge registration page of a competition (FR-215 to FR-219): the application form, or the status
// of the application the judge already sent.
@Component({
  selector: 'app-judge-application',
  imports: [
    RouterLink,
    BpPublicPageComponent,
    BpInputComponent,
    BpTextareaComponent,
    BpButtonComponent,
    BpConfirmDialogComponent,
    AllergiesFieldComponent,
  ],
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { lang: 'es' },
  template: `
    <bp-public-page>
      <h1>Inscripción como juez</h1>

      <div [class.card]="form()">
        @if (form(); as data) {
          <h2>{{ data.competitionName }}</h2>
        }
        <!-- Always in the DOM and empty at first: a live region only announces later changes. -->
        <p class="muted" role="status">{{ status() }}</p>
      </div>

      @if (notFound()) {
        <p><a routerLink="/concursos" class="text-link">Ver concursos publicados</a></p>
      } @else if (failed()) {
        <p class="error" role="alert">
          No se ha podido cargar el concurso. Comprueba tu conexión e inténtalo de nuevo.
        </p>
        <button type="button" class="retry" (click)="load()">Reintentar</button>
      } @else if (form()) {
        @if (application(); as mine) {
          <section class="card" aria-labelledby="judge-application-heading">
            <h2 id="judge-application-heading" tabindex="-1">Tu solicitud</h2>
            <p>
              Estado: <strong>{{ statusLabel(mine) }}</strong>
            </p>
            <p class="muted">Enviada el {{ formatDate(mine.submittedAt) }}</p>
            <div role="alert">
              @if (actionError(); as message) {
                <p class="error">{{ message }}</p>
              }
            </div>
            <div class="actions">
              @if (mine.status === 'Pending') {
                <bp-button
                  label="Retirar solicitud"
                  variant="secondary"
                  [loading]="busy()"
                  (clicked)="confirming.set(true)"
                />
              }
              @if (mine.status === 'Withdrawn' && canApply() && !reapplying()) {
                <bp-button label="Volver a solicitar" (clicked)="startAgain()" />
              }
              <a routerLink="/judge/applications" class="text-link">Mis solicitudes</a>
            </div>
          </section>
        }

        @if (showForm()) {
          <form class="card" aria-label="Solicitud de juez" (submit)="onSubmit($event)" novalidate>
            <dl class="account">
              <dt>Nombre</dt>
              <dd>{{ accountName }}</dd>
              <dt>Correo electrónico</dt>
              <dd>{{ accountEmail }}</dd>
            </dl>
            <p class="muted">Son los de tu cuenta. El resto de campos son opcionales.</p>

            <bp-input
              id="judge-rank"
              label="Rango BJCP"
              [maxLength]="100"
              [value]="draft().bjcpRank"
              [hasError]="!!fieldErrors().bjcpRank"
              [errorMessage]="fieldErrors().bjcpRank ?? ''"
              (valueChange)="update('bjcpRank', $event)"
            />
            <bp-input
              id="judge-bjcp-id"
              label="BJCP ID"
              [maxLength]="50"
              [value]="draft().bjcpId"
              [hasError]="!!fieldErrors().bjcpId"
              [errorMessage]="fieldErrors().bjcpId ?? ''"
              (valueChange)="update('bjcpId', $event)"
            />
            <bp-input
              id="judge-category"
              label="Categoría preferida"
              [maxLength]="200"
              [value]="draft().preferredCategory"
              [hasError]="!!fieldErrors().preferredCategory"
              [errorMessage]="fieldErrors().preferredCategory ?? ''"
              (valueChange)="update('preferredCategory', $event)"
            />
            <bp-textarea
              id="judge-preferences"
              label="Preferencias"
              [maxLength]="2000"
              [value]="draft().preferences"
              [hasError]="!!fieldErrors().preferences"
              [errorMessage]="fieldErrors().preferences ?? ''"
              (valueChange)="update('preferences', $event)"
            />
            <app-allergies-field
              idPrefix="judge-allergies"
              [value]="allergies()"
              [errors]="allergyErrors()"
              (valueChange)="allergies.set($event)"
            />

            <div role="alert">
              @if (actionError(); as message) {
                <p class="error">{{ message }}</p>
              }
            </div>
            @if (alreadyApplied()) {
              <p>
                <bp-button label="Ver mi solicitud" variant="secondary" (clicked)="refresh()" />
              </p>
            }
            <bp-button type="submit" label="Enviar solicitud" [block]="true" [loading]="busy()" />
          </form>
        }

        <a [routerLink]="['/concursos', slug]" class="text-link">Ver el concurso</a>
      }
    </bp-public-page>

    @if (confirming()) {
      <bp-confirm-dialog
        heading="Retirar solicitud"
        message="La organización ya no podrá aceptarla. Podrás enviarla de nuevo mientras la inscripción siga abierta."
        confirmLabel="Sí, retirar"
        (confirmed)="withdraw()"
        (cancelled)="confirming.set(false)"
      />
    }
  `,
  styles: [
    PUBLIC_PAGE_STYLES,
    `
      .account {
        margin: 0 0 var(--spacing-2);
      }

      .account dt {
        font-size: 0.875rem;
        font-weight: 600;
      }

      .account dd {
        margin: 0 0 var(--spacing-2);
      }

      form > p.muted {
        margin-bottom: var(--spacing-4);
      }

      .actions {
        display: flex;
        flex-wrap: wrap;
        align-items: center;
        gap: var(--spacing-3);
      }

      h2:focus-visible {
        outline: 2px solid var(--color-bp-cobre-700);
        outline-offset: 2px;
      }
    `,
  ],
})
export class JudgeApplicationComponent implements OnInit {
  private readonly api = inject(JudgeApplicationsApiService);
  private readonly publicApi = inject(PublicCompetitionsApiService);
  private readonly destroyRef = inject(DestroyRef);
  private readonly injector = inject(Injector);
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);
  private readonly account = inject(Keycloak).tokenParsed as
    { name?: string; email?: string } | undefined;

  protected readonly slug = inject(ActivatedRoute).snapshot.paramMap.get('slug') ?? '';
  protected readonly accountName = this.account?.name ?? '';
  protected readonly accountEmail = this.account?.email ?? '';

  protected readonly form = signal<JudgeApplicationForm | null>(null);
  protected readonly application = signal<OwnJudgeApplication | null>(null);
  protected readonly draft = signal<Draft>(
    toDraft({ bjcpRank: null, bjcpId: null, preferredCategory: null, preferences: null }),
  );
  protected readonly notFound = signal(false);
  protected readonly failed = signal(false);
  protected readonly busy = signal(false);
  protected readonly confirming = signal(false);
  protected readonly reapplying = signal(false);
  protected readonly alreadyApplied = signal(false);
  protected readonly actionError = signal<string | null>(null);
  protected readonly fieldErrors = signal<Partial<Record<Field, string>>>({});

  protected readonly allergies = signal(emptyAllergyDraft());
  protected readonly allergyErrors = signal<AllergyErrors>({});

  private readonly rendered = signal(false);
  private readonly registrationStart = signal<string | null>(null);

  protected readonly canApply = computed(() => this.form()?.canApply ?? false);

  protected readonly showForm = computed(() => {
    const mine = this.application();
    if (!this.canApply()) {
      return false;
    }
    return !mine || (mine.status === 'Withdrawn' && this.reapplying());
  });

  private readonly message = computed(() => {
    const data = this.form();
    if (!data) {
      return 'Cargando concurso…';
    }
    const mine = this.application();
    const own = mine ? statusMessage(mine) : '';
    const canStillApply = data.canApply || (mine !== null && mine.status !== 'Withdrawn');
    return canStillApply ? own : `${own} ${this.closedReason(data)}`.trim();
  });

  protected readonly status = computed(() => {
    if (!this.rendered() || this.failed()) {
      return '';
    }
    return this.notFound() ? 'Este concurso ya no está disponible.' : this.message();
  });

  constructor() {
    afterLiveRegionRendered(() => this.rendered.set(true));
  }

  ngOnInit(): void {
    this.load();
  }

  protected load(): void {
    this.failed.set(false);
    this.api
      .getForm(this.slug)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (data) => {
          this.draft.set(toDraft(data.profile));
          this.allergies.set(emptyAllergyDraft(data.profile.allergies));
          this.show(data);
        },
        error: (error: unknown) => {
          if (error instanceof ApiError && error.status === 404) {
            this.notFound.set(true);
          } else {
            this.failed.set(true);
          }
        },
      });
  }

  // Reads the current status again without touching what the judge has typed.
  protected refresh(): void {
    this.api
      .getForm(this.slug)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (data) => {
          this.alreadyApplied.set(false);
          this.show(data);
          if (data.application) {
            this.focusAfterRender('#judge-application-heading');
          }
        },
        error: () =>
          this.actionError.set('No se ha podido actualizar el estado. Inténtalo de nuevo.'),
      });
  }

  protected statusLabel(mine: OwnJudgeApplication): string {
    return APPLICATION_STATUS_LABEL[mine.status];
  }

  protected formatDate(instant: string): string {
    return formatInstantDate(instant);
  }

  protected update(field: Field, value: string): void {
    this.draft.update((draft) => ({ ...draft, [field]: value }));
  }

  protected startAgain(): void {
    this.actionError.set(null);
    this.reapplying.set(true);
    this.focusAfterRender(`#${FIELDS.bjcpRank.id}`);
  }

  protected onSubmit(event: Event): void {
    event.preventDefault();
    if (this.busy()) {
      return;
    }
    this.actionError.set(null);
    this.alreadyApplied.set(false);
    this.fieldErrors.set({});
    this.allergyErrors.set({});
    if (!this.canSendAllergies()) {
      return;
    }
    this.busy.set(true);

    const profile = toProfile(this.draft());
    const declared = toDeclaration(this.allergies());
    this.api
      .submit(this.slug, {
        ...profile,
        allergies: toAllergyInput(this.allergies(), ALLERGY_CONSENT_VERSION),
      })
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: ({ id, status }) => {
          this.busy.set(false);
          this.reapplying.set(false);
          this.form.update(
            (data) => data && { ...data, profile: { ...profile, allergies: declared } },
          );
          this.application.set({
            id,
            status,
            selectionClosed: false,
            submittedAt: new Date().toISOString(),
          });
          this.focusAfterRender('#judge-application-heading');
        },
        error: (error: unknown) => this.onSubmitError(error),
      });
  }

  protected withdraw(): void {
    const mine = this.application();
    this.confirming.set(false);
    if (!mine || this.busy()) {
      return;
    }
    this.busy.set(true);
    this.actionError.set(null);
    this.api
      .withdraw(mine.id)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: () => {
          this.busy.set(false);
          this.reapplying.set(false);
          this.application.set({ ...mine, status: 'Withdrawn' });
          this.focusAfterRender('#judge-application-heading');
        },
        error: (error: unknown) => {
          this.busy.set(false);
          if (
            error instanceof ApiError &&
            error.urn === 'urn:birrapoint:invalid-state-transition'
          ) {
            this.actionError.set(
              'No se ha podido retirar: la organización ya ha respondido a tu solicitud.',
            );
            this.refresh();
          } else {
            this.actionError.set('No se ha podido retirar la solicitud. Inténtalo de nuevo.');
          }
        },
      });
  }

  // A declaration needs consent to the text this build shows (FR-253).
  private canSendAllergies(): boolean {
    const draft = this.allergies();
    if (!isDeclared(draft)) {
      return true;
    }
    if (this.form()?.allergiesConsentVersion !== ALLERGY_CONSENT_VERSION) {
      this.actionError.set(CONSENT_OUTDATED_MESSAGE);
      return false;
    }
    if (!draft.consent) {
      this.showAllergyErrors({ consent: CONSENT_REQUIRED_MESSAGE });
      return false;
    }
    return true;
  }

  private showAllergyErrors(errors: AllergyErrors): boolean {
    const target = allergyErrorTarget(errors, 'judge-allergies');
    if (!target) {
      return false;
    }
    this.allergyErrors.set(errors);
    this.focusAfterRender(target);
    return true;
  }

  private show(data: JudgeApplicationForm): void {
    this.form.set(data);
    this.application.set(data.application ?? null);
    if (data.registrationState === 'Upcoming') {
      this.loadRegistrationStart();
    }
  }

  // The form's data carries no dates, and the reason given while upcoming names the opening day.
  private loadRegistrationStart(): void {
    this.publicApi
      .getBySlug(this.slug)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (competition) => this.registrationStart.set(competition.registrationStart),
        error: () => this.registrationStart.set(null),
      });
  }

  private closedReason(data: JudgeApplicationForm): string {
    switch (data.registrationState) {
      case 'Upcoming':
      case 'Closed':
        return registrationMessage(data.registrationState, this.registrationStart(), null);
      default:
        return 'Ahora mismo no puedes enviar una solicitud.';
    }
  }

  private onSubmitError(error: unknown): void {
    this.busy.set(false);
    const urn = error instanceof ApiError ? error.urn : null;
    if (urn === 'urn:birrapoint:registration-closed') {
      this.actionError.set(
        'La inscripción se ha cerrado y tu solicitud no se ha enviado. Lo que has escrito sigue aquí.',
      );
    } else if (urn === 'urn:birrapoint:already-applied') {
      this.alreadyApplied.set(true);
      this.actionError.set(
        'Ya habías enviado una solicitud a este concurso. No se ha cambiado nada.',
      );
    } else if (!this.showFieldErrors(error)) {
      this.actionError.set(
        'No se ha podido enviar la solicitud. Comprueba tu conexión e inténtalo de nuevo.',
      );
    }
  }

  private showFieldErrors(error: unknown): boolean {
    const raw = Object.keys((error instanceof ApiError && error.errors) || {});
    const allergiesShown = this.showAllergyErrors(allergyErrorsFrom(raw));
    const keys = raw.map((key) => key.toLowerCase());
    const invalid = (Object.keys(FIELDS) as Field[]).filter((field) =>
      keys.some((key) => key.endsWith(field.toLowerCase())),
    );
    if (invalid.length === 0) {
      return allergiesShown;
    }
    this.fieldErrors.set(
      Object.fromEntries(
        invalid.map((field) => [field, `Máximo ${FIELDS[field].max} caracteres.`]),
      ),
    );
    this.focusAfterRender(`#${FIELDS[invalid[0]].id}`);
    return true;
  }

  private focusAfterRender(selector: string): void {
    afterNextRender(() => this.host.nativeElement.querySelector<HTMLElement>(selector)?.focus(), {
      injector: this.injector,
    });
  }
}
