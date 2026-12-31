import type { CdkDragDrop } from '@angular/cdk/drag-drop';
import { CdkDropList } from '@angular/cdk/drag-drop';
import { ChangeDetectionStrategy, Component, computed, input, output } from '@angular/core';

import { BeerTokenComponent } from './beer-token.component';
import { UNCATEGORIZED_COLOR } from './category-color';
import { JudgeSeatComponent } from './judge-seat.component';
import type { TableSummary } from './table-management-api.service';

// The oval "physical table" board was replaced by a compact card. Seats arranged around an
// ellipse cannot carry a judge's full name without colliding, and the ellipse's fixed 1.4:1 aspect
// ratio forced every card tall enough that only two or three tables fitted on screen at once —
// both directly against what this screen is for (see the board's grid in table-board.component).
// What the organizer needs while assigning is the balance read-out (how many beers, mean ABV,
// which styles) and a drop target that is always visible, not the seating metaphor.
@Component({
  selector: 'app-mesa-card',
  standalone: true,
  imports: [CdkDropList, JudgeSeatComponent, BeerTokenComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <article
      class="mesa-card"
      [class.mesa-card--compact]="compact()"
      [attr.data-table-id]="table().id"
    >
      <header class="mesa-header">
        <h3>{{ table().name }}</h3>

        <dl class="mesa-stats" aria-label="Datos de la mesa">
          <div class="mesa-stats__item mesa-stats__item--primary">
            <dt>Cervezas</dt>
            <dd data-stat="beers">{{ table().samples.length }}</dd>
          </div>
          <div class="mesa-stats__item mesa-stats__item--primary">
            <dt>Media ABV</dt>
            <dd>{{ meanAbvLabel() }}</dd>
          </div>
          <div class="mesa-stats__item">
            <dt>Estilos</dt>
            <dd>{{ styleCountLabel() }}</dd>
          </div>
          <div class="mesa-stats__item">
            <dt>Jueces</dt>
            <dd data-stat="judges">{{ table().judges.length }}</dd>
          </div>
          <div class="mesa-stats__item">
            <dt>Progreso</dt>
            <dd>{{ table().progress.submitted }}/{{ table().progress.total }}</dd>
          </div>
        </dl>

        <p class="mesa-styles" [attr.title]="stylesLabel()">{{ stylesLabel() }}</p>
      </header>

      <div class="mesa-zone">
        <p class="mesa-zone__label">Jueces</p>
        <ul
          class="mesa-seats"
          aria-label="Jueces asignados"
          cdkDropList
          [id]="judgeListId()"
          [cdkDropListConnectedTo]="connectedJudgeListIds()"
          [cdkDropListDisabled]="readOnly()"
          (cdkDropListDropped)="judgesDropped.emit($event)"
        >
          @for (judge of table().judges; track judge.id) {
            <li>
              <app-judge-seat
                [judge]="judge"
                [declaredAllergies]="judgesWithAllergies().has(judge.id)"
                [dense]="compact()"
                [dragDisabled]="readOnly()"
                (activated)="judgeActivated.emit(judge.id)"
              />
            </li>
          }
          @if (table().judges.length === 0) {
            <li class="mesa-empty" aria-hidden="true">Arrastra jueces aquí</li>
          }
        </ul>
      </div>

      <div class="mesa-zone">
        <p class="mesa-zone__label">Cervezas</p>
        <ul
          class="mesa-tokens"
          aria-label="Cervezas asignadas"
          cdkDropList
          [id]="beerListId()"
          [cdkDropListConnectedTo]="connectedBeerListIds()"
          [cdkDropListDisabled]="readOnly()"
          (cdkDropListDropped)="beersDropped.emit($event)"
        >
          @for (sample of table().samples; track sample.beerEntryId) {
            <li>
              <app-beer-token
                variant="mini"
                [beer]="{
                  id: sample.beerEntryId,
                  blindCode: sample.blindCode,
                  styleCode: sample.styleCode,
                  notValidForBos: sample.notValidForBos,
                  styleName: sample.styleName,
                  abvPercent: sample.abvPercent,
                  competitionCategoryName: sample.competitionCategoryName,
                  bjcpCategoryNumber: sample.bjcpCategoryNumber,
                  bjcpCategoryName: sample.bjcpCategoryName,
                  categoryColor: categoryColorFor(sample.competitionCategoryName),
                }"
                [dragDisabled]="readOnly()"
                (activated)="beerActivated.emit(sample.beerEntryId)"
              />
            </li>
          }
          @if (table().samples.length === 0) {
            <li class="mesa-empty" aria-hidden="true">Arrastra cervezas aquí</li>
          }
        </ul>
      </div>
    </article>
  `,
  styles: `
    .mesa-card {
      display: flex;
      flex-direction: column;
      gap: var(--spacing-3);
      border: 1px solid var(--color-bp-border);
      border-radius: var(--radius-lg);
      padding: var(--spacing-4);
      background: var(--color-bp-surface);
    }

    .mesa-header h3 {
      font-family: 'Fraunces', serif;
      font-size: 1.0625rem;
      font-weight: 600;
      color: var(--color-bp-text);
      margin: 0;
    }

    .mesa-stats {
      display: flex;
      flex-wrap: wrap;
      gap: var(--spacing-2) var(--spacing-4);
      margin: var(--spacing-2) 0 0;
    }

    .mesa-stats__item {
      display: flex;
      flex-direction: column;
    }

    .mesa-stats dt {
      font-size: 0.6875rem;
      font-weight: 600;
      text-transform: uppercase;
      letter-spacing: 0.04em;
      color: var(--color-bp-text-muted);
    }

    .mesa-stats dd {
      margin: 0;
      color: var(--color-bp-text);
      font-weight: 600;
      font-size: 0.875rem;
    }

    /* "How many beers" and "mean ABV" are what the organizer balances a table on, so they read
       first; the rest are supporting counts. */
    .mesa-stats__item--primary dd {
      font-family: 'Fraunces', serif;
      font-size: 1.375rem;
      line-height: 1.1;
      color: var(--color-bp-cobre-700);
    }

    .mesa-styles {
      margin: var(--spacing-2) 0 0;
      font-size: 0.75rem;
      line-height: 1.35;
      color: var(--color-bp-text-muted);
      display: -webkit-box;
      -webkit-line-clamp: 2;
      -webkit-box-orient: vertical;
      overflow: hidden;
    }

    /* text-muted, not text-subtle: this label sits on the white card surface, where subtle is
       3.29:1 — under AA for text this size. Same reasoning already applied to .mesa-empty below. */
    .mesa-zone__label {
      margin: 0 0 var(--spacing-1);
      font-size: 0.6875rem;
      font-weight: 700;
      text-transform: uppercase;
      letter-spacing: 0.04em;
      color: var(--color-bp-text-muted);
    }

    .mesa-seats,
    .mesa-tokens {
      display: flex;
      flex-wrap: wrap;
      gap: var(--spacing-2);
      margin: 0;
      padding: var(--spacing-2);
      list-style: none;
      border-radius: var(--radius-md);
      /* The drop target has to be visible as a target even while empty (it is the whole point of
         the screen), so it carries its own tinted surface rather than a hairline border. */
      background: var(--color-bp-verde-50);
      border: 1px dashed var(--color-bp-verde-400);
      min-height: 48px;
      align-content: flex-start;
    }

    .mesa-tokens {
      background: var(--color-bp-cobre-50);
      border-color: var(--color-bp-cobre-300);
    }

    /* The rail sits below the pool now, so the cards have to earn their height. Smaller
       type, tighter zones, and only the two numbers a table is balanced on keep any emphasis. */
    .mesa-card--compact {
      gap: var(--spacing-2);
      padding: var(--spacing-2) var(--spacing-3) var(--spacing-3);
      height: 100%;
    }

    .mesa-card--compact .mesa-header h3 {
      font-size: 0.9375rem;
    }

    .mesa-card--compact .mesa-stats {
      gap: 2px var(--spacing-3);
      margin-top: var(--spacing-1);
    }

    .mesa-card--compact .mesa-stats dt {
      font-size: 0.625rem;
      letter-spacing: 0.02em;
    }

    .mesa-card--compact .mesa-stats dd {
      font-size: 0.8125rem;
    }

    .mesa-card--compact .mesa-stats__item--primary dd {
      font-size: 1rem;
    }

    .mesa-card--compact .mesa-styles {
      -webkit-line-clamp: 1;
      margin-top: var(--spacing-1);
      font-size: 0.6875rem;
    }

    .mesa-card--compact .mesa-zone__label {
      font-size: 0.625rem;
    }

    .mesa-card--compact .mesa-seats,
    .mesa-card--compact .mesa-tokens {
      gap: var(--spacing-1);
      padding: var(--spacing-1);
      max-height: 5.5rem;
      min-height: 40px;
      overflow-y: auto;
      overscroll-behavior: contain;
    }

    .mesa-empty {
      /* --color-bp-text-muted on the tinted zone surfaces is >4.5:1; text-subtle would not be. */
      color: var(--color-bp-text-muted);
      font-size: 0.75rem;
      font-weight: 500;
      align-self: center;
      padding: var(--spacing-1) var(--spacing-2);
    }
  `,
})
export class MesaCardComponent {
  readonly table = input.required<TableSummary>();
  // The board's sticky rail keeps every table on screen at once, so the seated zones cap
  // their height and scroll internally instead of growing the card until the rail no longer fits.
  readonly compact = input(false);
  readonly connectedJudgeListIds = input.required<string[]>();
  readonly judgesWithAllergies = input<ReadonlySet<string>>(new Set());
  readonly connectedBeerListIds = input.required<string[]>();
  // Computed once by the board over every entry in the competition (assigned or not), so a
  // category's color stays identical whether its beers are seated here or still in the pool.
  readonly categoryColorMap = input.required<ReadonlyMap<string, string>>();
  // FR-061 / Session 2026-09-19 clarification: read-only wizard/table-board — both drop lists and
  // every seated judge/beer's dragging are disabled, but click-to-detail stays available.
  readonly readOnly = input(false);

  readonly judgeActivated = output<string>();
  readonly beerActivated = output<string>();
  readonly judgesDropped = output<CdkDragDrop<unknown>>();
  readonly beersDropped = output<CdkDragDrop<unknown>>();

  protected readonly judgeListId = computed(() => `judges-${this.table().id}`);
  protected readonly beerListId = computed(() => `beers-${this.table().id}`);

  protected readonly meanAbvLabel = computed(() => {
    const meanAbv = this.table().stats.meanAbv;
    return meanAbv === null ? '—' : `${meanAbv.toFixed(1)}%`;
  });

  protected readonly styleCountLabel = computed(() => {
    const { styleCount } = this.table().stats;
    return styleCount === 0 ? '—' : `${styleCount}`;
  });

  // The names themselves, on their own line — the count already has its own stat slot above, so
  // repeating it here ("3 (A, B, C)") only ate the width the names needed.
  protected readonly stylesLabel = computed(() => {
    const { styles } = this.table().stats;
    return styles.length === 0 ? '—' : styles.join(' · ');
  });

  protected categoryColorFor(categoryName: string | null): string {
    return categoryName
      ? (this.categoryColorMap().get(categoryName) ?? UNCATEGORIZED_COLOR)
      : UNCATEGORIZED_COLOR;
  }
}
