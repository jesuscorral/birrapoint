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
  viewChild,
} from '@angular/core';
import type { OnInit } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import Keycloak from 'keycloak-js';

import { ApiError } from '../../core/api/api-error';
import { BrewerEntriesApiService } from '../../core/api/brewer-entries-api.service';
import type { MyEntry, MyEntryDetail } from '../../core/api/brewer-entries-api.service';
import { BpPageShellComponent } from '../../core/layout/bp-page-shell/bp-page-shell.component';
import { afterLiveRegionRendered } from '../../shared/a11y/after-live-region-rendered';
import { formatDate, formatInstantDate } from '../../shared/competitions/public-competition-format';
import { BpButtonComponent } from '../../shared/components/bp-button/bp-button.component';
import { BeerFormComponent } from '../../shared/entries/beer-form/beer-form.component';
import {
  BEER_FIELD_LABELS,
  BEER_FIELDS,
  BEER_SERVER_MESSAGES,
  emptyBeer,
  toBeerPayload,
  validateBeer,
} from '../../shared/entries/beer-form/beer.model';
import type { BeerDraft, BeerErrors, BeerField } from '../../shared/entries/beer-form/beer.model';
import { beerTitle, lockedMessage } from './brewer-format';
import { ENTRY_STATUS } from '../../shared/entries/entry-status';
import { BREWER_PAGE_STYLES } from './brewer.styles';
import { CHARGED_NOT_REGISTERED } from './payment-messages';
import { SavedEntryNotice } from './saved-entry-notice';

interface Failure {
  message: string;
  errors: BeerErrors;
  // The server refused something that belongs to no field of the form.
  unknown: boolean;
  conflict: boolean;
}

function toDraft({ entry, categoryId }: MyEntryDetail): BeerDraft {
  return {
    ...emptyBeer(),
    beerName: entry.beerName ?? '',
    categoryId: categoryId ?? '',
    styleCode: entry.styleCode,
    abvPercent: String(entry.abvPercent).replace('.', ','),
    brewDate: entry.brewDate ?? '',
    bottlingDate: entry.bottlingDate ?? '',
    malts: entry.malts ?? '',
    hops: entry.hops ?? '',
    yeast: entry.yeast ?? '',
    otherIngredients: entry.otherIngredients ?? '',
    entryInstructions: entry.entryInstructions ?? '',
    collaboratorEmails: entry.collaboratorEmails.join(', '),
  };
}

function readFields(error: ApiError): { errors: BeerErrors; unknown: boolean } {
  const errors: BeerErrors = {};
  let unknown = false;
  for (const key of Object.keys(error.errors ?? {})) {
    const name = /^(?:\$\.)?(\w+)/.exec(key)?.[1]?.toLowerCase();
    const field = BEER_FIELDS.find((item) => item.toLowerCase() === name);
    if (field) {
      errors[field] = BEER_SERVER_MESSAGES[field];
    } else {
      unknown = true;
    }
  }
  return { errors, unknown };
}

