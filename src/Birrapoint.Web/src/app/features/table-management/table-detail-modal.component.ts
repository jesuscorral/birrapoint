import { CdkTrapFocus } from '@angular/cdk/a11y';
import type { OnInit } from '@angular/core';

import { describeAllergies } from '../../shared/judges/allergies';
import type { AllergyDeclaration } from '../../shared/judges/allergies';
import { ChangeDetectionStrategy, Component, computed, input, output, signal } from '@angular/core';

import { BpButtonComponent } from '../../shared/components/bp-button/bp-button.component';

export interface BeerDetailContent {
  kind: 'beer';
  id: string;
  blindCode: string;
  styleName: string;
  // The same two independent category axes the beer token shows — the organizer-defined
  // competition category (wizard step 3) and the BJCP taxonomy's own.
  competitionCategoryName: string | null;
  bjcpCategoryNumber: string | null;
  bjcpCategoryName: string | null;
  // Real ABV% of this specific beer entry (distinct from abvLow/abvHigh, the BJCP style's
  // declared range — kept alongside it as a secondary/contextual field).
  abvPercent: number;
  abvLow: number | null;
  abvHigh: number | null;
}

export interface JudgeDetailContent {
  kind: 'judge';
  id: string;
  displayName: string;
  email: string;
  allergies: AllergyDeclaration | null;
}

export type DetailModalContent = BeerDetailContent | JudgeDetailContent;

export interface TableOption {
  id: string;
  name: string;
}

