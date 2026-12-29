import { ChangeDetectionStrategy, Component, computed, input, output, signal } from '@angular/core';

import type { CompetitionState } from '../../../core/api/competitions-api.service';
import { BpButtonComponent } from '../../../shared/components/bp-button/bp-button.component';
import { BpStepActionsComponent } from '../../../shared/components/bp-step-actions/bp-step-actions.component';
import { JudgeApplicationsReviewComponent } from './judge-applications-review.component';

// Judges apply by themselves on the public page, so the organizer only shares its address and
// decides on the applications (FR-324, FR-325). Nothing here blocks moving on.
@Component({
  selector: 'app-judges-step',
  imports: [BpButtonComponent, BpStepActionsComponent, JudgeApplicationsReviewComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { lang: 'es' },
  template: `
    @if (state() === 'Draft') {
      <p class="step-lead">
        Los jueces podrán enviar su solicitud cuando publiques la competición. Entonces verás aquí
        el enlace público para compartirlo con ellos.
      </p>
    } @else if (publicUrl(); as url) {
      <section class="share" aria-labelledby="share-title">
        <h2 id="share-title">Enlace para los jueces</h2>
        <p class="share__text">
          Compártelo con quien quieras que participe: cada juez envía su solicitud desde esa página
          mientras el plazo de inscripción está abierto.
        </p>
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

    <app-judge-applications-review
      [competitionId]="competitionId()"
      [readOnly]="readOnly()"
      (hasAcceptedChange)="statusChange.emit($event ? 'complete' : 'partial')"
    />

    <bp-step-actions (back)="back.emit()" (next)="saved.emit()" />
  `,
  styles: `
    .step-lead {
      margin: 0 auto var(--spacing-6);
      color: var(--color-bp-text-muted);
      font-size: 0.9375rem;
      max-width: 40rem;
    }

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
      color: #245a3b;
    }

    .link-status--failed {
      color: #7b1e17;
    }
  `,
})
export class JudgesStepComponent {
  readonly competitionId = input.required<string>();
  readonly state = input.required<CompetitionState>();
  readonly slug = input<string | null>(null);

  readonly saved = output<void>();
  readonly back = output<void>();
  readonly statusChange = output<'complete' | 'partial'>();

  protected readonly copyMessage = signal('');
  protected readonly copyFailed = signal(false);

  protected readonly readOnly = computed(
    () => this.state() === 'InEvaluation' || this.state() === 'Finalized',
  );

  // Only while judges can still be accepted.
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
