import {
  ChangeDetectionStrategy,
  Component,
  computed,
  effect,
  ElementRef,
  inject,
  input,
  output,
  signal,
} from '@angular/core';
import { FormControl, FormGroup, ReactiveFormsModule, Validators } from '@angular/forms';
import type { AbstractControl, ValidationErrors } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';

import { asApiError } from '../../../core/api/api-error';
import type { ApiError } from '../../../core/api/api-error';
import { errorMessage, fieldMessages } from '../../../core/api/error-messages';
import { CompetitionsApiService } from '../../../core/api/competitions-api.service';
import type {
  CompetitionDetail,
  CompetitionPayload,
} from '../../../core/api/competitions-api.service';
import { describeMissingForPublication } from '../../../core/api/publication-missing';
import { parsePrice, toPriceText } from '../../../shared/competitions/price';
import { BpButtonComponent } from '../../../shared/components/bp-button/bp-button.component';
import { BpStepActionsComponent } from '../../../shared/components/bp-step-actions/bp-step-actions.component';
import { BpInputComponent } from '../../../shared/components/bp-input/bp-input.component';
import { BpTextareaComponent } from '../../../shared/components/bp-textarea/bp-textarea.component';
import { BpAlertComponent } from '../../../shared/components/bp-alert/bp-alert.component';

function registrationEndNotBeforeStart(group: AbstractControl): ValidationErrors | null {
  const start = group.get('registrationStart')?.value as string;
  const end = group.get('registrationEnd')?.value as string;
  if (!start || !end) {
    return null;
  }
  return end >= start ? null : { registrationEndBeforeStart: true };
}

function validPrice(control: AbstractControl): ValidationErrors | null {
  return parsePrice(String(control.value ?? '')) === 'invalid' ? { price: true } : null;
}

type BasicFields = Pick<CompetitionPayload, 'name' | 'venue' | 'startDate' | 'endDate'>;

function extractBasicFields(detail: CompetitionDetail | null): BasicFields {
  return {
    name: detail?.name ?? '',
    venue: detail?.venue ?? '',
    startDate: detail?.startDate ?? '',
    endDate: detail?.endDate ?? '',
  };
}

const FIELD_MESSAGES = {
  description: 'Revisa la descripción.',
  logoUrl: 'Revisa la dirección del logo.',
  entryLimit: 'Revisa el límite de inscripciones: debe ser mayor que cero.',
  pricePerBeerCents: 'Revisa el precio: debe estar entre 0,50 € y 500 €.',
  registrationStart: 'Revisa el inicio de inscripciones.',
  registrationEnd: 'Revisa el fin de inscripciones: debe ser igual o posterior al inicio.',
};