// Click-to-detail + the keyboard-accessible equivalent of the drag-and-drop
// reassignment: the "Mover a" control lets a keyboard-only user reassign a judge/beer to a
// different table (or back to no table) without ever touching the CDK drag gesture.
@Component({
  selector: 'app-table-detail-modal',
  standalone: true,
  imports: [CdkTrapFocus, BpButtonComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="modal-backdrop" role="presentation" (click)="closed.emit()">
      <div
        class="modal-panel"
        role="dialog"
        aria-modal="true"
        [attr.aria-label]="title()"
        cdkTrapFocus
        cdkTrapFocusAutoCapture
        (click)="$event.stopPropagation()"
        (keydown.escape)="closed.emit()"
      >
        <h2>{{ title() }}</h2>

        @if (beerContent(); as beer) {
          <dl>
            <div>
              <dt>Código ciego</dt>
              <dd>{{ beer.blindCode }}</dd>
            </div>
            <div>
              <dt>Estilo</dt>
              <dd>{{ beer.styleName }}</dd>
            </div>
            @if (beer.competitionCategoryName; as category) {
              <div>
                <dt>Categoría</dt>
                <dd>{{ category }}</dd>
              </div>
            }
            @if (bjcpCategoryLabel(); as bjcp) {
              <div>
                <dt>Categoría BJCP</dt>
                <dd>{{ bjcp }}</dd>
              </div>
            }
            @if (abvLabel(); as abv) {
              <div>
                <dt>ABV</dt>
                <dd>{{ abv }}</dd>
              </div>
            }
          </dl>
        } @else if (judgeContent(); as judge) {
          <dl>
            <div>
              <dt>Nombre</dt>
              <dd>{{ judge.displayName }}</dd>
            </div>
            <div>
              <dt>Correo</dt>
              <dd>{{ judge.email }}</dd>
            </div>
            <!-- Nothing at all without a declaration: nothing is known then (FR-258). -->
            @if (judge.allergies; as allergies) {
              <div>
                <dt>Alergias e intolerancias</dt>
                <dd>{{ describe(allergies) }}</dd>
              </div>
            }
          </dl>
        }

        <p>Mesa asignada: {{ assignedTableNames() }}</p>

        @if (!readOnly()) {
          <label class="move-label">
            Mover a
            <select
              class="move-select"
              [value]="moveTarget()"
              (change)="moveTarget.set($any($event.target).value)"
            >
              <option value="">Sin asignar</option>
              @for (table of tables(); track table.id) {
                <option [value]="table.id">{{ table.name }}</option>
              }
            </select>
          </label>
        }
        <div class="modal-actions">
          @if (!readOnly()) {
            <bp-button
              type="button"
              label="Mover"
              variant="secondary"
              (clicked)="onMove()"
            ></bp-button>
          }
          <bp-button
            type="button"
            label="Cerrar"
            variant="ghost"
            (clicked)="closed.emit()"
          ></bp-button>
        </div>
      </div>
    </div>
  `,
  styles: `
    .modal-backdrop {
      position: fixed;
      inset: 0;
      background: var(--color-bp-backdrop);
      display: flex;
      align-items: center;
      justify-content: center;
      padding: var(--spacing-4);
      z-index: 10;
    }

    .modal-panel {
      background: var(--color-bp-surface);
      border-radius: var(--radius-lg);
      box-shadow: var(--shadow-lg);
      padding: var(--spacing-6);
      min-width: 20rem;
      max-width: 32rem;
    }

    .modal-panel h2 {
      font-family: 'Fraunces', serif;
      font-size: 1.25rem;
      margin: 0 0 var(--spacing-3);
      color: var(--color-bp-text);
    }

    .modal-panel dl {
      margin: 0 0 var(--spacing-4);
    }

    .modal-panel dt {
      font-size: 0.8125rem;
      font-weight: 600;
      color: var(--color-bp-text-muted);
      margin-top: var(--spacing-2);
    }

    .modal-panel dd {
      margin: 0;
      /* A declaration or an address may be one long word. */
      overflow-wrap: anywhere;
      color: var(--color-bp-text);
    }

    .move-label {
      display: block;
      font-size: 0.875rem;
      font-weight: 600;
      color: var(--color-bp-text);
      margin-bottom: var(--spacing-4);
    }

    .move-select {
      display: block;
      width: 100%;
      min-height: 44px;
      margin-top: var(--spacing-2);
      padding: 0 var(--spacing-3);
      border: 1.5px solid var(--color-bp-border-strong);
      border-radius: var(--radius-md);
      background: var(--color-bp-surface);
      color: var(--color-bp-text);
    }

    .modal-actions {
      display: flex;
      gap: var(--spacing-3);
      margin-top: var(--spacing-4);
    }
  `,
})
export class TableDetailModalComponent implements OnInit {
  readonly content = input.required<DetailModalContent>();
  readonly assignedTableIds = input.required<string[]>();
  readonly tables = input.required<TableOption[]>();
  // FR-061 / Session 2026-09-19 clarification: read-only wizard/table-board — details stay
  // visible and "Cerrar" still works, but the "Mover a" reassignment control is hidden.
  readonly readOnly = input(false);

  readonly closed = output<void>();
  readonly move = output<string | null>();

  protected readonly moveTarget = signal('');
  protected readonly describe = describeAllergies;

  protected readonly beerContent = computed(() => {
    const content = this.content();
    return content.kind === 'beer' ? content : null;
  });

  protected readonly judgeContent = computed(() => {
    const content = this.content();
    return content.kind === 'judge' ? content : null;
  });

  protected readonly title = computed(() =>
    this.content().kind === 'beer' ? 'Detalles de la cerveza' : 'Detalles del juez',
  );

  // Always shows the beer's real ABV% (abvPercent). When the BJCP style's declared range
  // (abvLow/abvHigh) is also available it's appended as secondary/contextual information — e.g.
  // "5.5% (rango del estilo: 4.5–7.5%)" — otherwise just the real percent is shown on its own.
  protected readonly abvLabel = computed(() => {
    const beer = this.beerContent();
    if (!beer) {
      return null;
    }
    const real = `${beer.abvPercent}%`;
    if (beer.abvLow === null && beer.abvHigh === null) {
      return real;
    }
    return `${real} (rango del estilo: ${beer.abvLow ?? '?'}–${beer.abvHigh ?? '?'}%)`;
  });

  // "21 · IPA" when the catalog row resolved, one half when only one is known, null when the
  // style code has no catalog row at all (the DTO's documented null case).
  protected readonly bjcpCategoryLabel = computed(() => {
    const beer = this.beerContent();
    if (!beer) {
      return null;
    }
    if (beer.bjcpCategoryNumber && beer.bjcpCategoryName) {
      return `${beer.bjcpCategoryNumber} · ${beer.bjcpCategoryName}`;
    }
    return beer.bjcpCategoryName ?? beer.bjcpCategoryNumber ?? null;
  });

  protected readonly assignedTableNames = computed(() => {
    const ids = new Set(this.assignedTableIds());
    if (ids.size === 0) {
      return 'Sin asignar';
    }
    const names = this.tables()
      .filter((table) => ids.has(table.id))
      .map((table) => table.name);
    return names.length > 0 ? names.join(', ') : 'Sin asignar';
  });

  ngOnInit(): void {
    this.moveTarget.set(this.assignedTableIds()[0] ?? '');
  }

  protected onMove(): void {
    const value = this.moveTarget();
    this.move.emit(value === '' ? null : value);
  }
}