// One beer of the brewer: its form while it can be changed, all its data when it cannot (US63,
// FR-263).
@Component({
  selector: 'app-brewer-entry',
  imports: [RouterLink, BpPageShellComponent, BpButtonComponent, BeerFormComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { lang: 'es' },
  template: `
    <bp-page-shell homeLink="/brewer/entries">
      <div class="content">
        <a routerLink="/brewer/entries" class="text-link">Volver a Mis cervezas</a>
        <h1 id="entry-title" tabindex="-1">{{ title() }}</h1>

        <!-- Always in the DOM and empty at first: a live region only announces later changes. -->
        <p class="announcement" role="status">{{ status() }}</p>

        <div class="summary" role="alert" tabindex="-1" #summary>
          @if (failure(); as problem) {
            <div class="error">
              <p>{{ problem.message }}</p>
              @if (problem.unknown) {
                <p>
                  Hay un dato que no se ha podido aceptar. Recarga la página y vuelve a intentarlo.
                </p>
              }
              @for (item of problemItems(); track item.field) {
                <p>
                  <button type="button" class="summary-link" (click)="focusField(item.field)">
                    {{ item.label }}: {{ item.message }}
                  </button>
                </p>
              }
              @if (problem.conflict) {
                <bp-button
                  label="Cargar los datos actuales"
                  [loading]="loadingCurrent()"
                  (clicked)="loadCurrent()"
                />
              }
            </div>
          }
        </div>

        @if (phase() === 'failed') {
          <p class="error" role="alert">
            No se ha podido cargar la cerveza. Comprueba tu conexión e inténtalo de nuevo.
          </p>
          <bp-button label="Reintentar" (clicked)="retry()" />
        } @else if (phase() === 'ready' && data(); as detail) {
          <p>
            <a [routerLink]="['/concursos', detail.competitionSlug]" class="text-link">{{
              detail.competitionName
            }}</a>
          </p>
          @if (detail.entry.status === 'PendingPayment' && detail.entry.payment; as payment) {
            <p>
              Pendiente de pago.
              <a [routerLink]="['/brewer/payments', payment.id]" class="text-link">Ver el pago</a>
            </p>
          }
          @if (refundDue(); as payment) {
            <p>
              <strong>{{ chargedNotRegistered }}</strong>
              <a [routerLink]="['/brewer/payments', payment.id]" class="text-link">Ver el pago</a>
            </p>
          }
          @if (detail.entry.lockedReason) {
            @if (!refundDue()) {
              <p>
                <strong>{{ lockedText(detail.entry) }}</strong>
              </p>
            }
            <dl class="card">
              @for (row of rows(); track row.label) {
                <dt>{{ row.label }}</dt>
                <dd>{{ row.value }}</dd>
              }
            </dl>
          } @else {
            <form novalidate (submit)="save($event)">
              <!-- Closed while the current data arrives, so it cannot replace typed text. -->
              <fieldset class="card" [disabled]="loadingCurrent()">
                <legend>Datos de la cerveza</legend>
                <bp-beer-form
                  idPrefix="beer"
                  [categories]="detail.categories"
                  [limits]="detail.limits"
                  [errors]="failure()?.errors ?? {}"
                  [(beer)]="draft"
                />
              </fieldset>
              <bp-button
                type="submit"
                label="Guardar cambios"
                [block]="true"
                [loading]="saving()"
                [disabled]="lockedOnSave() || loadingCurrent()"
              />
            </form>
          }
        }
      </div>
    </bp-page-shell>
  `,
  styles: [
    BREWER_PAGE_STYLES,
    `
      legend {
        font-weight: 600;
        padding: 0 var(--spacing-2);
      }

      dt {
        font-size: 0.875rem;
        font-weight: 600;
      }

      dd {
        margin: 0 0 var(--spacing-3);
        white-space: pre-line;
      }

      .summary-link {
        min-height: 44px;
        padding: 0;
        border: 0;
        background: none;
        font: inherit;
        color: inherit;
        text-align: left;
        text-decoration: underline;
        cursor: pointer;
      }
    `,
  ],
})
export class BrewerEntryComponent implements OnInit {
  private readonly api = inject(BrewerEntriesApiService);
  private readonly destroyRef = inject(DestroyRef);
  private readonly ownEmail = inject(Keycloak).tokenParsed?.['email'] as string | undefined;
  private readonly injector = inject(Injector);
  private readonly host: HTMLElement = inject(ElementRef).nativeElement;
  private readonly summary = viewChild<ElementRef<HTMLElement>>('summary');
  private readonly id = inject(ActivatedRoute).snapshot.paramMap.get('id') ?? '';

  protected readonly phase = signal<'loading' | 'notFound' | 'failed' | 'ready'>('loading');
  protected readonly data = signal<MyEntryDetail | null>(null);
  protected readonly draft = signal<BeerDraft>(emptyBeer());
  protected readonly saving = signal(false);
  protected readonly loadingCurrent = signal(false);
  protected readonly failure = signal<Failure | null>(null);
  // A save found the beer locked: what was typed stays, but it can no longer be sent.
  protected readonly lockedOnSave = signal(false);
  private readonly router = inject(Router);
  private readonly savedNotice = inject(SavedEntryNotice);

  private readonly announcement = signal('');
  private readonly rendered = signal(false);

  protected readonly title = computed(() => {
    const entry = this.data()?.entry;
    return this.phase() === 'ready' && entry ? beerTitle(entry) : 'Cerveza';
  });

  protected readonly status = computed(() => {
    if (!this.rendered()) {
      return '';
    }
    switch (this.phase()) {
      case 'loading':
        return 'Cargando la cerveza…';
      case 'notFound':
        return 'Esta cerveza no existe.';
      default:
        return this.announcement();
    }
  });

  protected readonly chargedNotRegistered = CHARGED_NOT_REGISTERED;
  protected readonly refundDue = computed(() => {
    const payment = this.data()?.entry.payment;
    return payment?.status === 'RefundDue' ? payment : null;
  });

  protected readonly problemItems = computed(() => {
    const errors = this.failure()?.errors ?? {};
    return BEER_FIELDS.filter((field) => errors[field]).map((field) => ({
      field,
      label: BEER_FIELD_LABELS[field],
      message: errors[field],
    }));
  });

  protected readonly rows = computed(() => {
    const entry = this.data()?.entry;
    if (!entry) {
      return [];
    }
    const date = (value?: string | null) => (value ? formatDate(value) : '');
    return [
      { label: 'Estado', value: ENTRY_STATUS[entry.status] },
      { label: 'Categoría', value: entry.categoryName },
      { label: 'Estilo', value: `${entry.styleCode} — ${entry.styleName}` },
      { label: BEER_FIELD_LABELS.abvPercent, value: String(entry.abvPercent).replace('.', ',') },
      { label: BEER_FIELD_LABELS.brewDate, value: date(entry.brewDate) },
      { label: BEER_FIELD_LABELS.bottlingDate, value: date(entry.bottlingDate) },
      { label: BEER_FIELD_LABELS.malts, value: entry.malts },
      { label: BEER_FIELD_LABELS.hops, value: entry.hops },
      { label: BEER_FIELD_LABELS.yeast, value: entry.yeast },
      { label: BEER_FIELD_LABELS.otherIngredients, value: entry.otherIngredients },
      { label: BEER_FIELD_LABELS.entryInstructions, value: entry.entryInstructions },
      {
        label: BEER_FIELD_LABELS.collaboratorEmails,
        value: entry.collaboratorEmails.join(', '),
      },
      { label: 'Inscrita el', value: formatInstantDate(entry.submittedAt) },
    ].map((row) => ({ label: row.label, value: row.value || 'Sin indicar' }));
  });

  constructor() {
    afterLiveRegionRendered(() => this.rendered.set(true));
  }

  ngOnInit(): void {
    this.load();
  }

  protected load(): void {
    this.phase.set('loading');
    this.fetch((detail) => this.show(detail));
  }

  // The button goes away with the error, so the focus needs a new place.
  protected retry(): void {
    this.phase.set('loading');
    this.fetch((detail) => {
      this.show(detail);
      this.focusAfterRender('#entry-title');
    });
  }

  protected lockedText(entry: MyEntry): string {
    return lockedMessage(entry.lockedReason);
  }

  protected focusField(field: BeerField): void {
    const element = this.host.querySelector<HTMLElement>(`#beer-${field}`);
    // The field may sit in the collapsed optional part.
    element?.closest('details')?.setAttribute('open', '');
    element?.focus();
  }

  // Replaces what was typed, only when the brewer asks for it (FR-268).
  protected loadCurrent(): void {
    if (this.loadingCurrent()) {
      return;
    }
    this.loadingCurrent.set(true);
    this.fetch((detail) => {
      this.loadingCurrent.set(false);
      this.failure.set(null);
      this.show(detail);
      this.announcement.set('Se han cargado los datos actuales.');
      this.focusAfterRender(detail.entry.lockedReason ? '#entry-title' : '#beer-beerName');
    });
  }

  protected save(event: Event): void {
    event.preventDefault();
    const detail = this.data();
    if (!detail || this.saving() || this.lockedOnSave()) {
      return;
    }
    const errors = validateBeer(this.draft(), detail.categories, detail.limits, this.ownEmail);
    this.announcement.set('');
    if (Object.keys(errors).length) {
      this.refuse({
        message: 'No se han guardado los cambios. Revisa los datos marcados.',
        errors,
      });
      return;
    }

    this.failure.set(null);
    this.saving.set(true);
    this.api
      .update(this.id, { version: detail.entry.version, ...toBeerPayload(this.draft()) })
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: () => {
          this.savedNotice.saved(this.id);
          void this.router.navigate(['/brewer/entries']);
        },
        error: (error: unknown) => {
          this.saving.set(false);
          this.onSaveError(error instanceof ApiError ? error : null);
        },
      });
  }

  private onSaveError(error: ApiError | null): void {
    if (error?.status === 404) {
      this.phase.set('notFound');
    } else if (error?.urn === 'urn:birrapoint:concurrent-edit') {
      this.refuse({
        message:
          'No se han guardado los cambios: esta cerveza se ha cambiado en otro sitio. Puedes cargar los datos actuales; al hacerlo se sustituirá lo que has escrito.',
        conflict: true,
      });
    } else if (error?.urn === 'urn:birrapoint:entry-locked') {
      this.lockedOnSave.set(true);
      this.refuse({
        message: `No se han guardado los cambios. ${lockedMessage(error.extensions['reason'])}`,
      });
    } else if (error?.urn === 'urn:birrapoint:validation') {
      const { errors, unknown } = readFields(error);
      this.refuse({
        message: 'No se han guardado los cambios. Revisa los datos marcados.',
        errors,
        unknown,
      });
      // The organizer may have changed the categories while the form was open.
      if (errors.categoryId || errors.styleCode) {
        this.fetch(
          ({ categories }) => this.data.update((detail) => detail && { ...detail, categories }),
          // The problems already shown stay as they are.
          () => undefined,
        );
      }
    } else {
      this.refuse({
        message:
          'No se han podido guardar los cambios. Comprueba tu conexión e inténtalo de nuevo.',
      });
    }
  }

  private refuse(failure: Partial<Failure> & { message: string }): void {
    this.failure.set({ errors: {}, unknown: false, conflict: false, ...failure });
    afterNextRender(() => this.summary()?.nativeElement.focus(), { injector: this.injector });
  }

  private fetch(next: (detail: MyEntryDetail) => void, failed?: () => void): void {
    this.api
      .getMine(this.id)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next,
        error: (error: unknown) => {
          if (error instanceof ApiError && error.status === 404) {
            this.failure.set(null);
            this.phase.set('notFound');
          } else if (failed) {
            failed();
          } else if (this.phase() === 'loading') {
            this.phase.set('failed');
          } else {
            this.loadingCurrent.set(false);
            this.refuse({
              message: 'No se han podido cargar los datos. Inténtalo de nuevo.',
              conflict: this.failure()?.conflict,
            });
          }
        },
      });
  }

  private show(detail: MyEntryDetail): void {
    this.lockedOnSave.set(false);
    this.data.set(detail);
    this.draft.set(toDraft(detail));
    this.phase.set('ready');
  }

  private focusAfterRender(selector: string): void {
    afterNextRender(() => this.host.querySelector<HTMLElement>(selector)?.focus(), {
      injector: this.injector,
    });
  }
}
