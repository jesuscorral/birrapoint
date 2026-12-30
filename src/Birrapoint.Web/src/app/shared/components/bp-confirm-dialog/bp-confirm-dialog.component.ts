import { CdkTrapFocus } from '@angular/cdk/a11y';
import { ChangeDetectionStrategy, Component, input, output } from '@angular/core';

import { BpButtonComponent } from '../bp-button/bp-button.component';

// Modal confirmation of an action that cannot be silently undone. Focus is trapped while open and
// returns to the opener when it closes; Escape and the backdrop cancel.
@Component({
  selector: 'bp-confirm-dialog',
  imports: [CdkTrapFocus, BpButtonComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="backdrop" role="presentation" (click)="cancelled.emit()">
      <div
        role="alertdialog"
        aria-modal="true"
        [attr.aria-label]="name() || null"
        [attr.aria-labelledby]="name() ? null : 'bp-confirm-title'"
        aria-describedby="bp-confirm-body"
        class="panel"
        cdkTrapFocus
        cdkTrapFocusAutoCapture
        (click)="$event.stopPropagation()"
        (keydown.escape)="cancelled.emit()"
      >
        <h2 id="bp-confirm-title">{{ heading() }}</h2>
        <div id="bp-confirm-body">
          <p>{{ message() }}</p>
          <ng-content />
        </div>
        <div class="actions">
          <bp-button label="Cancelar" variant="secondary" (clicked)="cancelled.emit()" />
          <bp-button [label]="confirmLabel()" [disabled]="busy()" (clicked)="confirmed.emit()" />
        </div>
      </div>
    </div>
  `,
  styles: `
    .backdrop {
      position: fixed;
      inset: 0;
      background: var(--color-bp-backdrop);
      display: flex;
      align-items: center;
      justify-content: center;
      padding: var(--spacing-4);
      z-index: 10;
    }

    .panel {
      background: var(--color-bp-surface);
      color: var(--color-bp-text);
      border-radius: var(--radius-lg);
      box-shadow: var(--shadow-lg);
      padding: var(--spacing-6);
      max-width: 26rem;
    }

    h2 {
      font-family: 'Fraunces', serif;
      font-size: 1.25rem;
      margin: 0 0 var(--spacing-3);
    }

    p {
      color: var(--color-bp-text-muted);
      margin: 0;
    }

    .actions {
      display: flex;
      flex-wrap: wrap;
      gap: var(--spacing-3);
      margin-top: var(--spacing-6);
    }
  `,
})
export class BpConfirmDialogComponent {
  readonly heading = input.required<string>();
  // For a heading that is too short to say what is confirmed.
  readonly name = input('');
  readonly message = input.required<string>();
  readonly confirmLabel = input.required<string>();
  // While the confirmed action runs.
  readonly busy = input(false);
  readonly confirmed = output<void>();
  readonly cancelled = output<void>();
}
