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

import { ApiError } from '../../../core/api/api-error';
import { BrewerEntriesApiService } from '../../../core/api/brewer-entries-api.service';
import type { BrewerDetails, EntryForm } from '../../../core/api/brewer-entries-api.service';
import { ExternalNavigation } from '../../../core/navigation/external-navigation.service';
import { afterLiveRegionRendered } from '../../../shared/a11y/after-live-region-rendered';
import { formatCents } from '../../../shared/competitions/price';
import { registrationMessage } from '../../../shared/competitions/public-competition-format';
import { BpButtonComponent } from '../../../shared/components/bp-button/bp-button.component';
import { BpInputComponent } from '../../../shared/components/bp-input/bp-input.component';
import { BpPublicPageComponent } from '../../../shared/components/bp-public-page/bp-public-page.component';
import { PUBLIC_PAGE_STYLES } from '../../../shared/components/bp-public-page/bp-public-page.styles';
import { BeerFormComponent } from '../../../shared/entries/beer-form/beer-form.component';
import {
  BEER_FIELD_LABELS,
  BEER_FIELDS,
  emptyBeer,
  toBeerPayload,
  validateBeer,
} from '../../../shared/entries/beer-form/beer.model';
import type { BeerDraft, BeerErrors } from '../../../shared/entries/beer-form/beer.model';
import { PRIVACY_TEXT, PRIVACY_TEXT_VERSION } from './privacy-text';
import {
  BREWER_FIELD_LABELS,
  CONSENT_MESSAGE,
  describeRefusal,
  PAYMENTS_PAUSED,
  readFieldErrors,
} from './registration-errors';
import type { BrewerField, FieldError } from './registration-errors';

const CHANGES_NOT_SAVED =
  'Tus cervezas ya estaban registradas con la primera versión que enviaste. Los cambios que hiciste después NO se han guardado. Puedes corregirlas en «Mis cervezas».';
const OUTDATED_TEXT =
  'El texto de privacidad ha cambiado. Recarga la página para leer la versión vigente antes de enviar (tendrás que escribir los datos de nuevo).';

interface BeerRow {
  key: number;
  draft: BeerDraft;
}

interface Failure {
  message: string;
  // `beer` is the row an item belongs to: its number changes when an earlier one is removed.
  items: { id: string; label: string; message: string; beer?: number }[];
  // The server refused something that belongs to no field of the form.
  unknown: boolean;
}

const EMPTY_BREWER: Record<BrewerField, string> = {
  fullName: '',
  acceMemberNumber: '',
  dateOfBirth: '',
  phone: '',
};

