import {
  ChangeDetectionStrategy,
  ChangeDetectorRef,
  Component,
  ElementRef,
  Input,
  ViewChild,
  computed,
  forwardRef,
  inject,
  input,
  output,
} from '@angular/core';
import { ControlValueAccessor, NG_VALUE_ACCESSOR } from '@angular/forms';

@Component({
  selector: 'bp-input',
  standalone: true,
  changeDetection: ChangeDetectionStrategy.OnPush,
  // A static `id="x"` attribute on <bp-input> (the common case — most consumers don't bind it)
  // is reflected by Angular onto this host element as a real DOM attribute, in addition to
  // initializing the `id` input below — producing a second element with the same id as the
  // inner <input id="x"> and breaking `label[for]` association. Null it out so only the actual
  // focusable control keeps the id.
  host: { '[attr.id]': 'null' },
  template: `
    <div class="field">
      @if (label()) {
        <label class="field__label" [for]="id()">
          {{ label() }}
          @if (required()) {
            <span class="req" aria-hidden="true">*</span>
          }
        </label>
      }
      <div class="field__control">
        <input
          #input
          [class]="inputClasses()"
          [type]="showPassword ? 'text' : type()"
          [id]="id()"
          [placeholder]="placeholder()"
          [required]="required()"
          [attr.maxlength]="maxLength()"
          [disabled]="disabled"
          [value]="value"
          [attr.min]="min()"
          [attr.max]="max()"
          [attr.inputmode]="inputMode()"
          [attr.autocomplete]="autocomplete()"
          (input)="onInput($event)"
          (blur)="onBlur()"
          [attr.aria-invalid]="hasError()"
          [attr.aria-describedby]="hasError() ? id() + '-error' : hint() ? id() + '-hint' : null"
        />
        @if (type() === 'password') {
          <button
            class="field__action"
            type="button"
            (click)="togglePassword()"
            [attr.aria-pressed]="showPassword"
          >
            {{ showPassword ? 'Ocultar' : 'Mostrar' }}
          </button>
        }
      </div>
      @if (hint() && !hasError()) {
        <span class="field__hint" [id]="id() + '-hint'">
          {{ hint() }}
        </span>
      }
      @if (hasError() && errorMessage()) {
        <span class="field__error" [id]="id() + '-error'">
          <svg
            class="error-icon"
            width="14"
            height="14"
            viewBox="0 0 24 24"
            fill="none"
            stroke="currentColor"
            stroke-width="2.5"
            stroke-linecap="round"
            aria-hidden="true"
          >
            <circle cx="12" cy="12" r="9" />
            <path d="M12 7v6M12 16.5v.01" />
          </svg>
          {{ errorMessage() }}
        </span>
      }
    </div>
  `,
  styles: [
    `
      .field {
        margin-bottom: var(--spacing-5);
      }

      .field__label {
        display: block;
        font-size: 0.875rem;
        font-weight: 600;
        color: var(--color-bp-text);
        margin-bottom: var(--spacing-2);
      }

      .req {
        color: var(--color-bp-danger-600);
        margin-left: 2px;
      }

      .field__control {
        position: relative;
        display: flex;
        align-items: center;
      }

      input {
        width: 100%;
        min-height: 44px;
        padding: 0 var(--spacing-4);
        font: inherit;
        font-size: 1rem;
        color: var(--color-bp-text);
        background: var(--color-bp-surface);
        border: 1.5px solid var(--color-bp-border-strong);
        border-radius: var(--radius-md);
        transition:
          border-color 0.15s ease,
          box-shadow 0.15s ease;
      }

      input::placeholder {
        color: var(--color-bp-text-subtle);
      }

      input:hover {
        border-color: var(--color-bp-verde-400);
      }

      input:focus {
        outline: none;
        border-color: var(--color-bp-cobre-500);
        box-shadow: 0 0 0 3px var(--color-bp-focus-halo);
      }

      input[aria-invalid='true'] {
        border-color: var(--color-bp-danger-600);
        background: var(--color-bp-danger-50);
      }

      input[aria-invalid='true']:focus {
        box-shadow: 0 0 0 3px var(--color-bp-focus-halo-danger);
      }

      input:disabled {
        background: var(--color-bp-hueso-100);
        color: var(--color-bp-text-subtle);
        cursor: not-allowed;
      }

      input.with-action {
        padding-right: 3.25rem;
      }

      .field__action {
        position: absolute;
        right: 6px;
        height: 34px;
        min-height: 0;
        padding: 0 var(--spacing-3);
        font-size: 0.75rem;
        font-weight: 600;
        color: var(--color-bp-text-muted);
        background: transparent;
        border: 0;
        border-radius: var(--radius-sm);
        cursor: pointer;
      }

      .field__action:hover {
        background: var(--color-bp-hueso-100);
        color: var(--color-bp-text);
      }

      .field__action:focus-visible {
        outline: 2px solid var(--color-bp-cobre-500);
        outline-offset: 2px;
      }

      .field__hint {
        display: block;
        margin-top: var(--spacing-2);
        font-size: 0.875rem;
        color: var(--color-bp-text-muted);
      }

      .field__error {
        display: flex;
        align-items: flex-start;
        gap: 6px;
        margin-top: var(--spacing-2);
        font-size: 0.875rem;
        font-weight: 500;
        color: var(--color-bp-danger-600);
      }

      .error-icon {
        flex: none;
        margin-top: 3px;
      }
    `,
  ],
  providers: [
    {
      provide: NG_VALUE_ACCESSOR,
      useExisting: forwardRef(() => BpInputComponent),
      multi: true,
    },
  ],
})
export class BpInputComponent implements ControlValueAccessor {
  private readonly cdr = inject(ChangeDetectorRef);

