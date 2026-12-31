import { TestBed } from '@angular/core/testing';
import { of, Subject, throwError } from 'rxjs';

import { ApiError } from '../../core/api/api-error';
import { EntriesApiService } from '../../core/api/entries-api.service';
import type { EntryListItem } from '../../core/api/entries-api.service';
import { TableBoardComponent } from './table-board.component';
import { TableManagementApiService } from './table-management-api.service';
import type {
  JudgeListItem,
  TableMutationResult,
  TableSummary,
} from './table-management-api.service';

function tableFixture(overrides: Partial<TableSummary> = {}): TableSummary {
  return {
    id: 't1',
    name: 'Mesa 1',
    state: 'Open',
    judges: [{ id: 'j1', email: 'ada@example.com', displayName: 'Ada Lovelace' }],
    samples: [
      {
        beerEntryId: 'e1',
        blindCode: 'AB12',
        styleCode: '4A',
        styleName: 'Munich Helles',
        abvPercent: 5.2,
        abvLow: 4.5,
        abvHigh: 5.5,
        notValidForBos: false,
        competitionCategoryName: null,
        bjcpCategoryNumber: null,
        bjcpCategoryName: null,
      },
    ],
    progress: { submitted: 0, total: 1 },
    stats: { meanAbv: 5, styleCount: 1, styles: ['Munich Helles'] },
    ...overrides,
  };
}

function entriesFixture(): EntryListItem[] {
  return [
    {
      id: 'e1',
      blindCode: 'AB12',
      styleCode: '4A',
      styleName: 'Munich Helles',
      abvPercent: 5.2,
      abvLow: 4.5,
      abvHigh: 5.5,
      beerName: 'Golden Helles',
      notValidForBos: false,
      competitionCategoryName: null,
      bjcpCategoryNumber: null,
      bjcpCategoryName: null,
      tastingTableId: 't1',
      tastingTableName: 'Mesa 1',
    },
    {
      id: 'e2',
      blindCode: 'CD34',
      styleCode: '21A',
      styleName: 'American IPA',
      abvPercent: 6.8,
      abvLow: 6,
      abvHigh: 7.5,
      beerName: 'Hazy Dream',
      notValidForBos: false,
      competitionCategoryName: null,
      bjcpCategoryNumber: null,
      bjcpCategoryName: null,
      tastingTableId: null,
      tastingTableName: null,
    },
  ];
}

function judgesFixture(): JudgeListItem[] {
  return [
    { id: 'j1', email: 'ada@example.com', displayName: 'Ada Lovelace', allergies: null },
    { id: 'j2', email: 'grace@example.com', displayName: 'Grace Hopper', allergies: null },
  ];
}

function buttonWithText(root: Element, text: string): HTMLButtonElement {
  const buttons = [...root.querySelectorAll('button')] as HTMLButtonElement[];
  const match = buttons.find((button) => button.textContent?.trim() === text);
  if (!match) {
    throw new Error(`No button with text "${text}" found`);
  }
  return match;
}