// Registration of a brewer's beers in one competition (US57, US58, FR-235 to FR-249).
@Component({
  selector: 'app-beer-registration',
  imports: [
    RouterLink,
    BpButtonComponent,
    BpInputComponent,
    BpPublicPageComponent,
    BeerFormComponent,
  ],
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { lang: 'es' },
  template: `
    <bp-public-page>
      <h1 id="page-title" tabindex="-1">Inscripción de cervezas</h1>

      @if (data(); as form) {
        <h2>{{ form.competitionName }}</h2>
      }
      <!-- Always in the DOM and empty at first: a live region only announces later changes. -->
      <p class="muted status" [class.error]="changesNotSaved()" role="status">{{ status() }}</p>

      @if (phase() === 'notFound') {
        <p><a routerLink="/concursos" class="text-link">Ver concursos publicados</a></p>
      } @else if (phase() === 'failed') {
        <p class="error" role="alert">
          No se ha podido cargar el formulario. Comprueba tu conexión e inténtalo de nuevo.
        </p>
        <button type="button" class="retry" (click)="load()">Reintentar</button>
      } @else if (data(); as form) {
        @if (phase() === 'paying') {
          <section class="card">
            <h2 #done tabindex="-1">Cervezas pendientes de pago</h2>
            <p>
              No estarán inscritas hasta que se confirme el pago. Guardamos sus plazas durante unos
              30 minutos.
            </p>
            <p>
              <a [routerLink]="['/brewer/payments', paymentId()]" class="text-link"
                >Ver el estado del pago</a
              >
            </p>
          </section>
        } @else if (phase() === 'done') {
          <section class="card">
            <h2 #done tabindex="-1">Cervezas registradas</h2>
            <ul>
              @for (entry of registered(); track entry.id) {
                <li>{{ entry.beerName }}</li>
              }
            </ul>
            @if (!changesNotSaved()) {
              <p>Te enviaremos un correo de confirmación a {{ form.email }}.</p>
            }
            <p><a routerLink="/brewer/entries" class="text-link">Ver mis cervezas</a></p>
            <button type="button" class="action" (click)="registerMore()">
              Inscribir más cervezas
            </button>
          </section>
        } @else if (!blocked()) {
          <form novalidate (submit)="send($event)">
            <div class="summary" role="alert" tabindex="-1" #summary>
              @if (failure(); as problem) {
                <div class="error">
                  <p>{{ problem.message }}</p>
                  @if (problem.unknown) {
                    <p>
                      Hay un dato que no se ha podido aceptar. Recarga la página y vuelve a
                      intentarlo.
                    </p>
                  }
                  @if (problem.items.length) {
                    <ul>
                      @for (item of problem.items; track item.id) {
                        <li>
                          <button type="button" class="summary-link" (click)="focus(item.id)">
                            {{ beerPrefix(item.beer) }}{{ item.label }}: {{ item.message }}
                          </button>
                        </li>
                      }
                    </ul>
                  }
                </div>
              }
            </div>

            <fieldset class="card">
              <legend>Tus datos</legend>
              <div class="email">
                <label for="brewer-email">Correo electrónico</label>
                <input id="brewer-email" type="email" readonly [value]="form.email" />
              </div>
              @for (item of brewerFields; track item.field) {
                <bp-input
                  [id]="'brewer-' + item.field"
                  [label]="brewerLabels[item.field]"
                  [type]="item.type"
                  [autocomplete]="item.autocomplete"
                  [required]="item.field === 'fullName'"
                  [maxLength]="item.field === 'dateOfBirth' ? null : form.limits[item.field]"
                  [value]="brewer()[item.field]"
                  [hasError]="!!errors()['brewer-' + item.field]"
                  [errorMessage]="errors()['brewer-' + item.field] ?? ''"
                  (valueChange)="setBrewer(item.field, $event)"
                />
              }
            </fieldset>

            @for (row of beers(); track row.key; let i = $index) {
              <fieldset class="card beer">
                <legend>Cerveza {{ i + 1 }}</legend>
                <bp-beer-form
                  [idPrefix]="'beer-' + row.key"
                  [categories]="form.categories"
                  [limits]="form.limits"
                  [errors]="beerErrors()[row.key] ?? {}"
                  [beer]="row.draft"
                  (beerChange)="setBeer(row.key, $event)"
                />
                @if (beers().length > 1) {
                  <bp-button
                    variant="secondary"
                    label="Quitar"
                    [ariaLabel]="'Quitar cerveza ' + (i + 1)"
                    (clicked)="removeBeer(i)"
                  />
                }
              </fieldset>
            }

            <p class="muted">
              Puedes inscribir
              {{ maxBeers() === 1 ? '1 cerveza' : 'hasta ' + maxBeers() + ' cervezas' }}
              en este envío.
            </p>
            @if (beers().length < maxBeers()) {
              <p>
                <bp-button variant="secondary" label="Añadir otra cerveza" (clicked)="addBeer()" />
              </p>
            }

            <section class="card" aria-labelledby="privacy-title">
              <h2 id="privacy-title">Privacidad</h2>
              <p class="notice">Texto provisional, pendiente de la redacción legal definitiva.</p>
              @for (paragraph of privacyText; track paragraph) {
                <p>{{ paragraph }}</p>
              }
              @if (outdatedText()) {
                <p class="error">{{ outdatedMessage }}</p>
              }
              <label class="consent">
                <input
                  id="consent"
                  type="checkbox"
                  required
                  [checked]="consent()"
                  [attr.aria-invalid]="!!errors()['consent']"
                  [attr.aria-describedby]="errors()['consent'] ? 'consent-error' : null"
                  (change)="consent.set($any($event.target).checked)"
                />
                <span>He leído y acepto el texto de privacidad</span>
              </label>
              @if (errors()['consent']; as message) {
                <p class="field-error" id="consent-error">{{ message }}</p>
              }
            </section>

            @if (form.pricePerBeerCents; as price) {
              <section class="card" aria-labelledby="amount-title">
                <h2 id="amount-title">Importe</h2>
                <p>
                  {{ beers().length }} × {{ cents(price) }} =
                  <strong>{{ cents(beers().length * price) }}</strong>
                </p>
                <p>
                  El pago se hace en la página segura de Stripe y lo recibe el organizador del
                  concurso. Guardamos tus plazas unos 30 minutos mientras pagas.
                </p>
              </section>
            }

            <bp-button
              type="submit"
              [label]="form.pricePerBeerCents ? 'Continuar al pago' : 'Enviar inscripción'"
              [block]="true"
              [loading]="sending()"
            />
          </form>
        }
        <p><a [routerLink]="['/concursos', slug]" class="text-link">Ver el concurso</a></p>
      }
    </bp-public-page>
  `,
  styles: [
    PUBLIC_PAGE_STYLES,
    `
      fieldset {
        min-width: 0;
        margin: 0 0 var(--spacing-4);
      }

      legend {
        font-family: 'Fraunces', serif;
        font-weight: 600;
        padding: 0 var(--spacing-2);
      }

      .status:not(:empty) {
        margin-bottom: var(--spacing-4);
      }

      .email {
        margin-bottom: var(--spacing-5);
      }

      .email label {
        display: block;
        font-size: 0.875rem;
        font-weight: 600;
        margin-bottom: var(--spacing-2);
      }

      .email input {
        width: 100%;
        min-height: 44px;
        padding: 0 var(--spacing-4);
        font: inherit;
        color: var(--color-bp-text-muted);
        background: var(--color-bp-hueso-100);
        border: 1.5px solid var(--color-bp-border-strong);
        border-radius: var(--radius-md);
      }

      .notice {
        font-weight: 700;
      }

      .consent {
        display: flex;
        gap: var(--spacing-3);
        align-items: center;
        min-height: 44px;
      }

      .consent input {
        flex: none;
        width: 20px;
        height: 20px;
        accent-color: var(--color-bp-cobre-600);
      }

      .field-error {
        color: var(--color-bp-danger-600);
        font-size: 0.875rem;
        margin: 0;
      }

      .summary ul {
        display: grid;
        gap: var(--spacing-2);
        padding: 0;
        margin-top: var(--spacing-2);
        list-style: none;
      }

      .card p + p,
      .card p + ul {
        margin-top: var(--spacing-3);
      }

      form > p {
        margin-bottom: var(--spacing-4);
      }

      .consent {
        margin-top: var(--spacing-4);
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

      input:focus-visible,
      .summary:focus-visible,
      .summary-link:focus-visible {
        outline: 2px solid var(--color-bp-cobre-700);
        outline-offset: 2px;
      }
    `,
  ],
})
export class BeerRegistrationComponent implements OnInit {
  private readonly api = inject(BrewerEntriesApiService);
  private readonly external = inject(ExternalNavigation);
  private readonly router = inject(Router);
  private readonly destroyRef = inject(DestroyRef);
  private readonly injector = inject(Injector);
  private readonly host: HTMLElement = inject(ElementRef).nativeElement;
  private readonly summary = viewChild<ElementRef<HTMLElement>>('summary');
  private readonly doneHeading = viewChild<ElementRef<HTMLElement>>('done');

