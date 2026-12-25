import { TestBed } from '@angular/core/testing';
import { ActivatedRoute, convertToParamMap, provideRouter } from '@angular/router';
import Keycloak from 'keycloak-js';
import { of, throwError } from 'rxjs';

import { ApiError } from '../../core/api/api-error';
import { PublicCompetitionDetailComponent } from './public-competition-detail.component';
import { PublicCompetitionsApiService } from './public-competitions-api.service';
import type { PublicCompetitionDetail } from './public-competitions-api.service';

function competition(overrides: Partial<PublicCompetitionDetail> = {}): PublicCompetitionDetail {
  return {
    slug: 'copa-dorada',
    name: 'Copa Dorada',
    venue: 'Sevilla',
    startDate: '2027-03-06',
    endDate: '2027-03-07',
    logoUrl: null,
    registrationStart: '2027-01-01',
    registrationEnd: '2027-01-31',
    registrationState: 'Open',
    description: 'Cata a ciegas <b>anual</b>',
    categories: [{ name: 'Lupuladas', styles: [{ code: '21A', name: 'American IPA' }] }],
    entryLimit: 120,
    ...overrides,
  };
}

const JUDGE = 'Inscribirme como juez';
const BEERS = 'Inscribir cervezas';
const SOON = 'La inscripción en línea estará disponible pronto.';