@Component({
  selector: 'app-details-step',
  imports: [
    ReactiveFormsModule,
    RouterLink,
    BpButtonComponent,
    BpStepActionsComponent,
    BpInputComponent,
    BpTextareaComponent,
    BpAlertComponent,
  ],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <p class="step-lead">
      Todo esto es opcional y puedes volver a editarlo cuando quieras mientras la competición esté
      en borrador.
    </p>

    <form [formGroup]="form" (ngSubmit)="onSaveDraft()">
      <div class="step-form">
        <bp-textarea
          id="details-description"
          label="Descripción"
          formControlName="description"
          placeholder="Cuéntale a jueces y participantes de qué va esta competición…"
          [hasError]="!!fieldError('description')"
          [errorMessage]="fieldError('description') || ''"
        ></bp-textarea>

        <bp-input
          id="details-logo"
          label="URL del logo"
          type="url"
          formControlName="logoUrl"
          placeholder="https://…"
          [hasError]="!!fieldError('logoUrl')"
          [errorMessage]="fieldError('logoUrl') || ''"
        ></bp-input>

        <bp-input
          id="details-entry-limit"
          label="Límite de inscripciones"
          type="number"
          [min]="1"
          formControlName="entryLimit"
          placeholder="Sin límite"
          hint="Deja en blanco si no quieres poner tope."
          [hasError]="!!fieldError('entryLimit') || !!form.controls.entryLimit.errors?.['min']"
          [errorMessage]="
            fieldError('entryLimit') ||
            (form.controls.entryLimit.errors?.['min'] ? 'Debe ser mayor que cero.' : '')
          "
        ></bp-input>

        <bp-input
          id="details-price"
          label="Precio por cerveza (€)"
          inputMode="decimal"
          formControlName="pricePerBeer"
          placeholder="Gratis"
          hint="Deja en blanco si es gratis. Para cobrar necesitas una cuenta de Stripe conectada en «Cobros». El precio no se podrá cambiar cuando haya cervezas inscritas."
          [hasError]="!!fieldError('pricePerBeerCents') || form.controls.pricePerBeer.invalid"
          [errorMessage]="
            form.controls.pricePerBeer.invalid
              ? 'Escribe un precio entre 0,50 € y 500 €, o deja el campo en blanco si es gratis.'
              : fieldError('pricePerBeerCents') || ''
          "
        ></bp-input>

        <div class="field-row">
          <bp-input
            id="details-reg-start"
            label="Inicio de inscripciones"
            type="date"
            formControlName="registrationStart"
            [hasError]="!!fieldError('registrationStart')"
            [errorMessage]="fieldError('registrationStart') || ''"
          ></bp-input>

          <bp-input
            id="details-reg-end"
            label="Fin de inscripciones"
            type="date"
            formControlName="registrationEnd"
            [hasError]="
              !!fieldError('registrationEnd') || form.errors?.['registrationEndBeforeStart']
            "
            [errorMessage]="
              fieldError('registrationEnd') ||
              (form.errors?.['registrationEndBeforeStart']
                ? 'Debe ser igual o posterior al inicio de inscripciones.'
                : '')
            "
          ></bp-input>
        </div>

        @if (bannerError(); as message) {
          <bp-alert type="error" title="No hemos podido guardar"
            >{{ message }}
            @if (needsAccount()) {
              <a routerLink="/organizer/payments" class="account-link">Ir a Cobros</a>
            }
          </bp-alert>
        }
      </div>

      <!-- Every field on this step is optional, so "Siguiente" is never blocked: an invalid value
           is simply left unsaved and the step advances anyway, unless a new price would be lost
           with it (see onSaveDraft()). Disabling it would trap the
           organizer with no way forward short of blanking the offending field. -->
      <bp-step-actions nextType="submit" [nextLoading]="submitting()" (back)="back.emit()">
        @if (!readOnly()) {
          <bp-button
            type="button"
            label="Guardar borrador"
            variant="secondary"
            [loading]="submitting()"
            [disabled]="form.invalid"
            (clicked)="onSaveAndLeave()"
          ></bp-button>
        }
      </bp-step-actions>
    </form>
  `,
  styles: [
    `
      .step-lead {
        margin: 0 0 var(--spacing-6);
        color: var(--color-bp-text-muted);
        font-size: 0.9375rem;
        max-width: 40rem;
        margin-inline: auto;
      }

      /* The wizard shell is full width now, so form steps keep their own readable measure
         here instead of relying on a narrow shell. The action bar stays outside this wrapper: it
         is the card's footer and spans the card's full width on every step. */
      .step-form {
        display: flex;
        flex-direction: column;
        gap: var(--spacing-4);
        max-width: 40rem;
        margin-inline: auto;
      }

      /* The paired date fields sit side by side. This replaces the earlier .form-grid, which the
         templates stopped using — leaving .field-row with no rule at all, so the dates stacked. */
      .field-row {
        display: grid;
        grid-template-columns: 1fr 1fr;
        column-gap: var(--spacing-4);
      }

      .account-link {
        font-weight: 600;
        text-decoration: underline;
      }

      @media (max-width: 768px) {
        .field-row {
          grid-template-columns: 1fr;
        }
      }
    `,
  ],
})
export class DetailsStepComponent {
  private readonly api = inject(CompetitionsApiService);
  private readonly router = inject(Router);
  private readonly host: HTMLElement = inject(ElementRef).nativeElement;

  readonly competitionId = input.required<string>();
  readonly initialValue = input<CompetitionDetail | null>(null);
  // FR-061 / Session 2026-09-19 clarification: the wizard is read-only once the competition is
  // InEvaluation or Finalized. Every field stays visible but disabled, mutating actions are
  // hidden, and "Siguiente" advances without persisting (see onSaveDraft()).
  readonly readOnly = input(false);
  readonly saved = output<CompetitionDetail>();
  readonly back = output<void>();
  // See basics-step.component.ts for why this is driven off FormGroup.dirty via valueChanges
  // rather than an effect() over initialValue: patchValue never marks a control dirty.
  readonly dirtyChange = output<boolean>();

  protected readonly form = new FormGroup(
    {
      description: new FormControl(''),
      logoUrl: new FormControl(''),
      entryLimit: new FormControl<number | null>(null, { validators: [Validators.min(1)] }),
      registrationStart: new FormControl(''),
      registrationEnd: new FormControl(''),
      pricePerBeer: new FormControl('', { validators: [validPrice] }),
    },
    { validators: [registrationEndNotBeforeStart] },
  );

  protected readonly submitting = signal(false);
  protected readonly apiError = signal<ApiError | null>(null);
  private readonly rejected = computed(() => fieldMessages(this.apiError(), FIELD_MESSAGES));

  constructor() {
    effect(() => {
      const value = this.initialValue();
      if (value) {
        this.form.patchValue({
          description: value.description ?? '',
          logoUrl: value.logoUrl ?? '',
          entryLimit: value.entryLimit,
          registrationStart: value.registrationStart ?? '',
          registrationEnd: value.registrationEnd ?? '',
          pricePerBeer: toPriceText(value.pricePerBeerCents ?? null),
        });
      }
    });

    this.form.valueChanges.subscribe(() => {
      this.dirtyChange.emit(this.form.dirty);
    });

    effect(() => {
      if (this.readOnly()) {
        this.form.disable({ emitEvent: false });
      } else {
        this.form.enable({ emitEvent: false });
      }
    });
  }

  protected fieldError(field: keyof typeof FIELD_MESSAGES): string | null {
    return this.rejected().fields[field] ?? null;
  }

  protected bannerError(): string | null {
    const error = this.apiError();
    // A field with its message next to it needs no banner; one of another step does (FR-378).
    if (!error || (error.errors && !this.rejected().other)) {
      return null;
    }
    // FR-185: a published competition cannot lose its registration window.
    if (error.urn === 'urn:birrapoint:publication-incomplete') {
      return `Una competición publicada necesita ${describeMissingForPublication(error)}.`;
    }
    return errorMessage(error);
  }

  protected needsAccount(): boolean {
    return this.apiError()?.urn === 'urn:birrapoint:payment-account-required';
  }

  // The action bar's forward button: save, then let the wizard advance to step 3. Every field here
  // is optional, so an invalid value never blocks the way forward — it is left unsaved and the
  // step advances with whatever was already persisted. Without this, removing [nextDisabled] would
  // just turn "Siguiente" into a dead button on an invalid form.
  protected onSaveDraft(): void {
    if (this.readOnly()) {
      const current = this.initialValue();
      if (current) {
        this.saved.emit(current);
      }
      return;
    }
    if (this.submitting()) {
      return;
    }
    // The exception: with a new price lost, the competition could be published for free.
    if (this.form.invalid && this.form.controls.pricePerBeer.dirty) {
      this.host.querySelector<HTMLElement>('[aria-invalid="true"]')?.focus();
      return;
    }
    if (this.form.invalid) {
      const current = this.initialValue();
      if (current) {
        this.saved.emit(current);
      }
      return;
    }
    this.save((detail) => this.saved.emit(detail));
  }

  // The centre "Guardar borrador" — same PUT, but the organizer leaves the wizard instead of
  // advancing. Mirrors basics-step/categories-step so the button means one thing in every step.
  protected onSaveAndLeave(): void {
    this.save(() => this.router.navigateByUrl('/organizer/dashboard'));
  }

  private save(onSuccess: (detail: CompetitionDetail) => void): void {
    if (this.form.invalid || this.submitting()) {
      return;
    }

    this.submitting.set(true);
    this.apiError.set(null);

    const raw = this.form.getRawValue();
    const price = parsePrice(raw.pricePerBeer ?? '');
    const payload: CompetitionPayload = {
      ...extractBasicFields(this.initialValue()),
      description: raw.description ? raw.description : undefined,
      logoUrl: raw.logoUrl ? raw.logoUrl : undefined,
      entryLimit: raw.entryLimit ?? undefined,
      registrationStart: raw.registrationStart ? raw.registrationStart : undefined,
      registrationEnd: raw.registrationEnd ? raw.registrationEnd : undefined,
      pricePerBeerCents: typeof price === 'number' ? price : undefined,
    };

    this.api.update(this.competitionId(), payload).subscribe({
      next: (detail) => {
        this.submitting.set(false);
        onSuccess(detail);
      },
      error: (error: unknown) => {
        this.submitting.set(false);
        this.apiError.set(asApiError(error));
      },
    });
  }
}
