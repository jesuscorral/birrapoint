import { ChangeDetectionStrategy, Component, computed, inject } from '@angular/core';
import { ActivatedRoute, RouterLink } from '@angular/router';

import { MonitoringApiService } from '../../core/api/monitoring-api.service';
import { BpPageShellComponent } from '../../core/layout/bp-page-shell/bp-page-shell.component';
import { PAGE_STYLES } from '../../core/layout/bp-page-shell/page.styles';
import { liveCompetition } from '../../core/realtime/live-competition';
import { BpAlertComponent, BpBadgeComponent } from '../../shared/components';
import { tableStateLabel } from '../../shared/competitions/state-labels';
import { evaluationStatusLabel, missingLabel } from '../../shared/evaluations/evaluation-status';
import { reloadable } from './reloadable';

interface Cell {
  key: string;
  text: string;
  state: 'missing' | 'submitted' | 'consensus';
}

// US90: who has evaluated what at one table, by judge and by beer. It only reads (FR-386), and beers are named by blind code
// and style, because judges can be near the screen (FR-389).
@Component({
  selector: 'app-table-progress',
  imports: [RouterLink, BpPageShellComponent, BpAlertComponent, BpBadgeComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <bp-page-shell>
      <a [routerLink]="['/organizer', 'competitions', competitionId, 'monitor']" class="page-link"
        >&larr; Seguimiento</a
      >

      @if (error(); as message) {
        <bp-alert type="error">{{ message }}</bp-alert>
      }

      @if (table(); as table) {
        <h1>{{ table.name }}</h1>
        <p class="summary">
          <bp-badge [tone]="table.state === 'Open' ? 'success' : 'neutral'">{{
            tableStateLabel(table.state)
          }}</bp-badge>
          <span>{{ table.orderFixed ? 'Orden de cata fijado' : 'Orden de cata sin fijar' }}</span>
          @if (table.expected > 0) {
            <strong class="count"
              >{{ table.completed }} / {{ table.expected }} ({{ table.percent }}%)</strong
            >
          }
        </p>

        @if (table.discrepancies.length > 0) {
          <section class="card discrepancies" aria-labelledby="discrepancies-title">
            <h2 id="discrepancies-title">Discrepancias abiertas</h2>
            <ul>
              @for (discrepancy of discrepancies(); track discrepancy.alertId) {
                <li>
                  <strong>{{ discrepancy.blindCode }}:</strong> {{ discrepancy.totals }}
                </li>
              }
            </ul>
          </section>
        }

        @if (table.judges.length === 0) {
          <p>Esta mesa no tiene jueces.</p>
        }
        @if (table.samples.length === 0) {
          <p>Esta mesa no tiene cervezas.</p>
        }

        @if (table.judges.length > 0) {
          <section class="card" aria-labelledby="judges-title">
            <h2 id="judges-title">Por juez</h2>
            <div class="table-scroll" role="group" aria-label="Avance por juez" tabindex="0">
              <table data-group="judges">
                <thead>
                  <tr>
                    <th scope="col">Juez</th>
                    <th scope="col">Avance</th>
                    @for (sample of table.samples; track sample.beerEntryId) {
                      <th scope="col">{{ sample.blindCode }}</th>
                    }
                  </tr>
                </thead>
                <tbody>
                  @for (row of judgeRows(); track row.judge.judgeId) {
                    <tr>
                      <th scope="row">
                        <a class="page-link" [routerLink]="judgeLink(row.judge.judgeId)">{{
                          row.judge.displayName
                        }}</a>
                        @if (row.judge.removed) {
                          &ngsp;<bp-badge>Retirado</bp-badge>
                        }
                      </th>
                      <td>
                        {{
                          row.judge.removed
                            ? 'No cuenta'
                            : row.judge.completed + ' de ' + table.samples.length
                        }}
                      </td>
                      @for (cell of row.cells; track cell.key) {
                        <td [attr.data-state]="cell.state">{{ cell.text }}</td>
                      }
                    </tr>
                  }
                </tbody>
              </table>
            </div>
          </section>
        }

        @if (table.samples.length > 0) {
          <section class="card" aria-labelledby="samples-title">
            <h2 id="samples-title">Por cerveza</h2>
            <div class="table-scroll" role="group" aria-label="Avance por cerveza" tabindex="0">
              <table data-group="samples">
                <thead>
                  <tr>
                    <th scope="col">Cerveza</th>
                    <th scope="col">Avance</th>
                    @for (judge of table.judges; track judge.judgeId) {
                      <th scope="col">
                        {{ judge.displayName }}{{ judge.removed ? ' (retirado)' : '' }}
                      </th>
                    }
                  </tr>
                </thead>
                <tbody>
                  @for (row of sampleRows(); track row.sample.beerEntryId) {
                    <tr>
                      <th scope="row">
                        {{ row.sample.blindCode }}
                        <span class="style"
                          >{{ row.sample.styleCode }} {{ row.sample.styleName }}</span
                        >
                      </th>
                      <td>{{ row.sample.completed }} de {{ row.sample.expected }}</td>
                      @for (cell of row.cells; track cell.key) {
                        <td [attr.data-state]="cell.state">{{ cell.text }}</td>
                      }
                    </tr>
                  }
                </tbody>
              </table>
            </div>
          </section>
        }
      }
    </bp-page-shell>
  `,
  styles: [
    PAGE_STYLES,
    `
      .summary {
        display: flex;
        flex-wrap: wrap;
        align-items: center;
        gap: var(--spacing-3);
        margin: 0;
      }

      .card {
        margin-top: var(--spacing-4);
      }

      .discrepancies ul {
        margin: 0;
        padding: 0;
        list-style: none;
      }

      .table-scroll {
        overflow-x: auto;
      }

      .table-scroll:focus-visible {
        outline: 2px solid var(--color-bp-cobre-700);
        outline-offset: 2px;
      }

      table {
        width: 100%;
        border-collapse: collapse;
        font-size: 0.875rem;
      }

      th,
      td {
        padding: var(--spacing-2) var(--spacing-3);
        border-bottom: 1px solid var(--color-bp-border);
        text-align: left;
      }

      th[scope='row'] {
        min-width: 10rem;
      }

      .style {
        display: block;
        font-weight: 400;
        color: var(--color-bp-text-muted);
      }

      [data-state='missing'] {
        color: var(--color-bp-text-muted);
      }

      [data-state='consensus'] {
        background: var(--color-bp-aviso-50);
        color: var(--color-bp-aviso-800);
        font-weight: 600;
      }
    `,
  ],
})
export class TableProgressComponent {
  private readonly route = inject(ActivatedRoute);
  private readonly api = inject(MonitoringApiService);

  protected readonly competitionId = this.route.snapshot.paramMap.get('id')!;
  private readonly tableId = this.route.snapshot.paramMap.get('tableId')!;

  private readonly loaded = reloadable(
    liveCompetition(this.competitionId, this.tableId).refresh$,
    () => this.api.getTableProgress(this.competitionId, this.tableId),
    'No encontramos esta mesa.',
  );
  protected readonly table = this.loaded.data.asReadonly();
  protected readonly error = this.loaded.error;

  protected readonly tableStateLabel = tableStateLabel;

  protected judgeLink(judgeId: string): string[] {
    return [
      '/organizer',
      'competitions',
      this.competitionId,
      'monitor',
      'tables',
      this.tableId,
      'judges',
      judgeId,
    ];
  }

  private readonly cells = computed(() => {
    const evaluations = new Map(
      this.table()?.evaluations.map((item) => [`${item.judgeId}/${item.beerEntryId}`, item]),
    );
    return (judge: { judgeId: string; removed: boolean }, beerEntryId: string): Cell => {
      const key = `${judge.judgeId}/${beerEntryId}`;
      const evaluation = evaluations.get(key);
      if (!evaluation) {
        return { key, text: missingLabel(judge.removed), state: 'missing' };
      }
      return {
        key,
        text: `${evaluationStatusLabel(evaluation.status)} (${evaluation.total})`,
        // Nobody waits for the consensus of a removed judge.
        state:
          evaluation.status === 'PendingConsensus' && !judge.removed ? 'consensus' : 'submitted',
      };
    };
  });

  protected readonly judgeRows = computed(() => {
    const { judges = [], samples = [] } = this.table() ?? {};
    return judges.map((judge) => ({
      judge,
      cells: samples.map((sample) => this.cells()(judge, sample.beerEntryId)),
    }));
  });

  protected readonly sampleRows = computed(() => {
    const { judges = [], samples = [] } = this.table() ?? {};
    return samples.map((sample) => ({
      sample,
      cells: judges.map((judge) => this.cells()(judge, sample.beerEntryId)),
    }));
  });

  protected readonly discrepancies = computed(() =>
    (this.table()?.discrepancies ?? []).map(({ alertId, blindCode, judges }) => ({
      alertId,
      blindCode,
      totals: judges.map((judge) => `${judge.displayName} ${judge.total}`).join(', '),
    })),
  );
}