  @ViewChild('input') inputElement!: ElementRef<HTMLInputElement>;

  readonly id = input('bp-input-' + Math.random().toString(36).slice(2, 11));
  readonly label = input('');
  readonly type = input<'text' | 'email' | 'password' | 'tel' | 'url' | 'date' | 'number'>('text');
  readonly placeholder = input('');
  readonly required = input(false);
  readonly hint = input('');
  readonly hasError = input(false);
  readonly errorMessage = input('');
  readonly maxLength = input<number | null>(null);
  readonly min = input<number | null>(null);
  readonly max = input<number | null>(null);
  readonly inputMode = input<'decimal' | 'email' | null>(null);
  readonly autocomplete = input<string | null>(null);

  // Written imperatively by ControlValueAccessor.writeValue()/setDisabledState() (Reactive Forms
  // integration) — cannot be a signal input(), which is read-only from outside the component.
  @Input() value = '';
  @Input() disabled = false;

  readonly valueChange = output<string>();

  showPassword = false;

  private onChange: (value: string | number | null) => void = () => {};
  private onTouched: () => void = () => {};

  onInput(event: Event): void {
    const target = event.target as HTMLInputElement;
    this.value = target.value;
    this.valueChange.emit(this.value);
    // The DOM's own `.value` is always a string, even for type="number" (browsers never expose a
    // numeric type there) — a FormControl<number> bound via formControlName would otherwise
    // silently receive a numeric-looking string instead of a number on every keystroke, which
    // Validators.min/max tolerate (they parseFloat internally) but a JSON API payload built from
    // the raw form value would not: it'd send "10" where the contract expects 10.
    this.onChange(this.type() === 'number' ? this.parseNumericInput(target.value) : this.value);
  }

  private parseNumericInput(raw: string): number | null {
    if (raw === '') {
      return null;
    }
    const parsed = Number(raw);
    return Number.isNaN(parsed) ? null : parsed;
  }

  onBlur(): void {
    this.onTouched();
  }

  togglePassword(): void {
    this.showPassword = !this.showPassword;
    // Focus back on input after toggling
    setTimeout(() => {
      this.inputElement.nativeElement.focus();
    }, 0);
  }

  protected readonly inputClasses = computed(() => {
    const base =
      'w-full min-h-11 px-4 font-base text-base rounded-md bg-bp-surface border-bp-border-strong border-1.5 text-bp-text placeholder:text-bp-text-subtle hover:border-bp-verde-400 focus:outline-none focus:border-bp-cobre-500 focus:ring-3 focus:ring-bp-cobre-100 disabled:bg-bp-hueso-100 disabled:text-bp-text-subtle disabled:cursor-not-allowed transition-colors duration-150 ease-out';
    const actionClass = this.type() === 'password' ? 'with-action' : '';
    const errorClass = this.hasError() ? 'border-bp-danger-600 bg-bp-danger-50' : '';

    return `${base} ${actionClass} ${errorClass}`.trim();
  });

  // ControlValueAccessor methods
  // Accepts number too (entryLimit etc. are FormControl<number|null>) — `value || ''` would drop
  // a legitimate 0, so compare against null/undefined explicitly instead of relying on falsiness.
  writeValue(value: string | number | null | undefined): void {
    this.value = value === null || value === undefined ? '' : String(value);
    // Called by Angular's forms directives from outside this OnPush component's own change
    // detection (e.g. FormGroup.patchValue()) — without this, the new value would never render.
    this.cdr.markForCheck();
  }

  registerOnChange(fn: (value: string | number | null) => void): void {
    this.onChange = fn;
  }

  registerOnTouched(fn: () => void): void {
    this.onTouched = fn;
  }

  setDisabledState(isDisabled: boolean): void {
    this.disabled = isDisabled;
    this.cdr.markForCheck();
  }
}
