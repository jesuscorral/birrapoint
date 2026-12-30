import { ChangeDetectionStrategy, Component, computed, input, signal } from '@angular/core';

import type { CompetitionState } from '../../../core/api/competitions-api.service';
import { BpButtonComponent } from '../../../shared/components/bp-button/bp-button.component';

// The public address of the competition, with a button to copy it (FR-324, FR-331). Only while it
// is of use: from the publication until the evaluation starts.
@Component({
  selector: 'app-share-link',
  imports: [BpButtonComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    @if (publicUrl(); as url) {
      <section class="share" aria-labelledby="share-title">
        <h2 id="share-title">{{ heading() }}</h2>
        <p class="share__text"><ng-content /></p>
        <div class="share__link">
          <a [href]="'/concursos/' + slug()">{{ url }}</a>
          <bp-button label="Copiar enlace" variant="secondary" size="sm" (clicked)="onCopy(url)" />
          <!-- Always present, so the change is announced. -->
          <span class="link-status" [class.link-status--failed]="copyFailed()" role="status">{{
            copyMessage()
          }}</span>
        </div>
      </section>
    }
  `,
  styles: `
    .share {
      margin-bottom: var(--spacing-8);
    }

    h2 {
      font-family: 'Fraunces', serif;
      font-size: 1.25rem;
      font-weight: 600;
      margin: 0 0 var(--spacing-3);
    }

    .share__text {
      margin: 0 0 var(--spacing-3);
      color: var(--color-bp-text-muted);
    }

    .share__link {
      display: flex;
      flex-wrap: wrap;
      align-items: center;
      gap: var(--spacing-3);
    }

    a {
      color: var(--color-bp-cobre-700);
      overflow-wrap: anywhere;
    }

    .link-status {
      font-weight: 600;
      color: var(--color-bp-exito-800);
    }

    .link-status--failed {
      color: var(--color-bp-danger-800);
    }
  `,
})
export class ShareLinkComponent {
  readonly heading = input.required<string>();
  readonly state = input.required<CompetitionState>();
  readonly slug = input<string | null>(null);

  protected readonly copyMessage = signal('');
  protected readonly copyFailed = signal(false);

  protected readonly publicUrl = computed(() =>
    this.state() === 'Active' && this.slug()
      ? `${window.location.origin}/concursos/${this.slug()}`
      : null,
  );

  // The clipboard is missing outside secure contexts and can be refused; the link stays on screen
  // to be copied by hand.
  protected async onCopy(url: string): Promise<void> {
    this.copyMessage.set('');
    try {
      await navigator.clipboard.writeText(url);
      this.copyFailed.set(false);
      this.copyMessage.set('Enlace copiado');
    } catch {
      this.copyFailed.set(true);
      this.copyMessage.set('No se ha podido copiar el enlace. Cópialo a mano.');
    }
  }
}
