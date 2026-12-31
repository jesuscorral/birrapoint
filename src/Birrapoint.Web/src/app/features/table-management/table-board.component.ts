import { CdkTrapFocus } from '@angular/cdk/a11y';
import type { CdkDragDrop } from '@angular/cdk/drag-drop';
import type { OnInit, WritableSignal } from '@angular/core';
import {
  ChangeDetectionStrategy,
  Component,
  computed,
  effect,
  inject,
  input,
  output,
  signal,
} from '@angular/core';
import { forkJoin } from 'rxjs';

import { asApiError } from '../../core/api/api-error';
import { errorMessage, fieldMessages } from '../../core/api/error-messages';
import { EntriesApiService } from '../../core/api/entries-api.service';
import type { EntryListItem } from '../../core/api/entries-api.service';
import { BpAlertComponent } from '../../shared/components/bp-alert/bp-alert.component';
import { BpButtonComponent } from '../../shared/components/bp-button/bp-button.component';
import { BpInputComponent } from '../../shared/components/bp-input/bp-input.component';
import { buildCategoryColorMap } from './category-color';
import { MesaCardComponent } from './mesa-card.component';
import { TableDetailModalComponent } from './table-detail-modal.component';
import type { DetailModalContent, TableOption } from './table-detail-modal.component';
import { TableManagementApiService } from './table-management-api.service';
import type {
  JudgeListItem,
  TableAssignmentRequest,
  TableMutationResult,
  TableSummary,
} from './table-management-api.service';
import {
  UNASSIGNED_BEERS_LIST_ID,
  UNASSIGNED_JUDGES_LIST_ID,
  UnassignedColumnComponent,
} from './unassigned-column.component';

const NAME_MESSAGES = {
  name: 'Revisa el nombre: no puede repetirse ni tener más de 100 caracteres.',
};

const SEATING_MESSAGES = {
  judgeIds: 'Alguno de los jueces ya no participa en la competición. Recarga la página.',
  beerEntryIds:
    'Alguna de las cervezas ya no está inscrita o está en otra mesa. Recarga la página.',
};

function toSummary(result: TableMutationResult): TableSummary {
  return {
    id: result.id,
    name: result.name,
    state: result.state,
    judges: result.judges,
    samples: result.samples,
    progress: result.progress,
    stats: result.stats,
  };
}

interface RawConflict {
  judgeId: string;
  beerEntryIds: string[];
}

// Pool ordering. 'style' groups like styles together, which is how a balanced table gets
// built; 'category' does the same for the organizer's own step-3 grouping; 'abv' surfaces the
// strongest beers first when balancing mean alcohol; 'code' is the API's own order.
type BeerSort = 'style' | 'category' | 'abv' | 'code';

export interface ResolvedConflict {
  judgeDisplayName: string;
  blindCodes: string[];
}

const JUDGES_PREFIX = 'judges-';
const BEERS_PREFIX = 'beers-';

function parseTableId(containerId: string, prefix: string, unassignedId: string): string | null {
  if (containerId === unassignedId) {
    return null;
  }
  return containerId.startsWith(prefix) ? containerId.slice(prefix.length) : null;
}

