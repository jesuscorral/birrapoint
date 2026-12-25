import { TestBed } from '@angular/core/testing';
import { ActivatedRoute, convertToParamMap, provideRouter } from '@angular/router';
import { of, throwError } from 'rxjs';

import { ApiError } from '../../core/api/api-error';
import { PublicCompetitionsApiService } from '../../core/api/public-competitions-api.service';
import { RegistrationPlaceholderComponent } from './registration-placeholder.component';

const SOON = 'El formulario estará disponible pronto.';

describe('RegistrationPlaceholderComponent', () => {
  function create(response: unknown) {
    TestBed.configureTestingModule({
      providers: [
        provideRouter([]),
        { provide: PublicCompetitionsApiService, useValue: { getBySlug: () => response } },
        {
          provide: ActivatedRoute,
          useValue: {
            snapshot: {
              paramMap: convertToParamMap({ slug: 'copa-dorada' }),
              data: {},
            },
          },
        },
      ],
    });
    const fixture = TestBed.createComponent(RegistrationPlaceholderComponent);
    return fixture;
  }

  async function render(response: unknown) {
    const fixture = create(response);
    fixture.detectChanges();
    await fixture.whenStable();
    fixture.detectChanges();
    return fixture.nativeElement as HTMLElement;
  }

  const competition = (registrationState: string) =>
    of({
      name: 'Copa Dorada',
      registrationState,
      registrationStart: '2027-01-01',
      registrationEnd: '2027-01-31',
    });

  it('names the competition while registration is open (FR-202)', async () => {
    const element = await render(competition('Open'));

    expect(element.querySelector('h1')?.textContent?.trim()).toBe('Inscripción de cervezas');
    expect(element.textContent).toContain('Copa Dorada');
    expect(element.textContent).toContain(SOON);
  });

  it.each([
    ['Full', 'No se admiten más cervezas.'],
    ['Closed', 'La inscripción está cerrada.'],
    ['Upcoming', 'La inscripción se abre el 1 de enero de 2027.'],
  ] as const)('explains the state while %s', async (state, message) => {
    const element = await render(competition(state));

    expect(element.textContent).toContain(message);
    expect(element.textContent).not.toContain(SOON);
  });

  it('explains a competition that is no longer found', async () => {
    const element = await render(
      throwError(() => new ApiError({ status: 404, title: 'Not Found', urn: null })),
    );

    expect(element.textContent).toContain('Este concurso ya no está disponible.');
    expect(element.textContent).not.toContain(SOON);
  });

  it('fills its live region only after it has been rendered empty (FR-205)', async () => {
    const fixture = create(competition('Open'));
    const element = fixture.nativeElement as HTMLElement;
    fixture.detectChanges();
    const region = element.querySelector('[role="status"]')!;
    expect(region.textContent?.trim()).toBe('');

    await fixture.whenStable();
    fixture.detectChanges();

    expect(element.querySelector('[role="status"]')).toBe(region);
    expect(region.textContent?.trim()).toBe(SOON);
  });
});