describe('PublicCompetitionDetailComponent', () => {
  let api: { getBySlug: jest.Mock };
  let keycloak: { login: jest.Mock; register: jest.Mock };

  beforeEach(() => {
    api = { getBySlug: jest.fn().mockReturnValue(of(competition())) };
    keycloak = { login: jest.fn(), register: jest.fn() };
    TestBed.configureTestingModule({
      providers: [
        { provide: PublicCompetitionsApiService, useValue: api },
        { provide: Keycloak, useValue: keycloak },
        provideRouter([]),
        {
          provide: ActivatedRoute,
          useValue: { snapshot: { paramMap: convertToParamMap({ slug: 'copa-dorada' }) } },
        },
      ],
    });
  });

  afterEach(() => jest.useRealTimers());

  function render() {
    const fixture = TestBed.createComponent(PublicCompetitionDetailComponent);
    fixture.detectChanges();
    return fixture;
  }

  function press(fixture: ReturnType<typeof render>, label: string): void {
    Array.from((fixture.nativeElement as HTMLElement).querySelectorAll('button'))
      .find((button) => button.textContent?.trim() === label)!
      .click();
    fixture.detectChanges();
  }

  function runTimers(fixture: ReturnType<typeof render>): void {
    jest.runOnlyPendingTimers();
    fixture.detectChanges();
  }

  const textOf = (element: Element) => element.textContent?.replace(/\s+/g, ' ') ?? '';
  const buttonTexts = (element: Element) =>
    Array.from(element.querySelectorAll('button')).map((button) => button.textContent?.trim());

  it('shows the description as plain text, the categories with styles and the limit (FR-188)', () => {
    const element = render().nativeElement as HTMLElement;

    expect(api.getBySlug).toHaveBeenCalledWith('copa-dorada');
    const text = textOf(element);
    expect(element.querySelector('h1')?.textContent).toContain('Copa Dorada');
    expect(text).toContain('Cata a ciegas <b>anual</b>');
    expect(text).toContain('Lupuladas');
    expect(text).toContain('21A');
    expect(text).toContain('American IPA');
    expect(text).toContain('120');
  });

  it.each(['Open', 'Full', 'Upcoming', 'Closed'] as const)(
    'shows both ends of the registration window while %s (FR-188)',
    (registrationState) => {
      api.getBySlug.mockReturnValue(of(competition({ registrationState })));

      const element = render().nativeElement as HTMLElement;

      const term = Array.from(element.querySelectorAll('dt')).find(
        (dt) => dt.textContent?.trim() === 'Plazo de inscripción',
      );
      const value = term?.nextElementSibling;
      expect(value?.textContent?.trim()).toBe('1 de enero de 2027 – 31 de enero de 2027');
    },
  );

  it.each([
    ['Open', [JUDGE, BEERS]],
    ['Full', [JUDGE]],
    ['Upcoming', []],
    ['Closed', []],
  ] as const)('offers the right actions while %s (FR-194)', (registrationState, actions) => {
    api.getBySlug.mockReturnValue(of(competition({ registrationState })));

    expect(buttonTexts(render().nativeElement)).toEqual(actions);
  });

  it.each([
    ['Upcoming', 'La inscripción se abre el 1 de enero de 2027.'],
    ['Closed', 'La inscripción está cerrada.'],
    ['Full', 'No se admiten más cervezas.'],
  ] as const)('explains the %s state', (registrationState, message) => {
    api.getBySlug.mockReturnValue(of(competition({ registrationState })));

    expect(textOf(render().nativeElement)).toContain(message);
  });

  it.each([JUDGE, BEERS])(
    '"%s" announces that it is coming soon without starting a sign-in (FR-194)',
    (label) => {
      jest.useFakeTimers();
      const fixture = render();
      const element = fixture.nativeElement as HTMLElement;
      const status = element.querySelector('[role="status"]')!;
      expect(status.textContent?.trim()).toBe('');

      press(fixture, label);
      runTimers(fixture);

      expect(status.textContent).toContain(SOON);
      expect(keycloak.login).not.toHaveBeenCalled();
      expect(keycloak.register).not.toHaveBeenCalled();
    },
  );

  it.each([JUDGE, BEERS])(
    'empties the live region and fills it again when "%s" follows an earlier press (FR-194)',
    (second) => {
      jest.useFakeTimers();
      const fixture = render();
      const status = (fixture.nativeElement as HTMLElement).querySelector('[role="status"]')!;
      press(fixture, JUDGE);
      runTimers(fixture);

      press(fixture, second);
      expect(status.textContent?.trim()).toBe('');
      runTimers(fixture);

      expect(status.textContent?.trim()).toBe(SOON);
    },
  );

  it('restarts the wait on a rapid second press', () => {
    jest.useFakeTimers();
    const fixture = render();
    const status = (fixture.nativeElement as HTMLElement).querySelector('[role="status"]')!;

    press(fixture, JUDGE);
    jest.advanceTimersByTime(60);
    press(fixture, BEERS);
    jest.advanceTimersByTime(60);
    fixture.detectChanges();
    expect(status.textContent?.trim()).toBe('');

    jest.advanceTimersByTime(40);
    fixture.detectChanges();
    expect(status.textContent?.trim()).toBe(SOON);
  });

  it('drops the pending announcement once destroyed', () => {
    jest.useFakeTimers();
    const fixture = render();
    const { notice } = fixture.componentInstance as unknown as { notice: () => string };

    press(fixture, JUDGE);
    fixture.destroy();
    jest.runOnlyPendingTimers();

    expect(notice()).toBe('');
  });

  it('shows "not found" for an unknown or unpublished slug', () => {
    api.getBySlug.mockReturnValue(
      throwError(() => new ApiError({ status: 404, title: 'Not Found', urn: null })),
    );

    const element = render().nativeElement as HTMLElement;

    expect(element.querySelector('h1')?.textContent).toContain('Concurso no encontrado');
    expect(element.querySelector('a[href="/concursos"]')).not.toBeNull();
  });

  it('shows an error and loads again on retry', () => {
    api.getBySlug.mockReturnValueOnce(
      throwError(() => new ApiError({ status: 0, title: 'x', urn: null })),
    );
    const fixture = render();
    const element = fixture.nativeElement as HTMLElement;
    expect(element.querySelector('[role="alert"]')?.textContent).toContain('No se ha podido');

    element.querySelector('button')!.click();
    fixture.detectChanges();

    expect(element.querySelector('h1')?.textContent).toContain('Copa Dorada');
  });
});