// The organizer table-management board — "Unassigned" source column plus
// one MesaCard per tasting table, click-to-detail with a keyboard-accessible reassignment
// fallback, and CDK drag-and-drop between the unassigned column and any table (or between two
// tables). Every mutation goes through the same PUT /tables/{id} full-desired-state contract
// (contracts/rest-api.md §Tables).
//
// Extracted out of table-management.component.ts (now a thin route-bound wrapper around
// this component) into a route-agnostic, `input()`-driven component so wizard step 6 ("Mesas")
// can embed the exact same board instead of re-implementing table assignment.
@Component({
  selector: 'app-table-board',
  standalone: true,
  imports: [
    CdkTrapFocus,
    BpAlertComponent,
    BpButtonComponent,
    BpInputComponent,
    MesaCardComponent,
    UnassignedColumnComponent,
    TableDetailModalComponent,
  ],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    @if (headingLevel() === 1) {
      <h1>{{ heading() }}</h1>
    } @else {
      <h2>{{ heading() }}</h2>
    }

    @if (loadError(); as message) {
      <bp-alert type="error" title="No hemos podido cargar los datos">{{ message }}</bp-alert>
    }

    @if (bosWarning(); as message) {
      <bp-alert type="info" [role]="'status'">
        {{ message }}
        <bp-button
          type="button"
          label="Descartar"
          variant="ghost"
          size="sm"
          (clicked)="dismissBosWarning()"
        ></bp-button>
      </bp-alert>
    }

    @if (dragError(); as message) {
      <bp-alert type="error" title="No hemos podido mover el elemento">{{ message }}</bp-alert>
    }

    <!-- Pending work on top, tables underneath. The organizer reads "what is left to
         place" first and drops downward into the rail, which stays in view because the pool above
         it is height-capped and scrolls inside itself rather than pushing the rail off screen. -->
    <div class="board-toolbar">
      <label class="board-toolbar__field">
        <span>Buscar</span>
        <input
          type="search"
          class="board-toolbar__control"
          placeholder="Código ciego o estilo"
          [value]="beerQuery()"
          (input)="beerQuery.set($any($event.target).value)"
        />
      </label>
      <label class="board-toolbar__field">
        <span>Estilo</span>
        <select
          class="board-toolbar__control"
          [value]="styleFilter()"
          (change)="styleFilter.set($any($event.target).value)"
        >
          <option value="">Todos</option>
          @for (style of styleOptions(); track style) {
            <option [value]="style">{{ style }}</option>
          }
        </select>
      </label>
      <label class="board-toolbar__field">
        <span>Categoría</span>
        <select
          class="board-toolbar__control"
          [value]="categoryFilter()"
          (change)="categoryFilter.set($any($event.target).value)"
        >
          <option value="">Todas</option>
          @for (category of categoryOptions(); track category) {
            <option [value]="category">{{ category }}</option>
          }
        </select>
      </label>
      <label class="board-toolbar__field">
        <span>Ordenar por</span>
        <select
          class="board-toolbar__control board-toolbar__control--narrow"
          [value]="sortBy()"
          (change)="sortBy.set($any($event.target).value)"
        >
          <option value="style">Estilo</option>
          <option value="category">Categoría</option>
          <option value="abv">Graduación</option>
          <option value="code">Código ciego</option>
        </select>
      </label>
      @if (isFiltering()) {
        <bp-button
          type="button"
          label="Limpiar filtros"
          variant="ghost"
          size="sm"
          (clicked)="clearFilters()"
        ></bp-button>
      }
    </div>

    <app-unassigned-column
      [judges]="unassignedJudges()"
      [beers]="visibleUnassignedBeers()"
      [beersTotal]="unassignedBeers().length"
      [connectedJudgeListIds]="judgeDropListIds()"
      [connectedBeerListIds]="beerDropListIds()"
      [categoryColorMap]="categoryColorMap()"
      [readOnly]="readOnly()"
      (judgeActivated)="onJudgeClicked($event)"
      (beerActivated)="onBeerClicked($event)"
      (judgesDropped)="onJudgesDropped($event)"
      (beersDropped)="onBeersDropped($event)"
    />

    <div class="board-rail">
      <h3 class="board-rail__title">Mesas ({{ tables().length }})</h3>

      @if (createError(); as message) {
        <bp-alert type="error" title="No hemos podido crear la mesa">{{ message }}</bp-alert>
      }

      <div class="board-rail__row">
        <ul class="board-rail__list">
          @for (table of tables(); track table.id) {
            <li>
              <app-mesa-card
                [table]="table"
                [compact]="true"
                [connectedJudgeListIds]="judgeDropListIds()"
                [judgesWithAllergies]="judgesWithAllergies()"
                [connectedBeerListIds]="beerDropListIds()"
                [categoryColorMap]="categoryColorMap()"
                [readOnly]="readOnly()"
                (judgeActivated)="onJudgeClicked($event)"
                (beerActivated)="onBeerClicked($event)"
                (judgesDropped)="onJudgesDropped($event)"
                (beersDropped)="onBeersDropped($event)"
              />
            </li>
          }
        </ul>

        <!-- "Añadir mesa" is a tile alongside the rail rather than a header row of its own,
             so it costs no vertical space. It sits OUTSIDE the <ul> deliberately: as the last <li>
             it both made a form the Nth item of a list of tables for assistive tech, and scrolled
             off the right edge (taking keyboard focus with it) once the rail overflowed. Both
             controls stay rendered and labelled, which nine E2E specs address by label. -->
        @if (!readOnly()) {
          <section aria-label="Añadir mesa" class="add-table">
            @if (tables().length === 0) {
              <p class="add-table__hint">
                Crea la primera mesa y arrastra jueces y cervezas hasta ella.
              </p>
            }
            <bp-input
              id="new-table-name"
              label="Nombre de la mesa"
              [value]="newTableName()"
              [hasError]="!!nameError()"
              [errorMessage]="nameError() ?? ''"
              (valueChange)="onNewTableNameChange($event)"
            ></bp-input>
            <bp-button
              type="button"
              label="Añadir mesa"
              variant="secondary"
              [loading]="creatingTable()"
              [disabled]="!newTableName().trim() || creatingTable()"
              (clicked)="onCreateTable()"
            ></bp-button>
          </section>
        }
      </div>
    </div>

    @if (conflictDialog(); as conflicts) {
      <div class="modal-backdrop" role="presentation" (click)="dismissConflictDialog()">
        <div
          role="alertdialog"
          aria-modal="true"
          aria-label="Conflicto de interés"
          class="modal-panel"
          cdkTrapFocus
          cdkTrapFocusAutoCapture
          (click)="$event.stopPropagation()"
          (keydown.escape)="dismissConflictDialog()"
        >
          <h2>Conflicto de interés</h2>
          <ul>
            @for (conflict of conflicts; track conflict.judgeDisplayName) {
              <li>
                {{ conflict.judgeDisplayName }} tiene un conflicto con:
                {{ conflict.blindCodes.join(', ') }}
              </li>
            }
          </ul>
          <bp-button
            type="button"
            label="Cerrar"
            variant="secondary"
            (clicked)="dismissConflictDialog()"
          ></bp-button>
        </div>
      </div>
    }

    @if (selectedDetail(); as detail) {
      <app-table-detail-modal
        [content]="detail"
        [assignedTableIds]="selectedAssignedTableIds()"
        [tables]="tableOptions()"
        [readOnly]="readOnly()"
        (closed)="selectedDetail.set(null)"
        (move)="onModalMove($event)"
      />
    }
  `,
  styles: `
    h1,
    h2 {
      font-family: 'Fraunces', serif;
      font-size: 1.5rem;
      font-weight: 600;
      color: var(--color-bp-text);
      margin: 0 0 var(--spacing-6);
    }

    /* --- Pool toolbar --------------------------------------------------------------------- */
    .board-toolbar {
      display: flex;
      align-items: flex-end;
      gap: var(--spacing-3);
      flex-wrap: wrap;
      margin-bottom: var(--spacing-4);
    }

    .board-toolbar__field {
      display: flex;
      flex-direction: column;
      gap: var(--spacing-1);
      font-size: 0.8125rem;
      font-weight: 600;
      color: var(--color-bp-text-muted);
    }

    .board-toolbar__control {
      min-height: 40px;
      min-width: 12rem;
      padding: 0 var(--spacing-3);
      /* text-muted, not border-strong: a control boundary needs 3:1 (WCAG 1.4.11) and
         border-strong on the surface is 1.83:1. Same call already made in unassigned-column. */
      border: 1.5px solid var(--color-bp-text-muted);
      border-radius: var(--radius-md);
      background: var(--color-bp-surface);
      color: var(--color-bp-text);
      font: inherit;
      font-weight: 400;
    }

    .board-toolbar__control--narrow {
      min-width: 9rem;
    }

    .board-toolbar__control:focus-visible {
      outline: 2px solid var(--color-bp-cobre-500);
      outline-offset: 1px;
    }

    /* --- Tables rail, below the pool ------------------------------------------------ */
    .board-rail {
      margin-top: var(--spacing-5);
      padding: var(--spacing-3) var(--spacing-4) var(--spacing-4);
      border: 1px solid var(--color-bp-border);
      border-radius: var(--radius-lg);
      background: var(--color-bp-hueso-50);
    }

    .board-rail__title {
      font-family: 'Fraunces', serif;
      font-size: 1rem;
      font-weight: 600;
      color: var(--color-bp-text);
      margin: 0 0 var(--spacing-3);
    }

    /* One row, scrolled horizontally rather than wrapped: wrapping would grow the rail's height
       with every table added and eventually swallow the pool it sits under. */
    .board-rail__list {
      display: flex;
      align-items: stretch;
      gap: var(--spacing-3);
      margin: 0;
      padding: 0 0 var(--spacing-2);
      list-style: none;
      overflow-x: auto;
      overscroll-behavior-x: contain;
    }

    /* Narrower cards than the first pass — at 13rem roughly six tables fit across a
       desktop board before the rail needs scrolling at all. */
    .board-rail__list > li {
      flex: 0 0 13rem;
      max-width: 13rem;
    }

    /* The tile is pinned beside the scroller, not inside it, so it stays reachable at any table
       count and keyboard focus on it is never off-screen. */
    .board-rail__row {
      display: flex;
      align-items: stretch;
      gap: var(--spacing-3);
      min-width: 0;
    }

    .board-rail__row > .board-rail__list {
      flex: 1 1 auto;
      min-width: 0;
    }

    .board-rail__row > .add-table {
      flex: 0 0 12rem;
    }

    @media (max-width: 640px) {
      .board-rail__row {
        flex-direction: column;
      }

      .board-rail__row > .add-table {
        flex: 0 0 auto;
      }
    }

    .add-table {
      display: flex;
      flex-direction: column;
      gap: var(--spacing-2);
      height: 100%;
      padding: var(--spacing-3);
      /* Encloses the "Añadir mesa" form, so it reads as a control boundary too — 3:1, not 1.83:1. */
      border: 1px dashed var(--color-bp-text-muted);
      border-radius: var(--radius-lg);
      background: var(--color-bp-surface);
    }

    .add-table__hint {
      margin: 0;
      font-size: 0.75rem;
      line-height: 1.35;
      color: var(--color-bp-text-muted);
    }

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
    }

    .modal-panel h2 {
      font-family: 'Fraunces', serif;
      font-size: 1.25rem;
      margin: 0 0 var(--spacing-3);
      color: var(--color-bp-text);
    }
  `,
})
export class TableBoardComponent implements OnInit {
  private readonly api = inject(TableManagementApiService);
  private readonly entriesApi = inject(EntriesApiService);

  readonly competitionId = input.required<string>();
  // Configurable so an embedding parent (e.g. the wizard's "Mesas" step) can nest this heading
  // correctly instead of getting a second, wrongly-leveled/English-only <h1> inside its own
  // heading hierarchy. Defaults preserve the standalone /tables route's markup byte-for-byte
  // (E2E-locked: `page.getByRole('heading', { name: 'Gestión de mesas' })`).
  readonly headingLevel = input<1 | 2>(1);
  readonly heading = input('Gestión de mesas');
  // FR-061 / Session 2026-09-19 clarification: the wizard/standalone table-management route is
  // read-only once the competition is InEvaluation or Finalized. Every drop list and drag source
  // is disabled, the "Añadir mesa" section is hidden, and the detail modal's "Mover a" control is
  // hidden — click-to-detail (open the modal, read it, Close) stays available unchanged.
  readonly readOnly = input(false);

  // FR-007: an un-submitted "Añadir mesa" name is the only in-progress, un-persisted state this
  // board ever holds (every other mutation -- drag-drop, click-to-detail "Mover a" -- saves
  // immediately via the API) -- so dirtiness tracks exactly that field.
  readonly dirtyChange = output<boolean>();
  // Drives the wizard stepper marker colour (via the tables-step wrapper). See boardStatus below.
  readonly statusChange = output<'complete' | 'partial'>();

  protected readonly tables = signal<TableSummary[]>([]);
  protected readonly entries = signal<EntryListItem[]>([]);
  protected readonly judges = signal<JudgeListItem[]>([]);
  protected readonly loadError = signal<string | null>(null);

  protected readonly newTableName = signal('');
  protected readonly creatingTable = signal(false);
  protected readonly createError = signal<string | null>(null);
  protected readonly nameError = signal<string | null>(null);

  protected readonly dragError = signal<string | null>(null);
  protected readonly bosWarning = signal<string | null>(null);
  protected readonly conflictDialog = signal<ResolvedConflict[] | null>(null);

  protected readonly selectedDetail = signal<DetailModalContent | null>(null);

  // The tables' own judge lists carry no declaration, so it comes from the competition's judges.
  protected readonly judgesWithAllergies = computed(
    () =>
      new Set(
        this.judges()
          .filter((judge) => judge.allergies)
          .map((judge) => judge.id),
      ),
  );

  protected readonly unassignedJudges = computed(() => {
    const assignedIds = new Set(this.tables().flatMap((table) => table.judges.map((j) => j.id)));
    return this.judges()
      .filter((judge) => !assignedIds.has(judge.id))
      .sort((a, b) => a.displayName.localeCompare(b.displayName));
  });

  protected readonly unassignedBeers = computed(() =>
    this.entries().filter((entry) => entry.tastingTableId === null),
  );

  // With a real competition's worth of entries the pool is the thing you scroll, so it gets
  // a toolbar. Filtering is presentational only — it narrows what the pool renders and never
  // touches what is assigned, so a filtered-out beer stays exactly where it was.
  protected readonly beerQuery = signal('');
  protected readonly styleFilter = signal('');
  protected readonly categoryFilter = signal('');
  // Default 'style' rather than the API's blind-code order: the organizer places beers by spreading
  // styles across tables, and that is far easier when like styles arrive next to each other.
  protected readonly sortBy = signal<BeerSort>('style');

  protected readonly styleOptions = computed(() =>
    [...new Set(this.unassignedBeers().map((entry) => entry.styleName))].sort((a, b) =>
      a.localeCompare(b),
    ),
  );

  protected readonly categoryOptions = computed(() =>
    [
      ...new Set(
        this.unassignedBeers()
          .map((entry) => entry.competitionCategoryName)
          .filter((name): name is string => name !== null),
      ),
    ].sort((a, b) => a.localeCompare(b)),
  );

  // Over ALL entries (not just unassignedBeers) — a category's color must stay identical
  // whether its beers are seated on a table or still in the pool, so a beer that gets dragged onto
  // a table cannot silently change color underneath the organizer.
  protected readonly categoryColorMap = computed(() =>
    buildCategoryColorMap(
      this.entries()
        .map((entry) => entry.competitionCategoryName)
        .filter((name): name is string => name !== null),
    ),
  );

  protected readonly isFiltering = computed(
    () =>
      this.beerQuery().trim().length > 0 ||
      this.styleFilter().length > 0 ||
      this.categoryFilter().length > 0,
  );

  private readonly filteredUnassignedBeers = computed(() => {
    const query = this.beerQuery().trim().toLocaleLowerCase();
    const style = this.styleFilter();
    const category = this.categoryFilter();
    return this.unassignedBeers().filter((entry) => {
      if (style && entry.styleName !== style) {
        return false;
      }
      if (category && entry.competitionCategoryName !== category) {
        return false;
      }
      if (!query) {
        return true;
      }
      return (
        entry.blindCode.toLocaleLowerCase().includes(query) ||
        entry.styleName.toLocaleLowerCase().includes(query)
      );
    });
  });

  protected readonly visibleUnassignedBeers = computed(() => {
    const sort = this.sortBy();
    // Sorted copy: the filter computed above must keep returning the API's own order untouched so
    // switching sort back to "code" is lossless.
    return [...this.filteredUnassignedBeers()].sort((a, b) => {
      switch (sort) {
        case 'style':
          return a.styleName.localeCompare(b.styleName) || a.blindCode.localeCompare(b.blindCode);
        case 'category':
          // Entries with no competition category sort last rather than clumping under "".
          return (
            (a.competitionCategoryName ?? '\uffff').localeCompare(
              b.competitionCategoryName ?? '\uffff',
            ) ||
            a.styleName.localeCompare(b.styleName) ||
            a.blindCode.localeCompare(b.blindCode)
          );
        case 'abv':
          return b.abvPercent - a.abvPercent || a.blindCode.localeCompare(b.blindCode);
        default:
          return a.blindCode.localeCompare(b.blindCode);
      }
    });
  });

  protected readonly judgeDropListIds = computed(() => [
    UNASSIGNED_JUDGES_LIST_ID,
    ...this.tables().map((table) => `${JUDGES_PREFIX}${table.id}`),
  ]);

  protected readonly beerDropListIds = computed(() => [
    UNASSIGNED_BEERS_LIST_ID,
    ...this.tables().map((table) => `${BEERS_PREFIX}${table.id}`),
  ]);

  protected readonly tableOptions = computed<TableOption[]>(() =>
    this.tables().map((table) => ({ id: table.id, name: table.name })),
  );

  // There is no required field on this board — creating tables and assigning beers/judges to
  // them is entirely optional, so per the completion rule (complete = every required field
  // filled) this step is always complete once visited.
  protected readonly boardStatus = computed<'complete' | 'partial'>(() => 'complete');

  constructor() {
    // Filter options are derived from the pool, so assigning the last beer of a style removes that
    // style's option. Without this the <select> would have no matching option and render blank
    // while the filter was still applied — the pool showing "no matches" next to a control that
    // claims nothing is filtered. Clearing the now-meaningless filter is the honest resolution.
    effect(() => {
      const style = this.styleFilter();
      if (style && !this.styleOptions().includes(style)) {
        this.styleFilter.set('');
      }
    });
    effect(() => {
      const category = this.categoryFilter();
      if (category && !this.categoryOptions().includes(category)) {
        this.categoryFilter.set('');
      }
    });
    effect(() => {
      this.dirtyChange.emit(this.newTableName().trim().length > 0);
    });
    effect(() => {
      this.statusChange.emit(this.boardStatus());
    });
  }

  // input.required() is only guaranteed to be resolved starting from ngOnInit -- reading it in
  // the constructor throws NG0950 (and would silently race in production, since the constructor
  // runs before Angular finishes binding template inputs onto this instance).
  ngOnInit(): void {
    this.loadAll();
  }

  private loadAll(): void {
    this.loadError.set(null);
    forkJoin({
      tables: this.api.getTables(this.competitionId()),
      entries: this.entriesApi.getEntries(this.competitionId()),
      judges: this.api.getJudges(this.competitionId()),
    }).subscribe({
      next: ({ tables, entries, judges }) => {
        // "Añadir mesa" is usable while this load is in flight, so a table created meanwhile may be
        // missing from the response: keep it instead of replacing the whole list.
        const loadedIds = new Set(tables.map((table) => table.id));
        this.tables.update((current) => [
          ...tables,
          ...current.filter((table) => !loadedIds.has(table.id)),
        ]);
        this.entries.set(entries);
        this.judges.set(judges);
      },
      error: (error: unknown) => this.loadError.set(errorMessage(error)),
    });
  }

  protected onNewTableNameChange(name: string): void {
    this.newTableName.set(name);
    this.nameError.set(null);
    this.createError.set(null);
  }

  protected onCreateTable(): void {
    const name = this.newTableName().trim();
    if (!name || this.creatingTable()) {
      return;
    }

    this.creatingTable.set(true);
    this.createError.set(null);
    this.nameError.set(null);

    this.api.createTable(this.competitionId(), { name, judgeIds: [], beerEntryIds: [] }).subscribe({
      next: (result) => {
        this.creatingTable.set(false);
        this.newTableName.set('');
        this.tables.update((tables) => [...tables, toSummary(result)]);
        this.showBosWarningIfAny(result.bosFlaggedEntryIds);
      },
      error: (error: unknown) => {
        this.creatingTable.set(false);
        const { name } = fieldMessages(error, NAME_MESSAGES).fields;
        if (name) {
          this.nameError.set(name);
          // The message of the field is not announced; this notice is.
          this.createError.set('Revisa los datos marcados.');
        } else {
          this.handleMutationError(error, this.createError);
        }
      },
    });
  }

  protected onJudgeClicked(judgeId: string): void {
    const judge = this.judges().find((j) => j.id === judgeId);
    if (!judge) {
      return;
    }
    this.selectedDetail.set({
      kind: 'judge',
      id: judge.id,
      displayName: judge.displayName,
      email: judge.email,
      allergies: judge.allergies,
    });
  }

  protected onBeerClicked(entryId: string): void {
    const entry = this.entries().find((e) => e.id === entryId);
    if (!entry) {
      return;
    }
    this.selectedDetail.set({
      kind: 'beer',
      id: entry.id,
      blindCode: entry.blindCode,
      styleName: entry.styleName,
      competitionCategoryName: entry.competitionCategoryName,
      bjcpCategoryNumber: entry.bjcpCategoryNumber,
      bjcpCategoryName: entry.bjcpCategoryName,
      abvPercent: entry.abvPercent,
      abvLow: entry.abvLow,
      abvHigh: entry.abvHigh,
    });
  }

  // Set-membership computation, not a hardcoded single assignment (a judge can theoretically be
  // seated at more than one table; a beer's uniqueness is enforced server-side but computed the
  // same way for symmetry).
  protected selectedAssignedTableIds(): string[] {
    const detail = this.selectedDetail();
    if (!detail) {
      return [];
    }
    if (detail.kind === 'judge') {
      return this.tables()
        .filter((table) => table.judges.some((j) => j.id === detail.id))
        .map((table) => table.id);
    }
    const entry = this.entries().find((e) => e.id === detail.id);
    return entry?.tastingTableId ? [entry.tastingTableId] : [];
  }

  // Keyboard-accessible equivalent of the drag-and-drop reassignment (invoked from the detail
  // modal's "Mover a" control).
  protected onModalMove(targetTableId: string | null): void {
    const detail = this.selectedDetail();
    if (!detail) {
      return;
    }
    const fromTableIds = this.selectedAssignedTableIds();
    this.selectedDetail.set(null);

    if (detail.kind === 'judge') {
      this.moveJudge(detail.id, fromTableIds, targetTableId);
    } else {
      this.moveBeer(detail.id, fromTableIds[0] ?? null, targetTableId);
    }
  }

  protected onJudgesDropped(event: CdkDragDrop<unknown>): void {
    if (event.previousContainer === event.container) {
      return;
    }
    const judgeId = event.item.data as string;
    const fromTableId = parseTableId(
      event.previousContainer.id,
      JUDGES_PREFIX,
      UNASSIGNED_JUDGES_LIST_ID,
    );
    const toTableId = parseTableId(event.container.id, JUDGES_PREFIX, UNASSIGNED_JUDGES_LIST_ID);
    this.moveJudge(judgeId, fromTableId ? [fromTableId] : [], toTableId);
  }

  protected onBeersDropped(event: CdkDragDrop<unknown>): void {
    if (event.previousContainer === event.container) {
      return;
    }
    const entryId = event.item.data as string;
    const fromTableId = parseTableId(
      event.previousContainer.id,
      BEERS_PREFIX,
      UNASSIGNED_BEERS_LIST_ID,
    );
    const toTableId = parseTableId(event.container.id, BEERS_PREFIX, UNASSIGNED_BEERS_LIST_ID);
    this.moveBeer(entryId, fromTableId, toTableId);
  }

  // Removes from every source table first (sequentially — a judge in >1 table is only reachable
  // via this same "Mover a" path, which always fully replaces membership), then adds to the
  // target. Each leg only mutates local state once its own PUT resolves, so a mid-flight failure
  // never leaves local state ahead of the server: the caller sees exactly what actually committed.
  private moveJudge(judgeId: string, fromTableIds: string[], toTableId: string | null): void {
    this.dragError.set(null);
    this.removeJudgeFromTables(judgeId, fromTableIds, 0, () => {
      if (!toTableId || fromTableIds.includes(toTableId)) {
        return;
      }
      this.addJudgeToTable(judgeId, toTableId);
    });
  }

  private removeJudgeFromTables(
    judgeId: string,
    tableIds: string[],
    index: number,
    onDone: () => void,
  ): void {
    if (index >= tableIds.length) {
      onDone();
      return;
    }
    const current = this.tables().find((table) => table.id === tableIds[index]);
    if (!current) {
      this.removeJudgeFromTables(judgeId, tableIds, index + 1, onDone);
      return;
    }

    const request: TableAssignmentRequest = {
      name: current.name,
      judgeIds: current.judges.filter((j) => j.id !== judgeId).map((j) => j.id),
      beerEntryIds: current.samples.map((s) => s.beerEntryId),
    };
    this.api.updateTable(this.competitionId(), current.id, request).subscribe({
      next: (result) => {
        this.applyMutationResult(result);
        this.removeJudgeFromTables(judgeId, tableIds, index + 1, onDone);
      },
      error: (error: unknown) => this.handleMutationError(error, this.dragError),
    });
  }

  private addJudgeToTable(judgeId: string, tableId: string): void {
    const current = this.tables().find((table) => table.id === tableId);
    if (!current) {
      return;
    }
    const request: TableAssignmentRequest = {
      name: current.name,
      judgeIds: [...current.judges.map((j) => j.id), judgeId],
      beerEntryIds: current.samples.map((s) => s.beerEntryId),
    };
    this.api.updateTable(this.competitionId(), tableId, request).subscribe({
      next: (result) => this.applyMutationResult(result),
      error: (error: unknown) => this.handleMutationError(error, this.dragError),
    });
  }

  // Cross-table beer move needs two sequential PUTs (remove from source's set, then add to
  // target's) — the add only fires once the remove has actually committed, so a failure on the
  // add leg leaves the beer correctly unassigned rather than duplicated or lost.
  private moveBeer(entryId: string, fromTableId: string | null, toTableId: string | null): void {
    this.dragError.set(null);
    if (fromTableId === toTableId) {
      return;
    }

    if (!fromTableId) {
      if (toTableId) {
        this.addBeerToTable(entryId, toTableId);
      }
      return;
    }

    const current = this.tables().find((table) => table.id === fromTableId);
    if (!current) {
      return;
    }
    const request: TableAssignmentRequest = {
      name: current.name,
      judgeIds: current.judges.map((j) => j.id),
      beerEntryIds: current.samples.map((s) => s.beerEntryId).filter((id) => id !== entryId),
    };
    this.api.updateTable(this.competitionId(), fromTableId, request).subscribe({
      next: (result) => {
        this.applyMutationResult(result);
        if (toTableId) {
          this.addBeerToTable(entryId, toTableId);
        }
      },
      error: (error: unknown) => this.handleMutationError(error, this.dragError),
    });
  }

  private addBeerToTable(entryId: string, tableId: string): void {
    const current = this.tables().find((table) => table.id === tableId);
    if (!current) {
      return;
    }
    const request: TableAssignmentRequest = {
      name: current.name,
      judgeIds: current.judges.map((j) => j.id),
      beerEntryIds: [...current.samples.map((s) => s.beerEntryId), entryId],
    };
    this.api.updateTable(this.competitionId(), tableId, request).subscribe({
      next: (result) => this.applyMutationResult(result),
      error: (error: unknown) => this.handleMutationError(error, this.dragError),
    });
  }

  // The mutation response is the authoritative membership for this one table — reconcile
  // `tables` from it directly. `entries` is refetched wholesale instead of patched incrementally:
  // FR-018's BOS flag/unflag is competition-wide and can touch entries far outside this table's
  // own membership (an entry at a different table, or still unassigned), and the mutation
  // response only reports newly-*flagged* ids, never newly-*unflagged* ones — so a full refetch
  // is the only way to stay correct in both directions rather than silently going stale until the
  // next page load (found by the E2E: the BOS banner announced correctly but the flagged
  // token's visual state didn't update without a reload).
  private applyMutationResult(result: TableMutationResult): void {
    const summary = toSummary(result);
    this.tables.update((tables) => {
      const index = tables.findIndex((table) => table.id === summary.id);
      if (index === -1) {
        return [...tables, summary];
      }
      const next = [...tables];
      next[index] = summary;
      return next;
    });

    this.entriesApi.getEntries(this.competitionId()).subscribe({
      next: (entries) => this.entries.set(entries),
      error: (error: unknown) => this.handleMutationError(error, this.dragError),
    });

    this.showBosWarningIfAny(result.bosFlaggedEntryIds);
  }

  private showBosWarningIfAny(bosFlaggedEntryIds: string[]): void {
    if (bosFlaggedEntryIds.length === 0) {
      return;
    }
    const count = bosFlaggedEntryIds.length;
    this.bosWarning.set(
      count === 1
        ? '1 cerveza deja de ser válida para Best of Show (BOS).'
        : `${count} cervezas dejan de ser válidas para Best of Show (BOS).`,
    );
  }

  // Deliberately leaves sortBy alone: it is an ordering preference, not a filter, and resetting it
  // would silently reshuffle the pool the organizer is working through.
  protected clearFilters(): void {
    this.beerQuery.set('');
    this.styleFilter.set('');
    this.categoryFilter.set('');
  }

  protected dismissBosWarning(): void {
    this.bosWarning.set(null);
  }

  protected dismissConflictDialog(): void {
    this.conflictDialog.set(null);
  }

  private handleMutationError(error: unknown, messageSignal: WritableSignal<string | null>): void {
    const apiError = asApiError(error);
    if (apiError.urn === 'urn:birrapoint:conflict-of-interest') {
      const rawConflicts = (apiError.extensions['conflicts'] as RawConflict[] | undefined) ?? [];
      this.conflictDialog.set(this.resolveConflicts(rawConflicts));
      return;
    }
    // `name` is not here: a table is not renamed on the board, only created (see onCreateTable()).
    const { judgeIds, beerEntryIds } = fieldMessages(error, SEATING_MESSAGES).fields;
    messageSignal.set(judgeIds ?? beerEntryIds ?? errorMessage(error));
  }

  private resolveConflicts(rawConflicts: RawConflict[]): ResolvedConflict[] {
    const judgesById = new Map(this.judges().map((judge) => [judge.id, judge]));
    const entriesById = new Map(this.entries().map((entry) => [entry.id, entry]));
    return rawConflicts.map((conflict) => ({
      judgeDisplayName: judgesById.get(conflict.judgeId)?.displayName ?? conflict.judgeId,
      blindCodes: conflict.beerEntryIds.map((id) => entriesById.get(id)?.blindCode ?? id),
    }));
  }
}