  protected readonly slug = inject(ActivatedRoute).snapshot.paramMap.get('slug') ?? '';
  protected readonly cents = formatCents;
  protected readonly privacyText = PRIVACY_TEXT;
  protected readonly outdatedMessage = OUTDATED_TEXT;
  protected readonly brewerLabels = BREWER_FIELD_LABELS;
  protected readonly brewerFields = [
    { field: 'fullName', type: 'text', autocomplete: 'name' },
    { field: 'acceMemberNumber', type: 'text', autocomplete: 'off' },
    { field: 'dateOfBirth', type: 'date', autocomplete: 'bday' },
    { field: 'phone', type: 'tel', autocomplete: 'tel' },
  ] as const;

  protected readonly phase = signal<
    'loading' | 'notFound' | 'failed' | 'ready' | 'done' | 'paying'
  >('loading');
  protected readonly data = signal<EntryForm | null>(null);
  // Why the form is not offered. Set on load only: a later refusal keeps what was typed.
  protected readonly blocked = signal('');
  protected readonly brewer = signal(EMPTY_BREWER);
  protected readonly beers = signal<BeerRow[]>([]);
  protected readonly consent = signal(false);
  protected readonly sending = signal(false);
  protected readonly errors = signal<Partial<Record<string, string>>>({});
  protected readonly beerErrors = signal<Partial<Record<number, BeerErrors>>>({});
  protected readonly failure = signal<Failure | null>(null);
  protected readonly registered = signal<{ id: string; beerName: string }[]>([]);

