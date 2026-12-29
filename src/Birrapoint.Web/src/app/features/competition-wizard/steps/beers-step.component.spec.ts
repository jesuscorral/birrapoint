import { TestBed } from '@angular/core/testing';
import type { ComponentFixture } from '@angular/core/testing';
import { of, throwError } from 'rxjs';

import type { CompetitionState } from '../../../core/api/competitions-api.service';
import { EntriesApiService } from '../../../core/api/entries-api.service';
import type { EntryListItem } from '../../../core/api/entries-api.service';
import { BeersStepComponent } from './beers-step.component';

const LINK = `${window.location.origin}/concursos/golden-ale-cup`;

const BEER: EntryListItem = {
  id: 'e1',
  blindCode: 'K7Q2',
  styleCode: '21A',
  styleName: 'American IPA',
  abvPercent: 6.2,
  abvLow: null,
  abvHigh: null,
  beerName: 'Lúpulo Feroz',
  notValidForBos: false,
  tastingTableId: null,
  tastingTableName: null,
  competitionCategoryName: 'Lupuladas',
  bjcpCategoryNumber: '21',
  bjcpCategoryName: 'IPA',
};

describe('BeersStepComponent', () => {
  let getEntries: jest.Mock;
  let fixture: ComponentFixture<BeersStepComponent>;
  let element: HTMLElement;
  let statuses: string[];

  beforeEach(() => {
    getEntries = jest.fn().mockReturnValue(of([]));
    TestBed.configureTestingModule({
      providers: [{ provide: EntriesApiService, useValue: { getEntries } }],
    });
  });

  function render(state: CompetitionState) {
    fixture = TestBed.createComponent(BeersStepComponent);
    fixture.componentRef.setInput('competitionId', 'c1');
    fixture.componentRef.setInput('state', state);
    fixture.componentRef.setInput('slug', state === 'Draft' ? null : 'golden-ale-cup');
    statuses = [];
    fixture.componentInstance.statusChange.subscribe((status) => statuses.push(status));
    element = fixture.nativeElement as HTMLElement;
    fixture.detectChanges();
  }

  const button = (label: string) =>
    [...element.querySelectorAll('button')].find((b) => b.textContent?.trim() === label);
  const link = () =>
    element.querySelector<HTMLAnchorElement>('a[href="/concursos/golden-ale-cup"]');

  it('shows the public link and every registered beer with the total, and no file upload (US77)', () => {
    getEntries.mockReturnValue(of([BEER, { ...BEER, id: 'e2', blindCode: 'M3X9' }]));
    render('Active');

    expect(link()?.textContent?.trim()).toBe(LINK);
    expect(button('Copiar enlace')).toBeTruthy();
    expect(element.querySelector('h2#beers-title')?.textContent).toContain('(2)');
    const cells = [...element.querySelectorAll('tbody tr')[0].children].map((c) =>
      c.textContent?.trim(),
    );
    expect(cells).toEqual(['K7Q2', 'Lúpulo Feroz', 'Lupuladas', '21A — American IPA']);
    expect(element.querySelector('input[type="file"]')).toBeNull();
    expect(statuses.at(-1)).toBe('complete');
  });

  it('explains in a draft that brewers can register once it is published, and lets the organizer go on', () => {
    render('Draft');
    const next = jest.fn();
    fixture.componentInstance.saved.subscribe(next);

    expect(element.textContent).toContain('cuando publiques la competición');
    expect(button('Copiar enlace')).toBeUndefined();
    expect(element.textContent).toContain('Todavía no hay cervezas inscritas');
    expect(statuses.at(-1)).toBe('partial');
    button('Siguiente')!.click();

    expect(next).toHaveBeenCalled();
  });

  it.each(['InEvaluation', 'Finalized'] as const)(
    'keeps the list without the link in %s',
    (state) => {
      getEntries.mockReturnValue(of([BEER]));
      render(state);

      expect(link()).toBeNull();
      expect(element.textContent).toContain('K7Q2');
    },
  );

  it('tells a failed load apart from an empty list and can try again (FR-332)', () => {
    getEntries.mockReturnValueOnce(throwError(() => new Error('offline')));
    render('Active');

    expect(element.querySelector('[role="alert"]')?.textContent).toContain(
      'No se han podido cargar las cervezas',
    );
    expect(element.textContent).not.toContain('Todavía no hay cervezas');
    expect(statuses.at(-1)).not.toBe('complete');

    getEntries.mockReturnValue(of([BEER]));
    button('Reintentar')!.click();
    fixture.detectChanges();

    expect(element.textContent).toContain('K7Q2');
    expect(element.querySelector('[role="alert"]')?.textContent?.trim() ?? '').toBe('');
  });
});
