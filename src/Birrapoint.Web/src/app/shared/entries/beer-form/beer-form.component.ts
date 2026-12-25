import { ChangeDetectionStrategy, Component, computed, input, model, signal } from '@angular/core';

import { BpInputComponent } from '../../components/bp-input/bp-input.component';
import { BpTextareaComponent } from '../../components/bp-textarea/bp-textarea.component';
import { BEER_FIELD_LABELS } from './beer.model';
import type { BeerCategory, BeerDraft, BeerErrors, BeerField, BeerLimits } from './beer.model';

const INGREDIENT_FIELDS = [
  'malts',
  'hops',
  'yeast',
  'otherIngredients',
  'entryInstructions',
] as const;
const OPTIONAL_FIELDS: BeerField[] = [
  'brewDate',
  'bottlingDate',
  'collaboratorEmails',
  ...INGREDIENT_FIELDS,
];

// The fields of one beer (FR-237). The host groups them and gives them a legend.
@Component({
  selector: 'bp-beer-form',
  imports: [BpInputComponent, BpTextareaComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <bp-input
      [id]="idPrefix() + '-beerName'"
      [label]="labels.beerName"
      [required]="true"
      [maxLength]="limits().beerName"
      [value]="beer().beerName"
      [hasError]="!!errors().beerName"
      [errorMessage]="errors().beerName ?? ''"
      (valueChange)="set('beerName', $event)"
    />

    <div class="select-field">
      <label [for]="idPrefix() + '-categoryId'"
        >{{ labels.categoryId }} <span class="req" aria-hidden="true">*</span></label
      >
      <select
        [id]="idPrefix() + '-categoryId'"
        required
        [attr.aria-invalid]="!!errors().categoryId"
        [attr.aria-describedby]="errors().categoryId ? idPrefix() + '-categoryId-error' : null"
        (change)="chooseCategory($any($event.target).value)"
      >
        <option value="" [selected]="!category()">Elige una categoría</option>
        @for (item of categories(); track item.id) {
          <option [value]="item.id" [selected]="item.id === beer().categoryId">
            {{ item.name }}
          </option>
        }
      </select>
      @if (errors().categoryId; as message) {
        <span class="error-text" [id]="idPrefix() + '-categoryId-error'">{{ message }}</span>
      }
    </div>

    <div class="select-field">
      <label [for]="idPrefix() + '-styleCode'"
        >{{ labels.styleCode }} <span class="req" aria-hidden="true">*</span></label
      >
      <select
        [id]="idPrefix() + '-styleCode'"
        required
        [attr.aria-invalid]="!!errors().styleCode"
        [attr.aria-describedby]="errors().styleCode ? idPrefix() + '-styleCode-error' : null"
        (change)="set('styleCode', $any($event.target).value)"
      >
        <option value="" [selected]="!beer().styleCode">
          {{ category() ? 'Elige un estilo' : 'Elige antes la categoría' }}
        </option>
        @for (style of category()?.styles ?? []; track style.code) {
          <option [value]="style.code" [selected]="style.code === beer().styleCode">
            {{ style.code }} — {{ style.name }}
          </option>
        }
      </select>
      @if (errors().styleCode; as message) {
        <span class="error-text" [id]="idPrefix() + '-styleCode-error'">{{ message }}</span>
      }
    </div>

    <bp-input
      [id]="idPrefix() + '-abvPercent'"
      [label]="labels.abvPercent"
      inputMode="decimal"
      [required]="true"
      [value]="beer().abvPercent"
      [hasError]="!!errors().abvPercent"
      [errorMessage]="errors().abvPercent ?? ''"
      (valueChange)="set('abvPercent', $event)"
    />

    <details [open]="open() || hasOptionalError()" (toggle)="open.set($any($event.target).open)">
      <summary>Datos opcionales</summary>
      <div class="optional">
        @for (field of dateFields; track field) {
          <bp-input
            type="date"
            [id]="idPrefix() + '-' + field"
            [label]="labels[field]"
            [value]="beer()[field]"
            [hasError]="!!errors()[field]"
            [errorMessage]="errors()[field] ?? ''"
            (valueChange)="set(field, $event)"
          />
        }
        @for (field of ingredientFields; track field) {
          <bp-textarea
            [id]="idPrefix() + '-' + field"
            [label]="labels[field]"
            [rows]="2"
            [hint]="field === 'entryInstructions' ? judgesHint : ''"
            [keepHint]="true"
            [maxLength]="limits()[field]"
            [value]="beer()[field]"
            [hasError]="!!errors()[field]"
            [errorMessage]="errors()[field] ?? ''"
            (valueChange)="set(field, $event)"
          />
        }
        <bp-input
          [id]="idPrefix() + '-collaboratorEmails'"
          [label]="labels.collaboratorEmails"
          inputMode="email"
          [hint]="'Separa las direcciones con comas. Máximo ' + limits().collaboratorsPerBeer + '.'"
          [value]="beer().collaboratorEmails"
          [hasError]="!!errors().collaboratorEmails"
          [errorMessage]="errors().collaboratorEmails ?? ''"
          (valueChange)="set('collaboratorEmails', $event)"
        />
      </div>
    </details>
  `,
  styles: `
    :host {
      display: block;
    }

    .select-field {
      margin-bottom: var(--spacing-5);
    }

    label {
      display: block;
      font-size: 0.875rem;
      font-weight: 600;
      margin-bottom: var(--spacing-2);
    }

    .req {
      color: var(--color-bp-danger-600);
    }

    select {
      width: 100%;
      min-height: 44px;
      padding: 0 var(--spacing-3);
      font: inherit;
      font-size: 1rem;
      color: var(--color-bp-text);
      background: var(--color-bp-surface);
      border: 1.5px solid var(--color-bp-border-strong);
      border-radius: var(--radius-md);
    }

    select[aria-invalid='true'] {
      border-color: var(--color-bp-danger-600);
      background: var(--color-bp-danger-50);
    }

    select:focus-visible,
    summary:focus-visible {
      outline: 2px solid var(--color-bp-cobre-700);
      outline-offset: 2px;
    }

    .error-text {
      display: block;
      margin-top: var(--spacing-2);
      font-size: 0.875rem;
      font-weight: 500;
      color: var(--color-bp-danger-600);
    }

    summary {
      display: list-item;
      min-height: 44px;
      line-height: 44px;
      cursor: pointer;
      font-weight: 600;
      color: var(--color-bp-cobre-700);
    }

    .optional {
      padding-top: var(--spacing-3);
    }
  `,
})
export class BeerFormComponent {
  readonly beer = model.required<BeerDraft>();
  readonly categories = input.required<BeerCategory[]>();
  readonly limits = input.required<BeerLimits>();
  readonly errors = input<BeerErrors>({});
  readonly idPrefix = input.required<string>();

  protected readonly labels = BEER_FIELD_LABELS;
  protected readonly dateFields = ['brewDate', 'bottlingDate'] as const;
  protected readonly ingredientFields = INGREDIENT_FIELDS;
  // The only free text of an entry that judges read, so it could break the blind tasting.
  protected readonly judgesHint =
    'Los jueces leerán este texto: no incluyas tu nombre ni el de tu cervecera.';
  protected readonly open = signal(false);

  protected readonly category = computed(() =>
    this.categories().find((item) => item.id === this.beer().categoryId),
  );
  protected readonly hasOptionalError = computed(() =>
    OPTIONAL_FIELDS.some((field) => this.errors()[field]),
  );

  protected set(field: BeerField, value: string): void {
    this.beer.set({ ...this.beer(), [field]: value });
  }

  // A style the new category does not allow is cleared.
  protected chooseCategory(categoryId: string): void {
    const styles = this.categories().find((item) => item.id === categoryId)?.styles ?? [];
    const { styleCode } = this.beer();
    this.beer.set({
      ...this.beer(),
      categoryId,
      styleCode: styles.some((style) => style.code === styleCode) ? styleCode : '',
    });
  }
}