  protected readonly paymentId = signal('');

  private readonly rendered = signal(false);
  private nextKey = 1;
  // One id per attempt: kept for retries, so a registration cannot happen twice (FR-243).
  private submissionId: string | null = null;
  // What was sent with that id and may have been stored.
  private sent: string[] = [];
  protected readonly changesNotSaved = signal(false);

  protected readonly outdatedText = computed(
    () => !!this.data() && this.data()!.consentVersion !== PRIVACY_TEXT_VERSION,
  );

  protected readonly maxBeers = computed(() => {
    const form = this.data();
    return form ? Math.min(form.beersLeft, form.placesLeft ?? form.beersLeft) : 0;
  });

  protected readonly status = computed(() => {
    if (!this.rendered()) {
      return '';
    }
    switch (this.phase()) {
      case 'loading':
        return 'Cargando formulario…';
      case 'notFound':
        return 'Este concurso ya no está disponible.';
      case 'paying':
        return this.changesNotSaved() ? CHANGES_NOT_SAVED : 'Te llevamos a la página de pago…';
      case 'done': {
        if (this.changesNotSaved()) {
          return CHANGES_NOT_SAVED;
        }
        const count = this.registered().length;
        return count === 1 ? 'Se ha registrado 1 cerveza.' : `Se han registrado ${count} cervezas.`;
      }
      case 'ready':
        return this.blocked();
      default:
        return '';
    }
  });

  constructor() {
    afterLiveRegionRendered(() => this.rendered.set(true));
  }

  ngOnInit(): void {
    this.load();
  }

  // Another form in the same competition, reloaded for its new margins.
  protected registerMore(): void {
    this.load();
    this.focusLater('page-title');
  }

