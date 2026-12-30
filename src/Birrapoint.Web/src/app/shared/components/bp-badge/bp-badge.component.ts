import { ChangeDetectionStrategy, Component, input } from '@angular/core';

export type BadgeTone = 'neutral' | 'success' | 'info' | 'warning' | 'danger' | 'accent';

// State of a row or a card. The tone only adds to the text, which must say the state by itself.
@Component({
  selector: 'bp-badge',
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { '[attr.data-tone]': 'tone()' },
  template: `<ng-content />`,
  styles: `
    :host {
      display: inline-flex;
      align-items: center;
      padding: 3px 10px;
      border-radius: var(--radius-full);
      font-size: 0.75rem;
      font-weight: 700;
      letter-spacing: 0.02em;
      background: var(--color-bp-hueso-200);
      color: var(--color-bp-text);
    }

    :host([data-tone='success']) {
      background: var(--color-bp-exito-50);
      color: var(--color-bp-exito-600);
    }

    :host([data-tone='info']) {
      background: var(--color-bp-info-50);
      color: var(--color-bp-info-600);
    }

    :host([data-tone='warning']) {
      background: var(--color-bp-aviso-50);
      color: var(--color-bp-aviso-800);
    }

    :host([data-tone='danger']) {
      background: var(--color-bp-danger-50);
      color: var(--color-bp-danger-600);
    }

    :host([data-tone='accent']) {
      background: var(--color-bp-cobre-100);
      color: var(--color-bp-cobre-700);
    }
  `,
})
export class BpBadgeComponent {
  readonly tone = input<BadgeTone>('neutral');
}
