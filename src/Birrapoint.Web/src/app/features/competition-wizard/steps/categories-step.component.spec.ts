import { TestBed } from '@angular/core/testing';
import { Router } from '@angular/router';
import { of, throwError } from 'rxjs';

import { ApiError } from '../../../core/api/api-error';
import { CatalogApiService } from '../../../core/api/catalog-api.service';
import type { StyleSummary } from '../../../core/api/catalog-api.service';
import { CompetitionsApiService } from '../../../core/api/competitions-api.service';
import type { CompetitionCategoriesResponse } from '../../../core/api/competitions-api.service';
import { CategoriesStepComponent } from './categories-step.component';

function styleFixture(overrides: Partial<StyleSummary> = {}): StyleSummary {
  return {
    code: '18A',
    name: 'Blonde Ale',
    categoryNumber: '18',
    categoryName: 'Pale American Ale',
    ...overrides,
  };
}

function categoriesResponseFixture(
  overrides: Partial<CompetitionCategoriesResponse> = {},
): CompetitionCategoriesResponse {
  return { categories: [], ...overrides };
}

function groupStyleFixtures(): StyleSummary[] {
  return [
    styleFixture({ code: '18A', name: 'Blonde Ale' }),
    styleFixture({ code: '18B', name: 'American Pale Ale' }),
    styleFixture({ code: '18C', name: 'Imperial Pale Ale' }),
  ];
}