  protected load(): void {
    this.data.set(null);
    this.phase.set('loading');
    this.api
      .getForm(this.slug)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (form) => this.start(form),
        error: (error: unknown) =>
          this.phase.set(error instanceof ApiError && error.status === 404 ? 'notFound' : 'failed'),
      });
  }

  protected setBrewer(field: BrewerField, value: string): void {
    this.brewer.update((brewer) => ({ ...brewer, [field]: value }));
  }

  protected setBeer(key: number, draft: BeerDraft): void {
    this.beers.update((rows) => rows.map((row) => (row.key === key ? { key, draft } : row)));
  }

  protected addBeer(): void {
    const row = this.newRow();
    this.beers.update((rows) => [...rows, row]);
    this.focusLater(`beer-${row.key}-beerName`);
  }

  protected beerPrefix(key: number | undefined): string {
    return key === undefined ? '' : `Cerveza ${this.beers().findIndex((r) => r.key === key) + 1}, `;
  }

  protected removeBeer(index: number): void {
    this.forgetErrors(this.beers()[index]!.key);
    this.beers.update((rows) => rows.filter((_, i) => i !== index));
    const neighbour = this.beers()[Math.max(0, index - 1)]!;
    this.focusLater(`beer-${neighbour.key}-beerName`);
  }

  protected focus(id: string): void {
    const element = this.host.querySelector<HTMLElement>(`#${id}`);
    // The field may sit in the collapsed optional part.
    element?.closest('details')?.setAttribute('open', '');
    element?.focus();
  }

  protected send(event: Event): void {
    event.preventDefault();
    const form = this.data();
    if (!form || this.sending()) {
      return;
    }
    const found = this.validate(form);
    if (found.length) {
      this.refuse('No se ha enviado la inscripción. Revisa los datos marcados.', found);
      return;
    }
    if (this.outdatedText()) {
      this.refuse(OUTDATED_TEXT);
      return;
    }

    this.clearErrors();
    this.sending.set(true);
    this.submissionId ??= crypto.randomUUID();
    const content = {
      brewer: this.brewerPayload(),
      beers: this.beers().map((row) => toBeerPayload(row.draft)),
      consent: { accepted: true as const, version: form.consentVersion },
      pricePerBeerCents: form.pricePerBeerCents ?? undefined,
    };
    const payload = JSON.stringify(content);
    this.sent.push(payload);
    this.api
      .register(this.slug, { submissionId: this.submissionId, ...content })
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: ({ entries, payment, alreadyRegistered }) => {
          this.changesNotSaved.set(alreadyRegistered && this.sent.some((s) => s !== payload));
          this.submissionId = null;
          this.sent = [];
          this.sending.set(false);
          this.registered.set(entries);
          if (payment) {
            this.pay(payment);
          } else {
            this.phase.set('done');
          }
          afterNextRender(() => this.doneHeading()?.nativeElement.focus(), {
            injector: this.injector,
          });
        },
        error: (error: unknown) => {
          this.sending.set(false);
          // A refusal stored nothing; without an answer the send may have been stored.
          if (
            error instanceof ApiError &&
            ((error.status >= 400 && error.status < 500) ||
              error.urn === 'urn:birrapoint:payments-unavailable')
          ) {
            this.sent.pop();
          }
          this.showRefusal(
            error instanceof ApiError ? error : new ApiError({ status: 0, title: '', urn: null }),
          );
        },
      });
  }

  // The form goes away first: coming back with the browser's button must not offer to send it again.
  private pay(payment: { id: string; checkoutUrl: string | null }): void {
    this.paymentId.set(payment.id);
    this.phase.set('paying');
    if (this.changesNotSaved()) {
      // The brewer decides whether to pay for the version that was stored.
      return;
    }
    if (payment.checkoutUrl) {
      this.external.go(payment.checkoutUrl);
    } else {
      void this.router.navigate(['/brewer/payments', payment.id]);
    }
  }

  private start(form: EntryForm): void {
    this.data.set(form);
    this.brewer.set({
      fullName: form.brewer.fullName ?? '',
      acceMemberNumber: form.brewer.acceMemberNumber ?? '',
      dateOfBirth: form.brewer.dateOfBirth ?? '',
      phone: form.brewer.phone ?? '',
    });
    this.beers.set([this.newRow()]);
    this.consent.set(false);
    this.clearErrors();
    this.blocked.set(this.blockedReason(form));
    this.phase.set('ready');
  }

  private blockedReason(form: EntryForm): string {
    if (!form.email) {
      return 'Tu cuenta no tiene correo electrónico. Añade uno a tu cuenta para poder inscribir cervezas.';
    }
    if (form.registrationState !== 'Open') {
      return registrationMessage(form.registrationState, null, null);
    }
    if (form.placesLeft === 0) {
      return registrationMessage('Full', null, null);
    }
    if (form.beersLeft <= 0) {
      return 'Ya has inscrito el máximo de cervezas por participante en este concurso.';
    }
    return form.paymentsPaused ? PAYMENTS_PAUSED : '';
  }

  private newRow(): BeerRow {
    return { key: this.nextKey++, draft: emptyBeer() };
  }

  private brewerPayload(): BrewerDetails {
    const { fullName, ...optional } = this.brewer();
    const filled = Object.entries(optional)
      .map(([field, value]) => [field, value.trim()])
      .filter(([, value]) => value !== '');
    return { fullName: fullName.trim(), ...Object.fromEntries(filled) };
  }

  private validate(form: EntryForm): FieldError[] {
    const found: FieldError[] = [];
    if (!this.brewer().fullName.trim()) {
      found.push({
        target: 'brewer',
        field: 'fullName',
        message: 'Escribe tu nombre y apellidos.',
      });
    }
    this.beers().forEach(({ draft }, index) => {
      const errors = validateBeer(draft, form.categories, form.limits, form.email ?? '');
      for (const field of BEER_FIELDS) {
        const message = errors[field];
        if (message) {
          found.push({ target: 'beer', index, field, message });
        }
      }
    });
    if (!this.consent()) {
      found.push({ target: 'consent', message: CONSENT_MESSAGE });
    }
    return found;
  }

  private showRefusal(error: ApiError): void {
    const { fields, unknown } = readFieldErrors(error);
    this.updateMargins(error);
    this.updatePrice(error);
    this.refuse(describeRefusal(error), fields, unknown);
    // The organizer may have changed the categories or the text while the form was open.
    const stale =
      unknown ||
      fields.some(
        (item) =>
          item.target === 'consent' ||
          (item.target === 'beer' && ['categoryId', 'styleCode'].includes(item.field)),
      );
    if (stale && error.urn === 'urn:birrapoint:validation') {
      this.api
        .getForm(this.slug)
        .pipe(takeUntilDestroyed(this.destroyRef))
        // If this fails the form stays as it was, with the refusal already shown.
        .subscribe({ next: (form) => this.data.set(form), error: () => undefined });
    }
  }

  private updateMargins(error: ApiError): void {
    const form = this.data();
    const available = error.extensions['available'];
    if (form && typeof available === 'number') {
      const margin =
        error.extensions['scope'] === 'brewer'
          ? { beersLeft: available }
          : { placesLeft: available };
      this.data.set({ ...form, ...margin });
    }
  }

  private updatePrice(error: ApiError): void {
    if (error.urn === 'urn:birrapoint:price-changed') {
      const price = error.extensions['pricePerBeerCents'];
      this.data.update(
        (form) => form && { ...form, pricePerBeerCents: typeof price === 'number' ? price : null },
      );
    }
  }

  private clearErrors(): void {
    this.errors.set({});
    this.beerErrors.set({});
    this.failure.set(null);
  }

  private refuse(message: string, fields: FieldError[] = [], unknown = false): void {
    const errors: Record<string, string> = {};
    const beerErrors: Record<number, BeerErrors> = {};
    const items: Failure['items'] = [];
    let unplaced = unknown;
    for (const item of fields) {
      if (item.target === 'consent') {
        errors['consent'] = item.message;
        items.push({ id: 'consent', label: 'Privacidad', message: item.message });
      } else if (item.target === 'brewer') {
        const id = `brewer-${item.field}`;
        errors[id] = item.message;
        items.push({ id, label: BREWER_FIELD_LABELS[item.field], message: item.message });
      } else {
        const row = this.beers()[item.index];
        unplaced ||= !row;
        if (row) {
          beerErrors[row.key] = { ...beerErrors[row.key], [item.field]: item.message };
          items.push({
            id: `beer-${row.key}-${item.field}`,
            label: BEER_FIELD_LABELS[item.field],
            message: item.message,
            beer: row.key,
          });
        }
      }
    }
    this.errors.set(errors);
    this.beerErrors.set(beerErrors);
    // Several keys may point to the same field.
    this.failure.set({
      message,
      items: [...new Map(items.map((i) => [i.id, i])).values()],
      unknown: unplaced,
    });
    afterNextRender(() => this.summary()?.nativeElement.focus(), { injector: this.injector });
  }

  // A removed beer takes its errors with it; with nothing left to fix, the refusal goes too.
  private forgetErrors(key: number): void {
    this.beerErrors.update((errors) => ({ ...errors, [key]: undefined }));
    const problem = this.failure();
    if (!problem) {
      return;
    }
    const items = problem.items.filter((item) => item.beer !== key);
    if (items.length !== problem.items.length) {
      this.failure.set(items.length || problem.unknown ? { ...problem, items } : null);
    }
  }

  private focusLater(id: string): void {
    afterNextRender(() => this.focus(id), { injector: this.injector });
  }
}
