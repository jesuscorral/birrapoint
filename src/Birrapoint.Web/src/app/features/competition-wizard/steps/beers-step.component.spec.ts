import { TestBed } from '@angular/core/testing';
import type { ComponentFixture } from '@angular/core/testing';
import { of, throwError } from 'rxjs';

import type { CompetitionState } from '../../../core/api/competitions-api.service';
import { EntriesApiService } from '../../../core/api/entries-api.service';
import type { Registration } from '../../../core/api/entries-api.service';
import { BeersStepComponent } from './beers-step.component';

const LINK = `${window.location.origin}/concursos/golden-ale-cup`;

const BEER: Registration = {
  id: 'e1',
  blindCode: 'K7Q2',
  brewerName: 'Ana Gómez',
  brewerEmail: 'ana@brew.example',
  beerName: 'Lúpulo Feroz',
  categoryName: 'Lupuladas',
  styleCode: '21A',
  styleName: 'American IPA',
  status: 'Registered',
  paymentStatus: 'Free',
};

describe('BeersStepComponent', () => {
  let getRegistrations: jest.Mock;
  let fixture: ComponentFixture<BeersStepComponent>;
  let element: HTMLElement;
  let statuses: string[];

  beforeEach(() => {
    getRegistrations = jest.fn().mockReturnValue(of([]));
    TestBed.configureTestingModule({
      providers: [{ provide: EntriesApiService, useValue: { getRegistrations } }],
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

  it('shows the public link and every beer, counting the registered ones, and no file upload (US77, US79)', () => {
    getRegistrations.mockReturnValue(
      of([BEER, { ...BEER, id: 'e2', blindCode: 'M3X9', status: 'Withdrawn' }]),
    );
    render('Active');

    expect(link()?.textContent?.trim()).toBe(LINK);
    expect(button('Copiar enlace')).toBeTruthy();
    expect(element.querySelector('h2#beers-title')?.textContent).toContain('(1)');
    expect(element.querySelectorAll('tbody tr')).toHaveLength(2);
    expect(element.querySelector('input[type="file"]')).toBeNull();
    expect(statuses.at(-1)).toBe('complete');
  });

  it('is not complete with no registered beer, although others are listed (FR-341)', () => {
    getRegistrations.mockReturnValue(of([{ ...BEER, status: 'PendingPayment' }]));
    render('Active');

    expect(element.querySelector('h2#beers-title')?.textContent).toContain('(0)');
    expect(element.textContent).toContain('K7Q2');
    expect(statuses.at(-1)).toBe('partial');
  });

  it('explains in a draft that brewers can register once it is published, and lets the organizer go on', () => {
    render('Draft');
    const next = jest.fn();
    fixture.componentInstance.saved.subscribe(next);

    expect(element.textContent).toContain('cuando publiques la competición');
    expect(button('Copiar enlace')).toBeUndefined();
    expect(element.textContent).toContain('Todavía no hay cervezas inscritas');
    expect(button('Descargar todas en Excel')).toBeUndefined();
    expect(statuses.at(-1)).toBe('partial');
    button('Siguiente')!.click();

    expect(next).toHaveBeenCalled();
  });

  it.each(['InEvaluation', 'Finalized'] as const)(
    'keeps the list without the link in %s',
    (state) => {
      getRegistrations.mockReturnValue(of([BEER]));
      render(state);

      expect(link()).toBeNull();
      expect(element.textContent).toContain('K7Q2');
    },
  );

  it('tells a failed load apart from an empty list and can try again (FR-332)', () => {
    getRegistrations.mockReturnValueOnce(throwError(() => new Error('offline')));
    render('Active');

    expect(element.querySelector('[role="alert"]')?.textContent).toContain(
      'No se han podido cargar las cervezas',
    );
    expect(element.textContent).not.toContain('Todavía no hay cervezas');
    expect(statuses.at(-1)).not.toBe('complete');

    getRegistrations.mockReturnValue(of([BEER]));
    button('Reintentar')!.click();
    fixture.detectChanges();

    expect(element.textContent).toContain('K7Q2');
    expect(element.querySelector('[role="alert"]')?.textContent?.trim() ?? '').toBe('');
  });
});
