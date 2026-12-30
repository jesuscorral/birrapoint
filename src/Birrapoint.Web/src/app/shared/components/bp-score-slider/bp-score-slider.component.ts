import {
  ChangeDetectionStrategy,
  Component,
  computed,
  forwardRef,
  input,
  signal,
} from '@angular/core';
import { ControlValueAccessor, NG_VALUE_ACCESSOR } from '@angular/forms';

const NOT_SCORED = 'Sin puntuar';

/** Keys that move the bar towards its start. */
const KEYS_TO_START = new Set(['Home', 'ArrowLeft', 'ArrowDown', 'PageDown']);

// Score of a section, from 0 to its maximum (FR-364). A range control always has a value, so "not
// scored" (null) is kept here and shown in words: a judge who never touched the bar has not given
// a 0 (FR-366).
@Component({
  selector: 'bp-score-slider',
  changeDetection: ChangeDetectionStrategy.OnPush,
  // Angular also reflects a static id="x" onto the host; only the control may have it.
  host: { '[attr.id]': 'null' },
  template: `
    <div class="score">
      <div class="score__header">
        <!-- Not a label element: it passes its taps to the bar, which would give a 0. -->
        <span class="score__label" [id]="id() + '-label'"
          >{{ label() }} <span class="score__required" aria-hidden="true">*</span></span
        >
        <!-- The control announces the same through aria-valuetext. -->
        <span
          class="score__value"
          [class.score__value--empty]="score() === null"
          aria-hidden="true"
        >
          @if (score() === null) {
            {{ notScored }}
          } @else {
            {{ score() }}/{{ max() }}
          }
        </span>
      </div>
      <input
        type="range"
        min="0"
        step="1"
        [max]="max()"
        [id]="id()"
        [attr.aria-labelledby]="id() + '-label'"
        [class.is-empty]="score() === null"
        [disabled]="disabled()"
        [value]="score() ?? 0"
        [attr.aria-valuetext]="valueText()"
        [attr.aria-invalid]="hasError()"
        [attr.aria-describedby]="hasError() && errorMessage() ? id() + '-error' : null"
        (input)="onInput($event)"
        (pointerdown)="onPointerDown($event)"
        (pointercancel)="pressed = false"
        (pointerup)="onPointerUp()"
        (click)="scoreZeroIfEmpty()"
        (keydown)="onKeydown($event)"
        (blur)="onTouched()"
      />
      <div class="score__range" aria-hidden="true">
        <span>0</span>
        <span>{{ max() }}</span>
      </div>
      @if (hasError() && errorMessage()) {
        <p class="score__error" [id]="id() + '-error'">{{ errorMessage() }}</p>
      }
    </div>
  `,
  styles: `
    .score {
      margin-bottom: var(--spacing-5);
    }

    .score__header {
      display: flex;
      flex-wrap: wrap;
      align-items: baseline;
      justify-content: space-between;
      gap: var(--spacing-1) var(--spacing-3);
    }

    .score__label {
      font-size: 0.875rem;
      font-weight: 600;
      color: var(--color-bp-text);
    }

    .score__required {
      color: var(--color-bp-danger-600);
    }

    .score__value {
      font-size: 1.5rem;
      font-weight: 700;
      line-height: 2rem;
      font-variant-numeric: tabular-nums;
      color: var(--color-bp-cobre-700);
    }

    .score__value--empty {
      font-size: 0.875rem;
      font-weight: 600;
      color: var(--color-bp-text-muted);
    }

    input {
      display: block;
      width: 100%;
      min-height: 44px;
      margin: 0;
      /* A lighter colour makes Chromium paint the rest of the bar almost black. */
      accent-color: var(--color-bp-cobre-700);
      cursor: pointer;
      /* A finger that scrolls the sheet does not change the score. */
      touch-action: pan-y;
    }

    input.is-empty {
      accent-color: var(--color-bp-text-muted);
    }

    input:focus-visible {
      outline: 2px solid var(--color-bp-cobre-700);
      outline-offset: 2px;
      border-radius: var(--radius-sm);
    }

    input:disabled {
      cursor: not-allowed;
    }

    .score__range {
      display: flex;
      justify-content: space-between;
      padding: 0 2px;
      font-size: 0.75rem;
      color: var(--color-bp-text-muted);
    }

    .score__error {
      margin: var(--spacing-1) 0 0;
      font-size: 0.875rem;
      font-weight: 600;
      color: var(--color-bp-danger-600);
    }
  `,
  providers: [
    {
      provide: NG_VALUE_ACCESSOR,
      useExisting: forwardRef(() => BpScoreSliderComponent),
      multi: true,
    },
  ],
})
export class BpScoreSliderComponent implements ControlValueAccessor {
  readonly id = input.required<string>();
  readonly label = input.required<string>();
  readonly max = input.required<number>();
  readonly hasError = input(false);
  readonly errorMessage = input('');

  protected readonly notScored = NOT_SCORED;
  protected readonly score = signal<number | null>(null);
  protected readonly disabled = signal(false);
  protected readonly valueText = computed(() => {
    const score = this.score();
    return score === null ? `${NOT_SCORED}, máximo ${this.max()}` : `${score} de ${this.max()}`;
  });

  /** The main button, or a finger, went down on the bar and is still there. */
  protected pressed = false;

  private onChange: (value: number | null) => void = () => undefined;
  protected onTouched: () => void = () => undefined;

  writeValue(value: number | null | undefined): void {
    this.score.set(value ?? null);
  }

  registerOnChange(onChange: (value: number | null) => void): void {
    this.onChange = onChange;
  }

  registerOnTouched(onTouched: () => void): void {
    this.onTouched = onTouched;
  }

  setDisabledState(disabled: boolean): void {
    this.disabled.set(disabled);
  }

  protected onInput(event: Event): void {
    this.give((event.target as HTMLInputElement).valueAsNumber);
  }

  protected onPointerDown(event: PointerEvent): void {
    this.pressed = event.button === 0;
  }

  protected onPointerUp(): void {
    if (this.pressed) {
      this.scoreZeroIfEmpty();
    }
    this.pressed = false;
  }

  // The bar already rests on 0, so choosing it is not a change and the browser says nothing.
  // A finger sends pointerup but no click; assistive technology may send only the click. Scrolling
  // the page over the bar ends in pointercancel, so it scores nothing.
  protected scoreZeroIfEmpty(): void {
    if (this.score() === null) {
      this.give(0);
    }
  }

  protected onKeydown(event: KeyboardEvent): void {
    if (KEYS_TO_START.has(event.key)) {
      this.scoreZeroIfEmpty();
    }
  }

  private give(score: number): void {
    this.score.set(score);
    this.onChange(score);
  }
}
