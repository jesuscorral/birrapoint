import { ChangeDetectionStrategy, Component, computed, input, output } from '@angular/core';

import type { CompetitionState } from '../../../core/api/competitions-api.service';
import { BpStepActionsComponent } from '../../../shared/components/bp-step-actions/bp-step-actions.component';
import { JudgeApplicationsReviewComponent } from './judge-applications-review.component';
import { ShareLinkComponent } from './share-link.component';

// Judges apply by themselves on the public page, so the organizer only shares its address and
// decides on the applications (FR-324, FR-325). Nothing here blocks moving on.
@Component({
  selector: 'app-judges-step',
  imports: [BpStepActionsComponent, JudgeApplicationsReviewComponent, ShareLinkComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { lang: 'es' },
  template: `
    @if (state() === 'Draft') {
      <p class="step-lead">
        Los jueces podrán enviar su solicitud cuando publiques la competición. Entonces verás aquí
        el enlace público para compartirlo con ellos.
      </p>
    }
    <app-share-link heading="Enlace para los jueces" [state]="state()" [slug]="slug()">
      Compártelo con quien quieras que participe: cada juez envía su solicitud desde esa página
      mientras el plazo de inscripción está abierto.
    </app-share-link>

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
  `,
})
export class JudgesStepComponent {
  readonly competitionId = input.required<string>();
  readonly state = input.required<CompetitionState>();
  readonly slug = input<string | null>(null);

  readonly saved = output<void>();
  readonly back = output<void>();
  readonly statusChange = output<'complete' | 'partial'>();

  protected readonly readOnly = computed(
    () => this.state() === 'InEvaluation' || this.state() === 'Finalized',
  );
}
