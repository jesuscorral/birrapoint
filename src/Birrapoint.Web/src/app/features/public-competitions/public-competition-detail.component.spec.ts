import { TestBed } from '@angular/core/testing';
import { ActivatedRoute, convertToParamMap, provideRouter } from '@angular/router';
import { of, throwError } from 'rxjs';

import { ApiError } from '../../core/api/api-error';
import { SignUpPathService } from '../../core/auth/signup-path.service';
import { PublicCompetitionDetailComponent } from './public-competition-detail.component';
import { PublicCompetitionsApiService } from '../../core/api/public-competitions-api.service';
import type { PublicCompetitionDetail } from '../../core/api/public-competitions-api.service';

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
    pricePerBeerCents: null,
    ...overrides,
  };
}

const JUDGE = 'Inscribirme como juez';
const BEERS = 'Inscribir cervezas';

describe('PublicCompetitionDetailComponent', () => {
  let api: { getBySlug: jest.Mock };
  let signUp: { start: jest.Mock };

  beforeEach(() => {
    api = { getBySlug: jest.fn().mockReturnValue(of(competition())) };
    signUp = { start: jest.fn() };
    TestBed.configureTestingModule({
      providers: [
        { provide: PublicCompetitionsApiService, useValue: api },
        { provide: SignUpPathService, useValue: signUp },
        provideRouter([]),
        {
          provide: ActivatedRoute,
          useValue: { snapshot: { paramMap: convertToParamMap({ slug: 'copa-dorada' }) } },
        },
      ],
    });
  });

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

  it.each([
    [JUDGE, 'judge'],
    [BEERS, 'brewer'],
  ])('"%s" starts the %s sign-up path of this competition (FR-194)', (label, intent) => {
    const fixture = render();

    press(fixture, label);

    expect(signUp.start).toHaveBeenCalledWith({ intent, competition: 'copa-dorada' });
  });

  it.each([
    [850, '8,50 €'],
    [null, 'Gratis'],
  ])('shows the price per beer: %p (FR-292)', (pricePerBeerCents, shown) => {
    api.getBySlug.mockReturnValue(of(competition({ pricePerBeerCents })));

    expect(textOf(render().nativeElement as HTMLElement)).toContain(`Precio por cerveza${shown}`);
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