describe('TableBoardComponent', () => {
  let fakeApi: {
    getTables: jest.Mock;
    getJudges: jest.Mock;
    createTable: jest.Mock;
    updateTable: jest.Mock;
  };
  let fakeEntriesApi: { getEntries: jest.Mock };

  beforeEach(() => {
    fakeApi = {
      getTables: jest.fn().mockReturnValue(of([tableFixture()])),
      getJudges: jest.fn().mockReturnValue(of(judgesFixture())),
      createTable: jest.fn(),
      updateTable: jest.fn(),
    };
    fakeEntriesApi = {
      getEntries: jest.fn().mockReturnValue(of(entriesFixture())),
    };
    TestBed.configureTestingModule({
      providers: [
        { provide: TableManagementApiService, useValue: fakeApi },
        { provide: EntriesApiService, useValue: fakeEntriesApi },
      ],
    });
  });

  function createComponent(competitionId = 'c1') {
    const fixture = TestBed.createComponent(TableBoardComponent);
    fixture.componentRef.setInput('competitionId', competitionId);
    fixture.detectChanges();
    return fixture;
  }

  it('loads tables, entries, and judges on init', () => {
    createComponent();

    expect(fakeApi.getTables).toHaveBeenCalledWith('c1');
    expect(fakeEntriesApi.getEntries).toHaveBeenCalledWith('c1');
    expect(fakeApi.getJudges).toHaveBeenCalledWith('c1');
  });

  it('computes the Unassigned column as the set difference of judges/beers not on any table', () => {
    const fixture = createComponent();

    // j1 is seated at Mesa 1 (table fixture); j2 is not on any table.
    expect(fixture.componentInstance['unassignedJudges']()).toEqual([
      { id: 'j2', email: 'grace@example.com', displayName: 'Grace Hopper', allergies: null },
    ]);
    // e1 is seated at Mesa 1; e2 has tastingTableId === null.
    expect(fixture.componentInstance['unassignedBeers']().map((e) => e.id)).toEqual(['e2']);
  });

  it('renders a MesaCard per loaded table', () => {
    const fixture = createComponent();

    expect(fixture.nativeElement.querySelector('[data-table-id="t1"]')).not.toBeNull();
  });

  it('creates a table with an empty judge/entry set and appends it', () => {
    const fixture = createComponent();
    const newTable = tableFixture({ id: 't2', name: 'Mesa 2', judges: [], samples: [] });
    fakeApi.createTable.mockReturnValue(of({ ...newTable, bosFlaggedEntryIds: [] }));

    const input = fixture.nativeElement.querySelector('input#new-table-name') as HTMLInputElement;
    input.value = 'Mesa 2';
    input.dispatchEvent(new Event('input'));
    fixture.detectChanges();

    buttonWithText(fixture.nativeElement, 'Añadir mesa').click();
    fixture.detectChanges();

    expect(fakeApi.createTable).toHaveBeenCalledWith('c1', {
      name: 'Mesa 2',
      judgeIds: [],
      beerEntryIds: [],
    });
    expect(fixture.nativeElement.querySelector('[data-table-id="t2"]')).not.toBeNull();
  });

  it.each([
    { serverList: 'does not contain it yet', loadedIds: ['t1'] },
    { serverList: 'already contains it', loadedIds: ['t1', 't2'] },
  ])(
    'keeps a table created before the initial load resolves, once, when the loaded list $serverList',
    ({ loadedIds }) => {
      const initialTables = new Subject<TableSummary[]>();
      fakeApi.getTables.mockReturnValue(initialTables);
      const fixture = createComponent();
      const newTable = tableFixture({ id: 't2', name: 'Mesa 2', judges: [], samples: [] });
      fakeApi.createTable.mockReturnValue(of({ ...newTable, bosFlaggedEntryIds: [] }));

      const input = fixture.nativeElement.querySelector('input#new-table-name') as HTMLInputElement;
      input.value = 'Mesa 2';
      input.dispatchEvent(new Event('input'));
      fixture.detectChanges();
      buttonWithText(fixture.nativeElement, 'Añadir mesa').click();

      initialTables.next(loadedIds.map((id) => (id === 't2' ? newTable : tableFixture({ id }))));
      initialTables.complete();
      fixture.detectChanges();

      expect(fixture.componentInstance['tables']().map((table) => table.id)).toEqual(['t1', 't2']);
      expect(fixture.nativeElement.querySelectorAll('[data-table-id="t2"]')).toHaveLength(1);
    },
  );

  it('surfaces a validation error message when table creation fails with 400', () => {
    const fixture = createComponent();
    fakeApi.createTable.mockReturnValue(
      throwError(
        () =>
          new ApiError({
            status: 400,
            title: 'Invalid request',
            urn: 'urn:birrapoint:validation',
            detail: 'English text of the API.',
            errors: { name: ['A table with this name already exists in this competition.'] },
          }),
      ),
    );

    const input = fixture.nativeElement.querySelector('input#new-table-name') as HTMLInputElement;
    input.value = 'Mesa 1';
    input.dispatchEvent(new Event('input'));
    fixture.detectChanges();

    buttonWithText(fixture.nativeElement, 'Añadir mesa').click();
    fixture.detectChanges();

    expect(fixture.nativeElement.querySelector('#new-table-name-error')?.textContent).toContain(
      'no puede repetirse',
    );
    expect(fixture.nativeElement.querySelector('[role="alert"]')?.textContent).toContain(
      'Revisa los datos marcados',
    );

    input.value = 'Mesa 2';
    input.dispatchEvent(new Event('input'));
    fixture.detectChanges();

    expect(fixture.nativeElement.querySelector('#new-table-name-error')).toBeNull();
    expect(fixture.nativeElement.querySelector('[role="alert"]')).toBeNull();
  });

  it('shows the BOS warning banner when a mutation response has non-empty bosFlaggedEntryIds', () => {
    const fixture = createComponent();
    const result: TableMutationResult = {
      ...tableFixture({ id: 't2' }),
      bosFlaggedEntryIds: ['e5', 'e6'],
    };
    fakeApi.createTable.mockReturnValue(of(result));

    const input = fixture.nativeElement.querySelector('input#new-table-name') as HTMLInputElement;
    input.value = 'Mesa 2';
    input.dispatchEvent(new Event('input'));
    fixture.detectChanges();
    buttonWithText(fixture.nativeElement, 'Añadir mesa').click();
    fixture.detectChanges();

    expect(fixture.nativeElement.textContent).toContain(
      '2 cervezas dejan de ser válidas para Best of Show (BOS).',
    );
  });

  it('refetches entries after a successful mutation so BOS flags outside the mutated table stay current', () => {
    // Regression: bosFlaggedEntryIds only reports newly-flagged ids (never unflagged ones), and
    // FR-018 can touch entries far outside the mutated table's own membership — patching `entries`
    // incrementally from the mutation response alone can't stay correct in both directions. Found
    // by the E2E: the BOS banner announced correctly but a flagged token's visual state stayed
    // stale until a full reload.
    const fixture = createComponent();
    fakeEntriesApi.getEntries.mockClear();
    const mutationResult: TableMutationResult = {
      ...tableFixture({ judges: [judgesFixture()[0], judgesFixture()[1]] }),
      bosFlaggedEntryIds: ['e5'],
    };
    fakeApi.updateTable.mockReturnValue(of(mutationResult));

    fixture.componentInstance['onJudgeClicked']('j2');
    fixture.detectChanges();
    fixture.componentInstance['onModalMove']('t1');

    expect(fakeEntriesApi.getEntries).toHaveBeenCalledWith('c1');
  });

  it('opens the beer detail modal with modal content resolved from the entries list, including real ABV%', () => {
    const fixture = createComponent();

    fixture.componentInstance['onBeerClicked']('e2');
    fixture.detectChanges();

    const text = fixture.nativeElement.textContent as string;
    expect(text).toContain('CD34');
    expect(text).toContain('American IPA');
    expect(text).toContain('6.8%');
  });

  it('opens the judge detail modal with modal content resolved from the judges list', () => {
    const fixture = createComponent();

    fixture.componentInstance['onJudgeClicked']('j2');
    fixture.detectChanges();

    const text = fixture.nativeElement.textContent as string;
    expect(text).toContain('Grace Hopper');
    expect(text).toContain('grace@example.com');
  });

  it('shows the conflict-of-interest dialog with judge/blind-code resolved messages on a 409', () => {
    const fixture = createComponent();
    fakeApi.updateTable.mockReturnValue(
      throwError(
        () =>
          new ApiError({
            status: 409,
            title: 'Conflict of interest',
            urn: 'urn:birrapoint:conflict-of-interest',
            detail: 'One or more judges have a conflict of interest.',
            extensions: { conflicts: [{ judgeId: 'j2', beerEntryIds: ['e2'] }] },
          }),
      ),
    );

    // Drive the move through the public API a keyboard-only user would use (the detail modal's
    // "Mover a" control), rather than simulating a raw CDK drop event.
    fixture.componentInstance['onJudgeClicked']('j2');
    fixture.detectChanges();
    fixture.componentInstance['onModalMove']('t1');
    fixture.detectChanges();

    const text = fixture.nativeElement.textContent as string;
    expect(text).toContain('Conflicto de interés');
    expect(text).toContain('Grace Hopper');
    expect(text).toContain('CD34');
  });

  it('moves an unassigned judge to a table via the keyboard-accessible "Mover a" control', () => {
    const fixture = createComponent();
    const mutationResult: TableMutationResult = {
      ...tableFixture({ judges: [judgesFixture()[0], judgesFixture()[1]] }),
      bosFlaggedEntryIds: [],
    };
    fakeApi.updateTable.mockReturnValue(of(mutationResult));

    fixture.componentInstance['onJudgeClicked']('j2');
    fixture.detectChanges();
    fixture.componentInstance['onModalMove']('t1');

    expect(fakeApi.updateTable).toHaveBeenCalledWith('c1', 't1', {
      name: 'Mesa 1',
      judgeIds: ['j1', 'j2'],
      beerEntryIds: ['e1'],
    });
  });

  it('uses the competitionId input rather than reading it from the route', () => {
    createComponent('other-competition');

    expect(fakeApi.getTables).toHaveBeenCalledWith('other-competition');
  });

  describe('heading (configurable so an embedding parent, e.g. the wizard, controls level/copy)', () => {
    it('defaults to an <h1>"Gestión de mesas" heading — byte-for-byte the standalone-route markup E2E locks on', () => {
      const fixture = createComponent();

      const h1 = fixture.nativeElement.querySelector('h1');
      expect(h1?.textContent?.trim()).toBe('Gestión de mesas');
      expect(fixture.nativeElement.querySelector('h2')).toBeNull();
    });

    it('renders an <h2> with the given text when headingLevel=2/heading is overridden', () => {
      const fixture = TestBed.createComponent(TableBoardComponent);
      fixture.componentRef.setInput('competitionId', 'c1');
      fixture.componentRef.setInput('headingLevel', 2);
      fixture.componentRef.setInput('heading', 'Mesas');
      fixture.detectChanges();

      expect(fixture.nativeElement.querySelector('h1')).toBeNull();
      const h2 = fixture.nativeElement.querySelector('h2');
      expect(h2?.textContent?.trim()).toBe('Mesas');
    });
  });

  it("associates the add-table label with its input via for/id (bp-input wiring, pinned for getByLabel('Nombre de la mesa'))", () => {
    const fixture = createComponent();

    const label = fixture.nativeElement.querySelector(
      'label[for="new-table-name"]',
    ) as HTMLLabelElement | null;
    expect(label?.textContent?.trim()).toBe('Nombre de la mesa');
    const input = fixture.nativeElement.querySelector('#new-table-name');
    expect(input?.tagName).toBe('INPUT');
  });

  it('exposes exactly one role="status" region, containing a "Descartar" button, when the BOS banner is shown (pinned for getByRole("status"))', () => {
    const fixture = createComponent();
    const result: TableMutationResult = {
      ...tableFixture({ id: 't2' }),
      bosFlaggedEntryIds: ['e5'],
    };
    fakeApi.createTable.mockReturnValue(of(result));

    const input = fixture.nativeElement.querySelector('input#new-table-name') as HTMLInputElement;
    input.value = 'Mesa 2';
    input.dispatchEvent(new Event('input'));
    fixture.detectChanges();
    buttonWithText(fixture.nativeElement, 'Añadir mesa').click();
    fixture.detectChanges();

    const statusRegions = fixture.nativeElement.querySelectorAll('[role="status"]');
    expect(statusRegions.length).toBe(1);
    const dismissButton = [...statusRegions[0].querySelectorAll('button')].find(
      (button: HTMLButtonElement) => button.textContent?.trim() === 'Descartar',
    );
    expect(dismissButton).toBeTruthy();
  });

  describe('dirtyChange (FR-007: an un-submitted "Añadir mesa" name must not be silently discarded)', () => {
    it('emits false on init', () => {
      const fixture = TestBed.createComponent(TableBoardComponent);
      const emitted: boolean[] = [];
      fixture.componentInstance.dirtyChange.subscribe((value) => emitted.push(value));
      fixture.componentRef.setInput('competitionId', 'c1');
      fixture.detectChanges();

      expect(emitted).toEqual([false]);
    });

    it('emits true once the organizer types a non-blank table name, and false again once cleared', () => {
      const fixture = createComponent();
      const emitted: boolean[] = [];
      fixture.componentInstance.dirtyChange.subscribe((value) => emitted.push(value));

      const input = fixture.nativeElement.querySelector('input#new-table-name') as HTMLInputElement;
      input.value = 'Mesa en progreso';
      input.dispatchEvent(new Event('input'));
      fixture.detectChanges();
      expect(emitted).toEqual([true]);

      input.value = '';
      input.dispatchEvent(new Event('input'));
      fixture.detectChanges();
      expect(emitted).toEqual([true, false]);
    });

    it('treats a whitespace-only name as not dirty', () => {
      const fixture = createComponent();
      const emitted: boolean[] = [];
      fixture.componentInstance.dirtyChange.subscribe((value) => emitted.push(value));

      const input = fixture.nativeElement.querySelector('input#new-table-name') as HTMLInputElement;
      input.value = '   ';
      input.dispatchEvent(new Event('input'));
      fixture.detectChanges();

      // The effect re-runs on any newTableName signal write (even '' -> '   ', still trim()==='')
      // and may re-emit `false` again -- what matters is that `true` is never emitted for
      // whitespace-only content.
      expect(emitted.every((value) => value === false)).toBe(true);
    });

    it('emits false again once the table is created and the name field clears', () => {
      const fixture = createComponent();
      fakeApi.createTable.mockReturnValue(
        of({ ...tableFixture({ id: 't2', judges: [], samples: [] }), bosFlaggedEntryIds: [] }),
      );
      const emitted: boolean[] = [];
      fixture.componentInstance.dirtyChange.subscribe((value) => emitted.push(value));

      const input = fixture.nativeElement.querySelector('input#new-table-name') as HTMLInputElement;
      input.value = 'Mesa 2';
      input.dispatchEvent(new Event('input'));
      fixture.detectChanges();
      expect(emitted).toEqual([true]);

      buttonWithText(fixture.nativeElement, 'Añadir mesa').click();
      fixture.detectChanges();

      expect(emitted).toEqual([true, false]);
    });
  });

  // Every table renders in the rail, so all of them stay reachable as drop targets. (Their
  // position relative to the pool is asserted separately, below.)
  it('renders every table inside the rail', () => {
    fakeApi.getTables.mockReturnValue(
      of([tableFixture(), tableFixture({ id: 't2', name: 'Mesa 2' })]),
    );
    const fixture = createComponent();

    const rail = fixture.nativeElement.querySelector('.board-rail') as HTMLElement;
    expect(rail.querySelectorAll('app-mesa-card').length).toBe(2);
    expect(rail.textContent).toContain('Mesas (2)');
    expect(fixture.nativeElement.querySelector('app-unassigned-column')).not.toBeNull();
  });

  it('seats the rail cards in their compact form', () => {
    const fixture = createComponent();

    expect(fixture.nativeElement.querySelector('.mesa-card--compact')).not.toBeNull();
  });

  it('shows a first-run hint inside the add-table tile when no table exists yet', () => {
    fakeApi.getTables.mockReturnValue(of([]));
    const fixture = createComponent();

    const hint = fixture.nativeElement.querySelector('.add-table__hint') as HTMLElement;
    expect(hint.textContent).toContain('Crea la primera mesa');
    // …and disappears once there is one, so the tile stops competing with the tables for width.
    fakeApi.getTables.mockReturnValue(of([tableFixture()]));
    const withTable = createComponent();
    expect(withTable.nativeElement.querySelector('.add-table__hint')).toBeNull();
  });

  // Pending work reads first, tables underneath — the organizer scans what is left to
  // place and drops downward into the rail.
  it('renders the unassigned pool above the tables rail', () => {
    const fixture = createComponent();

    const pool = fixture.nativeElement.querySelector('app-unassigned-column') as HTMLElement;
    const rail = fixture.nativeElement.querySelector('.board-rail') as HTMLElement;
    expect(pool.compareDocumentPosition(rail) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
  });

  // In the rail's row so it costs no vertical space, but pinned BESIDE the scrolling list rather
  // than inside it: as the last <li> it made a form the Nth item of a list of tables, and scrolled
  // out of reach (with keyboard focus on it) once the rail overflowed.
  it('pins the add-table controls beside the rail list, not inside it', () => {
    const fixture = createComponent();

    const rail = fixture.nativeElement.querySelector('.board-rail') as HTMLElement;
    expect(rail.querySelector('#new-table-name')).not.toBeNull();
    expect(rail.querySelector('.board-rail__row > .add-table')).not.toBeNull();
    expect(rail.querySelector('.board-rail__list .add-table')).toBeNull();
    // Every item of the tables list is a table, so its reported length matches the table count.
    expect(rail.querySelectorAll('.board-rail__list > li').length).toBe(
      fixture.componentInstance['tables']().length,
    );
  });

  describe('pool filters', () => {
    function poolTokens(fixture: ReturnType<typeof createComponent>): string[] {
      return [...fixture.nativeElement.querySelectorAll('#beers-unassigned [data-entry-id]')].map(
        (token) => (token as HTMLElement).getAttribute('data-entry-id') ?? '',
      );
    }

    function multiEntryFixture(): EntryListItem[] {
      return [
        {
          ...entriesFixture()[1],
          id: 'e2',
          blindCode: 'CD34',
          styleName: 'American IPA',
          competitionCategoryName: 'Lupuladas',
          tastingTableId: null,
        },
        {
          ...entriesFixture()[1],
          id: 'e3',
          blindCode: 'EF56',
          styleName: 'Munich Helles',
          // Distinct ABVs on purpose: with both at the same value the "sort by ABV" assertion
          // below is satisfied by the blind-code tiebreak alone and cannot fail.
          abvPercent: 9.1,
          competitionCategoryName: 'Clásicos',
          tastingTableId: null,
        },
      ];
    }

    it('filters the pool by blind code or style, without touching what is assigned', () => {
      fakeEntriesApi.getEntries.mockReturnValue(of(multiEntryFixture()));
      const fixture = createComponent();
      expect(poolTokens(fixture)).toEqual(['e2', 'e3']);

      const search = fixture.nativeElement.querySelector(
        'input[type="search"]',
      ) as HTMLInputElement;
      search.value = 'helles';
      search.dispatchEvent(new Event('input'));
      fixture.detectChanges();

      expect(poolTokens(fixture)).toEqual(['e3']);
      // Filtering is presentational: the tables' own membership is untouched.
      expect(fakeApi.updateTable).not.toHaveBeenCalled();
    });

    it('filters the pool by competition category', () => {
      fakeEntriesApi.getEntries.mockReturnValue(of(multiEntryFixture()));
      const fixture = createComponent();

      const selects = [...fixture.nativeElement.querySelectorAll('select')] as HTMLSelectElement[];
      const categorySelect = selects[1];
      categorySelect.value = 'Lupuladas';
      categorySelect.dispatchEvent(new Event('change'));
      fixture.detectChanges();

      expect(poolTokens(fixture)).toEqual(['e2']);
    });

    it('orders the pool by style by default, and re-orders on demand without losing anything', () => {
      fakeEntriesApi.getEntries.mockReturnValue(of(multiEntryFixture()));
      const fixture = createComponent();

      // 'American IPA' before 'Munich Helles'.
      expect(poolTokens(fixture)).toEqual(['e2', 'e3']);

      const selects = [...fixture.nativeElement.querySelectorAll('select')] as HTMLSelectElement[];
      const sortSelect = selects[2];
      sortSelect.value = 'abv';
      sortSelect.dispatchEvent(new Event('change'));
      fixture.detectChanges();

      // Strongest first: e3 is 9.1%, e2 inherits the fixture's lower value.
      expect(poolTokens(fixture)).toEqual(['e3', 'e2']);

      // …and switching back to the API's own order is lossless.
      sortSelect.value = 'code';
      sortSelect.dispatchEvent(new Event('change'));
      fixture.detectChanges();
      expect(poolTokens(fixture)).toEqual(['e2', 'e3']);
    });

    // "Limpiar filtros" clears the filters and deliberately leaves the sort alone —
    // silently reshuffling a pool someone is working through is worse than a stale sort.
    it('leaves the sort untouched when the filters are cleared', () => {
      fakeEntriesApi.getEntries.mockReturnValue(of(multiEntryFixture()));
      const fixture = createComponent();

      const selects = [...fixture.nativeElement.querySelectorAll('select')] as HTMLSelectElement[];
      const sortSelect = selects[selects.length - 1];
      sortSelect.value = 'abv';
      sortSelect.dispatchEvent(new Event('change'));
      fixture.detectChanges();

      const search = fixture.nativeElement.querySelector(
        'input[type="search"], .board-toolbar__control',
      ) as HTMLInputElement;
      search.value = 'EF56';
      search.dispatchEvent(new Event('input'));
      fixture.detectChanges();

      buttonWithText(fixture.nativeElement, 'Limpiar filtros').click();
      fixture.detectChanges();

      expect(sortSelect.value).toBe('abv');
      expect(poolTokens(fixture)).toEqual(['e3', 'e2']);
    });

    // H4: the classic wrong-item bug. A filtered or re-sorted pool means the CDK drop index no
    // longer matches the entity's position in the source data, so the handler must resolve the
    // entity from item.data — never from currentIndex/previousIndex. currentIndex here disagrees
    // with the dragged entry's position on purpose.
    it('resolves a drop from a filtered, re-sorted pool by entity id, not by drop index', () => {
      fakeEntriesApi.getEntries.mockReturnValue(of(multiEntryFixture()));
      fakeApi.getTables.mockReturnValue(of([tableFixture()]));
      const fixture = createComponent();

      const selects = [...fixture.nativeElement.querySelectorAll('select')] as HTMLSelectElement[];
      selects[selects.length - 1].value = 'abv';
      selects[selects.length - 1].dispatchEvent(new Event('change'));
      fixture.detectChanges();

      const search = fixture.nativeElement.querySelector(
        '.board-toolbar__control',
      ) as HTMLInputElement;
      search.value = 'EF56';
      search.dispatchEvent(new Event('input'));
      fixture.detectChanges();
      expect(poolTokens(fixture)).toEqual(['e3']);

      fakeApi.updateTable.mockReturnValue(of(tableFixture()));
      fixture.componentInstance['onBeersDropped']({
        previousContainer: { id: 'beers-unassigned' },
        container: { id: 'beers-t1' },
        item: { data: 'e3' },
        previousIndex: 0,
        currentIndex: 7,
      } as never);

      expect(fakeApi.updateTable).toHaveBeenCalledTimes(1);
      const [, , payload] = fakeApi.updateTable.mock.calls[0];
      expect(payload.beerEntryIds).toContain('e3');
    });

    it('sorts entries without a competition category last rather than clumping them first', () => {
      fakeEntriesApi.getEntries.mockReturnValue(
        of([
          { ...multiEntryFixture()[0], id: 'e2', competitionCategoryName: null },
          { ...multiEntryFixture()[1], id: 'e3', competitionCategoryName: 'Clásicos' },
        ]),
      );
      const fixture = createComponent();

      const selects = [...fixture.nativeElement.querySelectorAll('select')] as HTMLSelectElement[];
      selects[2].value = 'category';
      selects[2].dispatchEvent(new Event('change'));
      fixture.detectChanges();

      expect(poolTokens(fixture)).toEqual(['e3', 'e2']);
    });

    it('reports the filtered count against the pool total, and clears back to everything', () => {
      fakeEntriesApi.getEntries.mockReturnValue(of(multiEntryFixture()));
      const fixture = createComponent();

      const search = fixture.nativeElement.querySelector(
        'input[type="search"]',
      ) as HTMLInputElement;
      search.value = 'CD34';
      search.dispatchEvent(new Event('input'));
      fixture.detectChanges();

      expect(fixture.nativeElement.textContent).toContain('Cervezas sin asignar (1 de 2)');

      buttonWithText(fixture.nativeElement, 'Limpiar filtros').click();
      fixture.detectChanges();

      expect(poolTokens(fixture)).toEqual(['e2', 'e3']);
      expect(fixture.nativeElement.textContent).toContain('Cervezas sin asignar (2)');
    });
  });

  // FR-061 / Session 2026-09-19 clarification: read-only wizard/table-board.
  describe('readOnly', () => {
    function createReadOnlyComponent() {
      const fixture = TestBed.createComponent(TableBoardComponent);
      fixture.componentRef.setInput('competitionId', 'c1');
      fixture.componentRef.setInput('readOnly', true);
      fixture.detectChanges();
      return fixture;
    }

    it('hides the "Añadir mesa" section entirely', () => {
      const fixture = createReadOnlyComponent();

      expect(fixture.nativeElement.querySelector('[aria-label="Añadir mesa"]')).toBeNull();
      expect(fixture.nativeElement.querySelector('#new-table-name')).toBeNull();
    });

    it('disables every drop list on the board', () => {
      const fixture = createReadOnlyComponent();

      const lists = [
        ...fixture.nativeElement.querySelectorAll('.mesa-seats, .mesa-tokens, .unassigned-list'),
      ] as HTMLElement[];
      expect(lists.length).toBeGreaterThan(0);
      expect(lists.every((list) => list.classList.contains('cdk-drop-list-disabled'))).toBe(true);
    });

    it('hides the "Move" control in the detail modal, while click-to-detail still opens it', () => {
      const fixture = createReadOnlyComponent();

      fixture.componentInstance['onJudgeClicked']('j2');
      fixture.detectChanges();

      expect(fixture.nativeElement.textContent).toContain('Grace Hopper');
      const buttons = [...fixture.nativeElement.querySelectorAll('button')].map(
        (button: HTMLButtonElement) => button.textContent?.trim(),
      );
      expect(buttons).not.toContain('Mover');
      expect(buttons).toContain('Cerrar');
    });
  });

  it('keeps the "Añadir mesa" section and enabled drop lists when readOnly is false (default)', () => {
    const fixture = createComponent();

    expect(fixture.nativeElement.querySelector('[aria-label="Añadir mesa"]')).not.toBeNull();
    const lists = [
      ...fixture.nativeElement.querySelectorAll('.mesa-seats, .mesa-tokens, .unassigned-list'),
    ] as HTMLElement[];
    expect(lists.some((list) => list.classList.contains('cdk-drop-list-disabled'))).toBe(false);
  });

  describe('allergies (FR-257)', () => {
    const declared = { allergens: ['Gluten' as const], other: 'Histamina' };

    function renderDeclaring(judgeId: string) {
      fakeApi.getJudges.mockReturnValue(
        of(
          judgesFixture().map((judge) =>
            judge.id === judgeId ? { ...judge, allergies: declared } : judge,
          ),
        ),
      );
      return createComponent();
    }

    const seat = (fixture: ReturnType<typeof createComponent>, id: string) =>
      fixture.nativeElement.querySelector(`[data-judge-id="${id}"]`) as HTMLElement;

    it.each([
      ['seated', 'j1', 'j2'],
      ['unassigned', 'j2', 'j1'],
    ])('marks a %s judge with text and in the accessible name', (_, marked, other) => {
      const fixture = renderDeclaring(marked);

      expect(seat(fixture, marked).textContent).toContain('Alergia');
      expect(seat(fixture, marked).getAttribute('aria-label')).toContain(
        'alergias o intolerancias declaradas',
      );
      expect(seat(fixture, other).textContent).not.toContain('Alergia');
      expect(seat(fixture, other).getAttribute('aria-label')).not.toContain('alergias');
    });

    it('reads the declaration in the judge panel, and says nothing when there is none', () => {
      const fixture = renderDeclaring('j1');

      seat(fixture, 'j1').dispatchEvent(new KeyboardEvent('keydown', { key: 'Enter' }));
      fixture.detectChanges();
      let dialog = fixture.nativeElement.querySelector('[role="dialog"]') as HTMLElement;
      expect(dialog.textContent).toContain('Cereales que contienen gluten, Otros: Histamina');

      fixture.componentInstance['onJudgeClicked']('j2');
      fixture.detectChanges();
      dialog = fixture.nativeElement.querySelector('[role="dialog"]') as HTMLElement;
      expect(dialog.textContent?.toLowerCase()).not.toContain('alergia');
    });
  });
});
