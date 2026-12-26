import { ChangeDetectionStrategy, Component, computed, input, output } from '@angular/core';

import { ALLERGEN_LABEL, ALLERGENS, isDeclared, OTHER_ALLERGIES_MAX } from './allergies';
import type { Allergen, AllergyDraft, AllergyErrors } from './allergies';
import { ALLERGY_CONSENT_TEXT } from './allergy-consent-text';

// The allergy question with its explicit consent (FR-251 to FR-253), used when applying and when
// correcting an application.
@Component({
  selector: 'app-allergies-field',
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { lang: 'es' },
  template: `
    <fieldset [attr.aria-describedby]="idPrefix() + '-help'">
      <legend>Alergias e intolerancias</legend>
      <p class="help" [id]="idPrefix() + '-help'">
        Es opcional. Sirve para tener en cuenta lo que no puedes catar al preparar las mesas. Solo
        la organización de este concurso puede ver tu respuesta.
      </p>

      <ul>
        @for (allergen of allergens; track allergen) {
          <li>
            <label class="option">
              <input
                type="checkbox"
                [id]="idPrefix() + '-' + allergen"
                [checked]="value().allergens.includes(allergen)"
                [attr.aria-describedby]="
                  errors().allergens ? idPrefix() + '-allergens-error' : null
                "
                (change)="toggle(allergen, $any($event.target).checked)"
              />
              <span>{{ labels[allergen] }}</span>
            </label>
          </li>
        }
      </ul>
      @if (errors().allergens; as message) {
        <p class="field-error" [id]="idPrefix() + '-allergens-error'">{{ message }}</p>
      }

      <label class="other" [for]="idPrefix() + '-other'">Otras alergias o intolerancias</label>
      <input
        type="text"
        [id]="idPrefix() + '-other'"
        [attr.maxlength]="otherMax"
        [value]="value().other"
        [attr.aria-invalid]="!!errors().other"
        [attr.aria-describedby]="errors().other ? idPrefix() + '-other-error' : null"
        (input)="change({ other: $any($event.target).value })"
      />
      @if (errors().other; as message) {
        <p class="field-error" [id]="idPrefix() + '-other-error'">{{ message }}</p>
      }

      @if (declared()) {
        <label class="option consent">
          <input
            type="checkbox"
            [id]="idPrefix() + '-consent'"
            [checked]="value().consent"
            [attr.aria-invalid]="!!errors().consent"
            [attr.aria-describedby]="errors().consent ? idPrefix() + '-consent-error' : null"
            (change)="change({ consent: $any($event.target).checked })"
          />
          <span>{{ consentText }}</span>
        </label>
        @if (errors().consent; as message) {
          <p class="field-error" [id]="idPrefix() + '-consent-error'">{{ message }}</p>
        }
      }
    </fieldset>
  `,
  styles: `
    fieldset {
      border: 0;
      margin: 0 0 var(--spacing-5);
      padding: 0;
      min-width: 0;
    }

    legend {
      font-weight: 600;
      padding: 0;
    }

    .help {
      margin: var(--spacing-1) 0 var(--spacing-2);
      color: var(--color-bp-text-muted);
      font-size: 0.875rem;
    }

    ul {
      list-style: none;
      margin: 0 0 var(--spacing-3);
      padding: 0;
      display: grid;
      grid-template-columns: repeat(auto-fill, minmax(13rem, 1fr));
      column-gap: var(--spacing-3);
    }

    .option {
      display: flex;
      align-items: center;
      gap: var(--spacing-3);
      min-height: 44px;
    }

    input[type='checkbox'] {
      width: 1.25rem;
      height: 1.25rem;
      flex: none;
      accent-color: var(--color-bp-cobre-700);
    }

    .other {
      display: block;
      font-size: 0.875rem;
      font-weight: 600;
      margin-bottom: var(--spacing-2);
    }

    input[type='text'] {
      width: 100%;
      min-height: 44px;
      padding: 0 var(--spacing-4);
      font: inherit;
      color: var(--color-bp-text);
      background: var(--color-bp-surface);
      border: 1.5px solid var(--color-bp-border-strong);
      border-radius: var(--radius-md);
    }

    input[aria-invalid='true'] {
      outline: 2px solid var(--color-bp-danger-600);
    }

    input:focus-visible {
      outline: 2px solid var(--color-bp-cobre-700);
      outline-offset: 2px;
    }

    .consent {
      margin-top: var(--spacing-3);
      align-items: flex-start;
    }

    .field-error {
      margin: var(--spacing-1) 0 0;
      font-size: 0.875rem;
      font-weight: 500;
      color: var(--color-bp-danger-600);
    }
  `,
})
export class AllergiesFieldComponent {
  readonly value = input.required<AllergyDraft>();
  // Keeps ids unique when several of these can be on a page.
  readonly idPrefix = input.required<string>();
  readonly errors = input<AllergyErrors>({});
  readonly valueChange = output<AllergyDraft>();

  protected readonly allergens = ALLERGENS;
  protected readonly labels = ALLERGEN_LABEL;
  protected readonly otherMax = OTHER_ALLERGIES_MAX;
  protected readonly consentText = ALLERGY_CONSENT_TEXT;
  protected readonly declared = computed(() => isDeclared(this.value()));

  protected toggle(allergen: Allergen, checked: boolean): void {
    this.change({
      allergens: ALLERGENS.filter((item) =>
        item === allergen ? checked : this.value().allergens.includes(item),
      ),
    });
  }

  protected change(patch: Partial<AllergyDraft>): void {
    const next = { ...this.value(), ...patch };
    // Nothing declared means nothing was consented to: a later answer asks again.
    this.valueChange.emit(isDeclared(next) ? next : { ...next, consent: false });
  }
}
