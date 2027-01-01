import { ChangeDetectionStrategy, Component, inject } from '@angular/core';
import { ActivatedRoute, RouterLink } from '@angular/router';

import { MonitoringApiService } from '../../core/api/monitoring-api.service';
import { BpPageShellComponent } from '../../core/layout/bp-page-shell/bp-page-shell.component';
import { PAGE_STYLES } from '../../core/layout/bp-page-shell/page.styles';
import { liveCompetition } from '../../core/realtime/live-competition';
import { BpAlertComponent, BpBadgeComponent } from '../../shared/components';
import { formatInstant } from '../../shared/competitions/public-competition-format';
import { EvaluationRecordComponent } from '../../shared/evaluations/evaluation-record.component';
import { missingLabel } from '../../shared/evaluations/evaluation-status';
import { reloadable } from './reloadable';

// US91: what one judge wrote at one table, to read only (FR-385, FR-386).
@Component({
  selector: 'app-judge-evaluations',
  imports: [
    RouterLink,
    BpPageShellComponent,
    BpAlertComponent,
    BpBadgeComponent,
    EvaluationRecordComponent,
  ],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <bp-page-shell>
      <a
        [routerLink]="['/organizer', 'competitions', competitionId, 'monitor', 'tables', tableId]"
        class="page-link"
        >&larr; {{ judging()?.tableName ?? 'Mesa' }}</a
      >

      @if (error(); as message) {
        <bp-alert type="error">{{ message }}</bp-alert>
      }

      @if (judging(); as judging) {
        <h1>{{ judging.judge.displayName }}</h1>
        @if (judging.judge.removed) {
          <p>
            <bp-badge>Retirado</bp-badge> Ya no está en la mesa y no cuenta en el avance. Lo que
            envió sigue siendo válido.
          </p>
        }
        @if (judging.samples.length === 0) {
          <p>Esta mesa no tiene cervezas.</p>
        }
        @for (sample of judging.samples; track sample.beerEntryId) {
          <article class="card">
            <h2>{{ sample.blindCode }} · {{ sample.styleCode }} {{ sample.styleName }}</h2>
            @if (sample.evaluation; as evaluation) {
              <p class="muted">Enviada el {{ formatInstant(evaluation.submittedAt) }}</p>
              <app-evaluation-record [evaluation]="evaluation" />
            } @else {
              <p class="muted">{{ missingLabel(judging.judge.removed) }}</p>
            }
          </article>
        }
      }
    </bp-page-shell>
  `,
  styles: [
    PAGE_STYLES,
    `
      .card {
        margin-top: var(--spacing-4);
      }

      .muted {
        margin: 0;
        color: var(--color-bp-text-muted);
      }
    `,
  ],
})
export class JudgeEvaluationsComponent {
  private readonly params = inject(ActivatedRoute).snapshot.paramMap;
  private readonly api = inject(MonitoringApiService);

  protected readonly competitionId = this.params.get('id')!;
  protected readonly tableId = this.params.get('tableId')!;
  private readonly judgeId = this.params.get('judgeId')!;

  private readonly loaded = reloadable(
    liveCompetition(this.competitionId, this.tableId).refresh$,
    () => this.api.getJudgeEvaluations(this.competitionId, this.tableId, this.judgeId),
    'No encontramos a este juez en la mesa.',
  );
  protected readonly judging = this.loaded.data.asReadonly();
  protected readonly error = this.loaded.error;

  protected readonly formatInstant = formatInstant;
  protected readonly missingLabel = missingLabel;
}
