import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { of, throwError } from 'rxjs';

import { ApiError } from '../../core/api/api-error';
import { PublicCompetitionListComponent } from './public-competition-list.component';
import { PublicCompetitionsApiService } from '../../core/api/public-competitions-api.service';
import type { PublicCompetitionSummary } from '../../core/api/public-competitions-api.service';

function competition(overrides: Partial<PublicCompetitionSummary> = {}): PublicCompetitionSummary {
  return {
    slug: 'copa-dorada',
    name: 'Copa Dorada',
    venue: 'Sevilla',
    startDate: '2027-03-06',
    endDate: '2027-03-07',
    logoUrl: 'https://example.test/logo.png',
    registrationStart: '2027-01-01',
    registrationEnd: '2027-01-31',
    registrationState: 'Open',
    ...overrides,
  };
}

describe('PublicCompetitionListComponent', () => {
  let api: { list: jest.Mock };

  beforeEach(() => {
    api = { list: jest.fn().mockReturnValue(of([competition()])) };
    TestBed.configureTestingModule({
      providers: [{ provide: PublicCompetitionsApiService, useValue: api }, provideRouter([])],
    });
  });

  function render() {
    const fixture = TestBed.createComponent(PublicCompetitionListComponent);
    fixture.detectChanges();
    return fixture;
  }

  const textOf = (element: Element) => element.textContent?.replace(/\s+/g, ' ') ?? '';

  it('shows each competition with venue, dates, registration window, state and logo (FR-187)', () => {
    const element = render().nativeElement as HTMLElement;

    expect(element.querySelector('a[href="/concursos/copa-dorada"]')?.textContent).toContain(
      'Copa Dorada',
    );
    const text = textOf(element);
    expect(text).toContain('Sevilla');
    expect(text).toContain('6 de marzo de 2027');
    expect(text).toContain('1 de enero de 2027');
    expect(text).toContain('31 de enero de 2027');
    expect(text).toContain('Inscripción abierta');
    expect(element.querySelector('img')?.getAttribute('src')).toBe('https://example.test/logo.png');
  });

  it.each([
    ['Upcoming', 'Próximamente'],
    ['Full', 'Cupo completo'],
    ['Closed', 'Inscripción cerrada'],
  ] as const)('labels the %s state', (registrationState, label) => {
    api.list.mockReturnValue(of([competition({ registrationState })]));

    expect(textOf(render().nativeElement)).toContain(label);
  });

  it.each([null, 'http://example.test/logo.png'])(
    'shows a placeholder instead of the logo %s',
    (logoUrl) => {
      api.list.mockReturnValue(of([competition({ logoUrl })]));

      const element = render().nativeElement as HTMLElement;

      expect(element.querySelector('img')).toBeNull();
      expect(element.querySelector('.logo-placeholder')).not.toBeNull();
    },
  );

  it('shows a placeholder when the logo fails to load', () => {
    const fixture = render();
    const element = fixture.nativeElement as HTMLElement;

    element.querySelector('img')!.dispatchEvent(new Event('error'));
    fixture.detectChanges();

    expect(element.querySelector('img')).toBeNull();
    expect(element.querySelector('.logo-placeholder')).not.toBeNull();
  });

  it('shows an empty state', () => {
    api.list.mockReturnValue(of([]));

    expect(textOf(render().nativeElement)).toContain('Todavía no hay concursos publicados.');
  });

  it('shows an error and loads again on retry', () => {
    api.list.mockReturnValueOnce(
      throwError(() => new ApiError({ status: 0, title: 'x', urn: null })),
    );
    const fixture = render();
    const element = fixture.nativeElement as HTMLElement;
    expect(element.querySelector('[role="alert"]')?.textContent).toContain('No se han podido');

    element.querySelector('button')!.click();
    fixture.detectChanges();

    expect(element.querySelector('[role="alert"]')).toBeNull();
    expect(textOf(element)).toContain('Copa Dorada');
  });
});