describe('CategoriesStepComponent', () => {
  let fakeCatalogApi: { getStyles: jest.Mock };
  let fakeCompetitionsApi: { getCategories: jest.Mock; setCategories: jest.Mock };

  beforeEach(() => {
    fakeCatalogApi = { getStyles: jest.fn() };
    fakeCompetitionsApi = { getCategories: jest.fn(), setCategories: jest.fn() };
    fakeCatalogApi.getStyles.mockReturnValue(of([]));
    fakeCompetitionsApi.getCategories.mockReturnValue(of(categoriesResponseFixture()));

    TestBed.configureTestingModule({
      providers: [
        { provide: CatalogApiService, useValue: fakeCatalogApi },
        { provide: CompetitionsApiService, useValue: fakeCompetitionsApi },
      ],
    });
  });

  function createComponent() {
    const fixture = TestBed.createComponent(CategoriesStepComponent);
    fixture.componentRef.setInput('competitionId', 'c1');
    fixture.detectChanges();
    return fixture;
  }

  function buttonWithText(root: Element, text: string): HTMLButtonElement {
    const buttons = [...root.querySelectorAll('button')] as HTMLButtonElement[];
    const match = buttons.find((button) => button.textContent?.trim() === text);
    if (!match) {
      throw new Error(`No button with text "${text}" found`);
    }
    return match;
  }

  // The shared three-zone bar (bp-step-actions) — Atrás | the step's own action |
  // forward. Previously each step rendered its own two-slot bar and they had drifted apart.
  it('renders the shared bar: Atrás, its own centre action, and Siguiente', () => {
    const fixture = createComponent();

    const buttons = [...fixture.nativeElement.querySelectorAll('.step-actions button')].map(
      (button: HTMLButtonElement) => button.textContent?.trim(),
    );
    expect(buttons).toEqual(['Atrás', 'Guardar borrador', 'Siguiente']);
  });

  it('loads the BJCP catalog and existing categories on init', () => {
    fakeCatalogApi.getStyles.mockReturnValue(of([styleFixture()]));
    fakeCompetitionsApi.getCategories.mockReturnValue(
      of(
        categoriesResponseFixture({
          categories: [
            { id: 'cat-1', name: 'Estilos clásicos', displayOrder: 0, styleCodes: ['18A'] },
          ],
        }),
      ),
    );

    const fixture = createComponent();

    expect(fakeCatalogApi.getStyles).toHaveBeenCalled();
    expect(fakeCompetitionsApi.getCategories).toHaveBeenCalledWith('c1');
    expect(fixture.nativeElement.textContent).toContain('Estilos clásicos');
    expect(fixture.nativeElement.textContent).toContain('Pale American Ale');
    expect(fixture.nativeElement.textContent).toContain('Blonde Ale');
  });

  it('reflects a previously-assigned style as selected in its <select> on the very first render', () => {
    // Regression test: a native <select> bound via [value] on the host element can silently fail
    // to select the matching @for-generated <option> when that option doesn't exist in the DOM
    // yet at the moment Angular first applies the binding — and since the computed value never
    // changes afterward, Angular's dirty-check skips re-applying it, permanently leaving the
    // select stuck on its default option even though the underlying signal state is correct. Only
    // asserting on the component's signals/helpers (as the tests above do) doesn't catch this —
    // it must be asserted on the actual rendered <select>'s own value/selectedIndex.
    fakeCatalogApi.getStyles.mockReturnValue(of([styleFixture()]));
    fakeCompetitionsApi.getCategories.mockReturnValue(
      of(
        categoriesResponseFixture({
          categories: [
            { id: 'cat-1', name: 'Estilos clásicos', displayOrder: 0, styleCodes: ['18A'] },
          ],
        }),
      ),
    );

    const fixture = createComponent();

    const select = fixture.nativeElement.querySelector('.style-row__select') as HTMLSelectElement;
    expect(select.value).toBe('0');
    expect(select.selectedOptions[0].text).toBe('Estilos clásicos');
  });

  it('seeds a default "General" category when the competition has none yet', () => {
    const fixture = createComponent();

    expect(fixture.componentInstance['categories']()).toEqual([
      { id: null, name: 'General', displayOrder: 0, styleCodes: [] },
    ]);
  });

  it('adds and removes a category row', () => {
    const fixture = createComponent();

    fixture.componentInstance['addCategory']();
    fixture.detectChanges();
    expect(fixture.componentInstance['categories']().length).toBe(2);
    expect(fixture.componentInstance['categories']()[1]).toEqual({
      id: null,
      name: '',
      displayOrder: 1,
      styleCodes: [],
    });

    fixture.componentInstance['removeCategory'](1);
    fixture.detectChanges();
    expect(fixture.componentInstance['categories']()).toEqual([
      { id: null, name: 'General', displayOrder: 0, styleCodes: [] },
    ]);
  });

  it('never removes the last remaining category', () => {
    const fixture = createComponent();

    fixture.componentInstance['removeCategory'](0);
    fixture.detectChanges();

    expect(fixture.componentInstance['categories']().length).toBe(1);
  });

  it('toggles a category row into edit mode and back', () => {
    const fixture = createComponent();

    expect(fixture.nativeElement.querySelector('#category-name-0')).toBeFalsy();

    fixture.componentInstance['startEditing'](0);
    fixture.detectChanges();
    expect(fixture.nativeElement.querySelector('#category-name-0')).toBeTruthy();

    fixture.componentInstance['stopEditing']();
    fixture.detectChanges();
    expect(fixture.nativeElement.querySelector('#category-name-0')).toBeFalsy();
  });

  it("gives each row's Editar/Eliminar buttons an accessible name that distinguishes them from every other row", () => {
    // Regression test: `[attr.aria-label]` bound on the <bp-button> host element is inert — the
    // accessible name comes from the inner native <button>, which only picks it up via bp-button's
    // own `ariaLabel` input. Without this, every row's buttons are indistinguishable "Editar"/
    // "Eliminar" to assistive tech (WCAG 2.1 AA, Principle VIII) — axe's core ruleset doesn't flag
    // duplicate accessible names, so only an explicit assertion on the rendered attribute catches it.
    fakeCompetitionsApi.getCategories.mockReturnValue(
      of(
        categoriesResponseFixture({
          categories: [
            { id: 'cat-1', name: 'A', displayOrder: 0, styleCodes: [] },
            { id: 'cat-2', name: 'B', displayOrder: 1, styleCodes: [] },
          ],
        }),
      ),
    );
    const fixture = createComponent();

    const editButtons = fixture.nativeElement.querySelectorAll('button[aria-label^="Editar "]');
    expect(editButtons.length).toBe(2);
    expect(editButtons[0].getAttribute('aria-label')).not.toBe(
      editButtons[1].getAttribute('aria-label'),
    );

    const removeButtons = fixture.nativeElement.querySelectorAll('button[aria-label^="Eliminar "]');
    expect(removeButtons.length).toBe(2);
    expect(removeButtons[0].getAttribute('aria-label')).not.toBe(
      removeButtons[1].getAttribute('aria-label'),
    );
  });

  it('assigning a style to a category removes it from any previously-assigned category', () => {
    fakeCatalogApi.getStyles.mockReturnValue(of([styleFixture()]));
    fakeCompetitionsApi.getCategories.mockReturnValue(
      of(
        categoriesResponseFixture({
          categories: [
            { id: 'cat-1', name: 'A', displayOrder: 0, styleCodes: ['18A'] },
            { id: 'cat-2', name: 'B', displayOrder: 1, styleCodes: [] },
          ],
        }),
      ),
    );
    const fixture = createComponent();

    fixture.componentInstance['onAssignStyle']('18A', '1');
    fixture.detectChanges();

    const rows = fixture.componentInstance['categories']();
    expect(rows[0].styleCodes).toEqual([]);
    expect(rows[1].styleCodes).toEqual(['18A']);
  });

  it('unassigns a style back to "Sin asignar"', () => {
    fakeCatalogApi.getStyles.mockReturnValue(of([styleFixture()]));
    fakeCompetitionsApi.getCategories.mockReturnValue(
      of(
        categoriesResponseFixture({
          categories: [{ id: 'cat-1', name: 'A', displayOrder: 0, styleCodes: ['18A'] }],
        }),
      ),
    );
    const fixture = createComponent();

    fixture.componentInstance['onAssignStyle']('18A', '');
    fixture.detectChanges();

    expect(fixture.componentInstance['categories']()[0].styleCodes).toEqual([]);
  });

  it('renders one bulk-assign select per BJCP group, not one per style', () => {
    fakeCatalogApi.getStyles.mockReturnValue(of(groupStyleFixtures()));
    const fixture = createComponent();

    const bulkSelects = fixture.nativeElement.querySelectorAll('.style-group__bulk-select');
    expect(bulkSelects.length).toBe(1);
  });

  // Restored from main, where it was dropped in the merge conflict resolution: the only coverage
  // of the group-header disclosure widget, whose aria-expanded/hidden pairing is a11y-relevant.
  it('expands and collapses a single group from its header toggle', () => {
    fakeCatalogApi.getStyles.mockReturnValue(of(groupStyleFixtures()));
    const fixture = createComponent();

    const toggle = fixture.nativeElement.querySelector('.style-group__toggle') as HTMLButtonElement;
    expect(toggle.getAttribute('aria-expanded')).toBe('false');

    toggle.click();
    fixture.detectChanges();
    expect(toggle.getAttribute('aria-expanded')).toBe('true');
    expect((fixture.nativeElement.querySelector('.style-group__rows') as HTMLElement).hidden).toBe(
      false,
    );

    toggle.click();
    fixture.detectChanges();
    expect(toggle.getAttribute('aria-expanded')).toBe('false');
  });

  it('bulk-assigns every style in a BJCP group to the chosen category', () => {
    fakeCatalogApi.getStyles.mockReturnValue(of(groupStyleFixtures()));
    fakeCompetitionsApi.getCategories.mockReturnValue(
      of(
        categoriesResponseFixture({
          categories: [
            { id: 'cat-1', name: 'A', displayOrder: 0, styleCodes: [] },
            { id: 'cat-2', name: 'B', displayOrder: 1, styleCodes: [] },
          ],
        }),
      ),
    );
    const fixture = createComponent();

    fixture.componentInstance['onBulkAssignGroup'](
      fixture.componentInstance['groupedCatalog']()[0],
      '1',
    );
    fixture.detectChanges();

    const rows = fixture.componentInstance['categories']();
    expect(rows[0].styleCodes).toEqual([]);
    expect(rows[1].styleCodes).toEqual(['18A', '18B', '18C']);
    expect(fixture.componentInstance['styleSelectValue']('18A')).toBe('1');
    expect(fixture.componentInstance['styleSelectValue']('18B')).toBe('1');
    expect(fixture.componentInstance['styleSelectValue']('18C')).toBe('1');
  });

  it('overwrites individual per-style assignments when bulk-assigning the whole group', () => {
    fakeCatalogApi.getStyles.mockReturnValue(of(groupStyleFixtures()));
    fakeCompetitionsApi.getCategories.mockReturnValue(
      of(
        categoriesResponseFixture({
          categories: [
            { id: 'cat-1', name: 'A', displayOrder: 0, styleCodes: [] },
            { id: 'cat-2', name: 'B', displayOrder: 1, styleCodes: ['18B'] },
          ],
        }),
      ),
    );
    const fixture = createComponent();

    fixture.componentInstance['onBulkAssignGroup'](
      fixture.componentInstance['groupedCatalog']()[0],
      '0',
    );
    fixture.detectChanges();

    const rows = fixture.componentInstance['categories']();
    expect(rows[0].styleCodes).toEqual(['18A', '18B', '18C']);
    expect(rows[1].styleCodes).toEqual([]);
  });

  it('clears the assignment for every style in the group when "Sin asignar" is chosen in bulk', () => {
    fakeCatalogApi.getStyles.mockReturnValue(of(groupStyleFixtures()));
    fakeCompetitionsApi.getCategories.mockReturnValue(
      of(
        categoriesResponseFixture({
          categories: [
            { id: 'cat-1', name: 'A', displayOrder: 0, styleCodes: ['18A'] },
            { id: 'cat-2', name: 'B', displayOrder: 1, styleCodes: ['18B', '18C'] },
          ],
        }),
      ),
    );
    const fixture = createComponent();

    fixture.componentInstance['onBulkAssignGroup'](
      fixture.componentInstance['groupedCatalog']()[0],
      'unassign',
    );
    fixture.detectChanges();

    const rows = fixture.componentInstance['categories']();
    expect(rows[0].styleCodes).toEqual([]);
    expect(rows[1].styleCodes).toEqual([]);
  });

  it('keeps the bulk-assign select on the category it just assigned the whole group to', () => {
    // The group select is the group's own at-a-glance state, not a fire-and-reset action menu:
    // assigning the whole group must leave it reading that category, so the organizer can see a
    // group's assignment from the collapsed header without expanding it.
    fakeCatalogApi.getStyles.mockReturnValue(of(groupStyleFixtures()));
    fakeCompetitionsApi.getCategories.mockReturnValue(
      of(
        categoriesResponseFixture({
          categories: [{ id: 'cat-1', name: 'A', displayOrder: 0, styleCodes: [] }],
        }),
      ),
    );
    const fixture = createComponent();

    const bulkSelect = fixture.nativeElement.querySelector(
      '.style-group__bulk-select',
    ) as HTMLSelectElement;
    bulkSelect.value = '0';
    bulkSelect.dispatchEvent(new Event('change'));
    fixture.detectChanges();

    expect(fixture.componentInstance['categories']()[0].styleCodes).toEqual(['18A', '18B', '18C']);
    expect(bulkSelect.value).toBe('0');
    expect(bulkSelect.selectedOptions[0].text.trim()).toBe('A');
  });

  it('shows the bulk-assign select as "Varias categorías" when a group is only partly assigned', () => {
    fakeCatalogApi.getStyles.mockReturnValue(of(groupStyleFixtures()));
    fakeCompetitionsApi.getCategories.mockReturnValue(
      of(
        categoriesResponseFixture({
          categories: [{ id: 'cat-1', name: 'A', displayOrder: 0, styleCodes: ['18A'] }],
        }),
      ),
    );
    const fixture = createComponent();

    const bulkSelect = fixture.nativeElement.querySelector(
      '.style-group__bulk-select',
    ) as HTMLSelectElement;
    expect(bulkSelect.value).toBe('mixed');
    expect(fixture.componentInstance['categories']()[0].styleCodes).toEqual(['18A']);
  });

  it('clears the whole group when the bulk-assign select is set back to "Sin asignar"', () => {
    fakeCatalogApi.getStyles.mockReturnValue(of(groupStyleFixtures()));
    fakeCompetitionsApi.getCategories.mockReturnValue(
      of(
        categoriesResponseFixture({
          categories: [
            { id: 'cat-1', name: 'A', displayOrder: 0, styleCodes: ['18A', '18B', '18C'] },
          ],
        }),
      ),
    );
    const fixture = createComponent();

    const bulkSelect = fixture.nativeElement.querySelector(
      '.style-group__bulk-select',
    ) as HTMLSelectElement;
    bulkSelect.value = '';
    bulkSelect.dispatchEvent(new Event('change'));
    fixture.detectChanges();

    expect(fixture.componentInstance['categories']()[0].styleCodes).toEqual([]);
  });

  it('assigns a whole group from the collapsed header, without expanding it', () => {
    fakeCatalogApi.getStyles.mockReturnValue(of(groupStyleFixtures()));
    const fixture = createComponent();

    const rows = fixture.nativeElement.querySelector('.style-group__rows') as HTMLElement;
    expect(rows.hidden).toBe(true);

    const bulkSelect = fixture.nativeElement.querySelector(
      '.style-group__bulk-select',
    ) as HTMLSelectElement;
    bulkSelect.value = '0';
    bulkSelect.dispatchEvent(new Event('change'));
    fixture.detectChanges();

    expect(fixture.componentInstance['categories']()[0].styleCodes).toEqual(['18A', '18B', '18C']);
    expect((fixture.nativeElement.querySelector('.style-group__rows') as HTMLElement).hidden).toBe(
      true,
    );
  });

  // "Siguiente" is never disabled here: with nothing assigned there is no payload worth sending,
  // so it advances without saving and the stepper marker stays amber. Only "Guardar borrador",
  // which leaves the wizard, requires something to persist.
  it('advances without saving while no category has a style yet', () => {
    fakeCatalogApi.getStyles.mockReturnValue(of([styleFixture()]));
    fakeCompetitionsApi.getCategories.mockReturnValue(
      of(
        categoriesResponseFixture({
          categories: [{ id: 'cat-1', name: 'A', displayOrder: 0, styleCodes: [] }],
        }),
      ),
    );
    const fixture = createComponent();
    const emitted: void[] = [];
    fixture.componentInstance.saved.subscribe(() => emitted.push(undefined));

    const finishButton = fixture.nativeElement.querySelector(
      '.step-actions__zone--end button',
    ) as HTMLButtonElement;
    expect(finishButton.textContent?.trim()).toBe('Siguiente');
    expect(finishButton.disabled).toBe(false);

    finishButton.click();

    expect(fakeCompetitionsApi.setCategories).not.toHaveBeenCalled();
    expect(emitted.length).toBe(1);
  });

  it('calls setCategories with the right payload and emits saved on success once at least one category has at least one style', () => {
    fakeCatalogApi.getStyles.mockReturnValue(of([styleFixture()]));
    fakeCompetitionsApi.getCategories.mockReturnValue(
      of(
        categoriesResponseFixture({
          categories: [
            { id: 'cat-1', name: 'Estilos clásicos', displayOrder: 0, styleCodes: ['18A'] },
          ],
        }),
      ),
    );
    fakeCompetitionsApi.setCategories.mockReturnValue(
      of(
        categoriesResponseFixture({
          categories: [
            { id: 'cat-1', name: 'Estilos clásicos', displayOrder: 0, styleCodes: ['18A'] },
          ],
        }),
      ),
    );
    const fixture = createComponent();
    const emitted: void[] = [];
    fixture.componentInstance.saved.subscribe(() => emitted.push(undefined));

    const navigateSpy = jest.spyOn(TestBed.inject(Router), 'navigateByUrl');

    fixture.componentInstance['onFinish']();

    expect(fakeCompetitionsApi.setCategories).toHaveBeenCalledWith('c1', [
      { name: 'Estilos clásicos', displayOrder: 0, styleCodes: ['18A'] },
    ]);
    expect(emitted.length).toBe(1);
    expect(navigateSpy).not.toHaveBeenCalled();
  });

  // The save-or-discard dialog moved to the wizard shell, which owns "Volver al listado"
  // for all six steps. "Guardar borrador" is now a first-class action in the shared bar.
  it('saves and navigates to the organizer dashboard on "Guardar borrador"', () => {
    fakeCatalogApi.getStyles.mockReturnValue(of([styleFixture()]));
    const assigned = categoriesResponseFixture({
      categories: [{ id: 'cat-1', name: 'Estilos clásicos', displayOrder: 0, styleCodes: ['18A'] }],
    });
    fakeCompetitionsApi.getCategories.mockReturnValue(of(assigned));
    fakeCompetitionsApi.setCategories.mockReturnValue(of(assigned));
    const fixture = createComponent();
    const router = TestBed.inject(Router);
    const navigateSpy = jest.spyOn(router, 'navigateByUrl');

    buttonWithText(fixture.nativeElement, 'Guardar borrador').click();

    expect(fakeCompetitionsApi.setCategories).toHaveBeenCalled();
    expect(navigateSpy).toHaveBeenCalledWith('/organizer/dashboard');
  });

  it('disables "Guardar borrador" while canFinish() is false', () => {
    fakeCatalogApi.getStyles.mockReturnValue(of([styleFixture()]));
    fakeCompetitionsApi.getCategories.mockReturnValue(
      of(
        categoriesResponseFixture({
          categories: [{ id: 'cat-1', name: 'A', displayOrder: 0, styleCodes: [] }],
        }),
      ),
    );
    const fixture = createComponent();

    const saveButton = fixture.nativeElement.querySelector(
      '.step-actions__zone--center button',
    ) as HTMLButtonElement;
    expect(saveButton.textContent?.trim()).toBe('Guardar borrador');
    expect(saveButton.disabled).toBe(true);
  });

  it('emits dirtyChange(false) right after the initial load completes', () => {
    const fixture = TestBed.createComponent(CategoriesStepComponent);
    const emitted: boolean[] = [];
    fixture.componentInstance.dirtyChange.subscribe((value) => emitted.push(value));
    fixture.componentRef.setInput('competitionId', 'c1');
    fixture.detectChanges();

    expect(emitted).toEqual([false]);
  });

  it('emits dirtyChange(true) once the organizer mutates the categories, and does not revert to false', () => {
    const fixture = createComponent();
    const emitted: boolean[] = [];
    fixture.componentInstance.dirtyChange.subscribe((value) => emitted.push(value));

    fixture.componentInstance['addCategory']();
    fixture.detectChanges();

    expect(emitted).toEqual([true]);
  });

  it('emits dirtyChange(true) after renaming a category', () => {
    const fixture = createComponent();
    const emitted: boolean[] = [];
    fixture.componentInstance.dirtyChange.subscribe((value) => emitted.push(value));

    fixture.componentInstance['updateCategoryName'](0, 'Renamed');
    fixture.detectChanges();

    expect(emitted).toEqual([true]);
  });

  it('emits back when the "Atrás" button is clicked', () => {
    const fixture = createComponent();
    const emitted: void[] = [];
    fixture.componentInstance.back.subscribe(() => emitted.push(undefined));

    const buttons = Array.from(
      fixture.nativeElement.querySelectorAll('button'),
    ) as HTMLButtonElement[];
    const backButton = buttons.find((button) => button.textContent?.trim() === 'Atrás');
    backButton?.click();

    expect(emitted.length).toBe(1);
  });

  // FR-061 / Session 2026-09-19 clarification: read-only wizard once InEvaluation/Finalized.
  describe('readOnly', () => {
    function createReadOnlyComponent() {
      const fixture = TestBed.createComponent(CategoriesStepComponent);
      fixture.componentRef.setInput('competitionId', 'c1');
      fixture.componentRef.setInput('readOnly', true);
      fixture.detectChanges();
      return fixture;
    }

    it('still shows categories and their assigned styles', () => {
      fakeCatalogApi.getStyles.mockReturnValue(of([styleFixture()]));
      fakeCompetitionsApi.getCategories.mockReturnValue(
        of(
          categoriesResponseFixture({
            categories: [
              { id: 'cat-1', name: 'Estilos clásicos', displayOrder: 0, styleCodes: ['18A'] },
            ],
          }),
        ),
      );

      const fixture = createReadOnlyComponent();

      expect(fixture.nativeElement.textContent).toContain('Estilos clásicos');
      expect(fixture.nativeElement.textContent).toContain('Blonde Ale');
    });

    it('hides "+ Añadir categoría", "Editar", "Eliminar" and "Guardar borrador"', () => {
      fakeCompetitionsApi.getCategories.mockReturnValue(
        of(
          categoriesResponseFixture({
            categories: [{ id: 'cat-1', name: 'A', displayOrder: 0, styleCodes: ['18A'] }],
          }),
        ),
      );
      const fixture = createReadOnlyComponent();

      const texts = [...fixture.nativeElement.querySelectorAll('button')].map(
        (button: HTMLButtonElement) => button.textContent?.trim(),
      );
      expect(texts).not.toContain('+ Añadir categoría');
      expect(texts).not.toContain('Editar');
      expect(texts).not.toContain('Eliminar');
      expect(texts).not.toContain('Guardar borrador');
    });

    it('disables the per-style and bulk-assign selects', () => {
      fakeCatalogApi.getStyles.mockReturnValue(of([styleFixture()]));
      const fixture = createReadOnlyComponent();

      const bulkSelect = fixture.nativeElement.querySelector(
        '.style-group__bulk-select',
      ) as HTMLSelectElement;
      const rowSelect = fixture.nativeElement.querySelector(
        '.style-row__select',
      ) as HTMLSelectElement;
      expect(bulkSelect.disabled).toBe(true);
      expect(rowSelect.disabled).toBe(true);
    });

    it('advances via "Siguiente" without calling setCategories, even with nothing assigned', () => {
      const fixture = createReadOnlyComponent();
      const emitted: void[] = [];
      fixture.componentInstance.saved.subscribe(() => emitted.push(undefined));

      fixture.componentInstance['onFinish']();

      expect(fakeCompetitionsApi.setCategories).not.toHaveBeenCalled();
      expect(emitted.length).toBe(1);
    });
  });

  it('keeps "+ Añadir categoría" and "Guardar borrador" visible when readOnly is false (default)', () => {
    const fixture = createComponent();

    const texts = [...fixture.nativeElement.querySelectorAll('button')].map(
      (button: HTMLButtonElement) => button.textContent?.trim(),
    );
    expect(texts).toContain('+ Añadir categoría');
    expect(texts).toContain('Guardar borrador');
  });

  it('says what to check when the API rejects the categories (FR-378)', () => {
    fakeCatalogApi.getStyles.mockReturnValue(of([styleFixture()]));
    fakeCompetitionsApi.getCategories.mockReturnValue(
      of(
        categoriesResponseFixture({
          categories: [{ id: 'cat-1', name: 'A', displayOrder: 0, styleCodes: ['18A'] }],
        }),
      ),
    );
    fakeCompetitionsApi.setCategories.mockReturnValue(
      throwError(
        () =>
          new ApiError({
            status: 400,
            title: 'Validation failed',
            urn: 'urn:birrapoint:validation',
            errors: { 'categories[0].name': ['Category names must be unique.'] },
          }),
      ),
    );
    const fixture = createComponent();

    buttonWithText(fixture.nativeElement, 'Siguiente').click();
    fixture.detectChanges();

    const alert = fixture.nativeElement.querySelector('[role="alert"]') as HTMLElement;
    expect(alert.textContent).toContain('Revisa las categorías');
    expect(alert.textContent).not.toContain('unique');
  });

  it('names the categories whose registered beers would be lost (FR-250)', () => {
    fakeCatalogApi.getStyles.mockReturnValue(of([styleFixture()]));
    fakeCompetitionsApi.getCategories.mockReturnValue(
      of(
        categoriesResponseFixture({
          categories: [{ id: 'cat-1', name: 'A', displayOrder: 0, styleCodes: ['18A'] }],
        }),
      ),
    );
    fakeCompetitionsApi.setCategories.mockReturnValue(
      throwError(
        () =>
          new ApiError({
            status: 409,
            title: 'Category in use',
            urn: 'urn:birrapoint:category-in-use',
            extensions: { categories: ['Lagers', 'IPAs'] },
          }),
      ),
    );
    const fixture = createComponent();

    buttonWithText(fixture.nativeElement, 'Siguiente').click();
    fixture.detectChanges();

    const alert = fixture.nativeElement.querySelector('[role="alert"]') as HTMLElement;
    expect(alert.textContent).toContain('tienen cervezas inscritas');
    expect(alert.textContent).toContain('Lagers, IPAs');
  });
});
