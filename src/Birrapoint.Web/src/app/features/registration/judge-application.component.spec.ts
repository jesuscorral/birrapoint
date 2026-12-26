import { TestBed } from '@angular/core/testing';
import type { ComponentFixture } from '@angular/core/testing';
import { ActivatedRoute, convertToParamMap, provideRouter } from '@angular/router';
import Keycloak from 'keycloak-js';
import { of, throwError } from 'rxjs';

import { ApiError } from '../../core/api/api-error';
import { JudgeApplicationsApiService } from '../../core/api/judge-applications-api.service';
import type { JudgeApplicationForm } from '../../core/api/judge-applications-api.service';
import { PublicCompetitionsApiService } from '../../core/api/public-competitions-api.service';
import { JudgeApplicationComponent } from './judge-application.component';

function formFixture(overrides: Partial<JudgeApplicationForm> = {}): JudgeApplicationForm {
  return {
    competitionName: 'Copa Dorada',
    registrationState: 'Open',
    canApply: true,
    profile: {
      bjcpRank: 'Certificado',
      bjcpId: 'E1234',
      preferredCategory: null,
      preferences: null,
      allergies: null,
    },
    allergiesConsentVersion: 'provisional-1',
    application: null,
    ...overrides,
  };
}

function apiError(status: number, urn: ApiError['urn'], errors?: Record<string, string[]>) {
  return throwError(() => new ApiError({ status, title: 'Error', urn, errors }));
}

describe('JudgeApplicationComponent', () => {
  let api: { getForm: jest.Mock; submit: jest.Mock; withdraw: jest.Mock };
  let publicApi: { getBySlug: jest.Mock };
  let fixture: ComponentFixture<JudgeApplicationComponent>;
  let element: HTMLElement;

  beforeEach(() => {
    api = { getForm: jest.fn(), submit: jest.fn(), withdraw: jest.fn() };
    publicApi = {
      getBySlug: jest.fn().mockReturnValue(of({ registrationStart: '2027-01-01' })),
    };
    TestBed.configureTestingModule({
      providers: [
        provideRouter([]),
        { provide: JudgeApplicationsApiService, useValue: api },
        { provide: PublicCompetitionsApiService, useValue: publicApi },
        {
          provide: Keycloak,
          useValue: { tokenParsed: { name: 'Ana García', email: 'ana@example.com' } },
        },
        {
          provide: ActivatedRoute,
          useValue: { snapshot: { paramMap: convertToParamMap({ slug: 'copa-dorada' }) } },
        },
      ],
    });
  });

  async function settle() {
    await fixture.whenStable();
    fixture.detectChanges();
  }

  async function render(form: JudgeApplicationForm = formFixture()) {
    api.getForm.mockReturnValue(of(form));
    fixture = TestBed.createComponent(JudgeApplicationComponent);
    element = fixture.nativeElement as HTMLElement;
    document.body.appendChild(element);
    fixture.detectChanges();
    await settle();
  }

  afterEach(() => element?.remove());

  const field = (label: string): HTMLInputElement => {
    const match = [...element.querySelectorAll('label')].find((l) =>
      l.textContent?.trim().startsWith(label),
    );
    return element.querySelector(`#${match!.htmlFor}`)!;
  };

  const button = (text: string): HTMLButtonElement | undefined =>
    [...element.querySelectorAll('button')].find((b) => b.textContent?.trim() === text);

  async function type(label: string, value: string) {
    const input = field(label);
    input.value = value;
    input.dispatchEvent(new Event('input'));
    await settle();
  }

  async function submit() {
    element.querySelector('form')!.dispatchEvent(new Event('submit'));
    await settle();
  }

  it('shows the form with the account name and email and the last data (FR-215, FR-216)', async () => {
    await render();

    expect(element.querySelector('h1')?.textContent?.trim()).toBe('Inscripción como juez');
    expect(element.textContent).toContain('Ana García');
    expect(element.textContent).toContain('ana@example.com');
    expect(field('Rango BJCP').value).toBe('Certificado');
    expect(field('BJCP ID').value).toBe('E1234');
    expect(field('Rango BJCP').maxLength).toBe(100);
    expect(field('BJCP ID').maxLength).toBe(50);
    expect(field('Categoría preferida').maxLength).toBe(200);
    expect(field('Preferencias').maxLength).toBe(2000);
    expect(element.querySelector('a[href="/concursos/copa-dorada"]')?.textContent).toContain(
      'Ver el concurso',
    );
  });

  it('accepts judges while the competition is full (FR-215)', async () => {
    await render(formFixture({ registrationState: 'Full' }));

    expect(element.querySelector('form')).not.toBeNull();
  });

  it('sends the four fields and shows the pending status with focus on it', async () => {
    api.submit.mockReturnValue(of({ id: 'a1', status: 'Pending' }));
    await render();

    await type('Preferencias', '  Prefiero sábados ');
    await submit();

    expect(api.submit).toHaveBeenCalledWith('copa-dorada', {
      bjcpRank: 'Certificado',
      bjcpId: 'E1234',
      preferredCategory: null,
      preferences: 'Prefiero sábados',
      allergies: null,
    });
    expect(element.querySelector('form')).toBeNull();
    expect(element.querySelector('[role="status"]')?.textContent).toContain('pendiente');
    expect(document.activeElement?.textContent).toContain('Tu solicitud');
    expect(button('Retirar solicitud')).toBeDefined();
  });

  it.each([
    ['Accepted', 'aceptado'],
    ['Rejected', 'no ha aceptado'],
  ] as const)('shows the status instead of the form when %s (FR-218)', async (status, text) => {
    await render(
      formFixture({
        application: {
          id: 'a1',
          status,
          selectionClosed: false,
          submittedAt: '2027-01-02T10:00:00Z',
        },
      }),
    );

    expect(element.querySelector('form')).toBeNull();
    expect(element.textContent).toContain(text);
    expect(button('Retirar solicitud')).toBeUndefined();
    expect(button('Volver a solicitar')).toBeUndefined();
  });

  it('withdraws after confirmation and offers to apply again (FR-219, FR-217)', async () => {
    api.withdraw.mockReturnValue(of(undefined));
    await render(
      formFixture({
        application: {
          id: 'a1',
          status: 'Pending',
          selectionClosed: false,
          submittedAt: '2027-01-02T10:00:00Z',
        },
      }),
    );

    button('Retirar solicitud')!.click();
    await settle();
    expect(element.querySelector('[role="alertdialog"]')).not.toBeNull();
    expect(api.withdraw).not.toHaveBeenCalled();

    button('Sí, retirar')!.click();
    await settle();

    expect(api.withdraw).toHaveBeenCalledWith('a1');
    expect(element.querySelector('[role="alertdialog"]')).toBeNull();
    expect(element.textContent).toContain('Has retirado tu solicitud');
    expect(document.activeElement?.textContent).toContain('Tu solicitud');

    button('Volver a solicitar')!.click();
    await settle();
    expect(field('BJCP ID').value).toBe('E1234');
  });

  it('shows the current status when the organizer answered before the withdrawal', async () => {
    api.withdraw.mockReturnValue(apiError(409, 'urn:birrapoint:invalid-state-transition'));
    await render(
      formFixture({
        application: {
          id: 'a1',
          status: 'Pending',
          selectionClosed: false,
          submittedAt: '2027-01-02T10:00:00Z',
        },
      }),
    );
    api.getForm.mockReturnValue(
      of(
        formFixture({
          application: {
            id: 'a1',
            status: 'Accepted',
            selectionClosed: false,
            submittedAt: '2027-01-02T10:00:00Z',
          },
        }),
      ),
    );

    button('Retirar solicitud')!.click();
    await settle();
    button('Sí, retirar')!.click();
    await settle();

    expect(element.querySelector('[role="alert"]')?.textContent).toContain('ya ha respondido');
    expect(element.textContent).toContain('ha aceptado tu solicitud');
  });

  it.each([
    ['Closed', 'La inscripción está cerrada.'],
    ['Upcoming', 'La inscripción se abre el 1 de enero de 2027.'],
  ] as const)('gives the reason and no form while %s', async (registrationState, reason) => {
    await render(formFixture({ registrationState, canApply: false }));

    expect(element.querySelector('form')).toBeNull();
    expect(element.textContent).toContain(reason);
  });

  it.each([
    ['urn:birrapoint:registration-closed', 'La inscripción se ha cerrado'],
    ['urn:birrapoint:already-applied', 'Ya habías enviado una solicitud'],
  ] as const)('explains %s without losing what was typed', async (urn, message) => {
    api.submit.mockReturnValue(apiError(409, urn));
    await render();

    await type('Preferencias', 'Solo sábados');
    await submit();

    expect(element.querySelector('[role="alert"]')?.textContent).toContain(message);
    expect(field('Preferencias').value).toBe('Solo sábados');
  });

  it('links a server validation error to its field', async () => {
    api.submit.mockReturnValue(
      apiError(400, 'urn:birrapoint:validation', { BjcpId: ['too long'] }),
    );
    await render();

    await submit();

    const input = field('BJCP ID');
    expect(input.getAttribute('aria-invalid')).toBe('true');
    const describedBy = input.getAttribute('aria-describedby')!;
    expect(element.querySelector(`#${describedBy}`)?.textContent).toContain('50 caracteres');
    expect(document.activeElement).toBe(input);
  });

  it('explains a competition that is no longer found', async () => {
    api.getForm.mockReturnValue(apiError(404, null));
    fixture = TestBed.createComponent(JudgeApplicationComponent);
    element = fixture.nativeElement as HTMLElement;
    fixture.detectChanges();
    await settle();

    expect(element.textContent).toContain('Este concurso ya no está disponible.');
    expect(element.querySelector('form')).toBeNull();
  });

  it('fills its live region only after it has been rendered empty', async () => {
    api.getForm.mockReturnValue(of(formFixture({ canApply: false, registrationState: 'Closed' })));
    fixture = TestBed.createComponent(JudgeApplicationComponent);
    element = fixture.nativeElement as HTMLElement;
    fixture.detectChanges();
    const region = element.querySelector('[role="status"]')!;
    expect(region.textContent?.trim()).toBe('');

    await settle();

    expect(element.querySelector('[role="status"]')).toBe(region);
    expect(region.textContent?.trim()).toBe('La inscripción está cerrada.');
  });

  it('says the selection is closed instead of pending', async () => {
    await render(
      formFixture({
        application: {
          id: 'a1',
          status: 'Pending',
          selectionClosed: true,
          submittedAt: '2027-01-02T10:00:00Z',
        },
      }),
    );

    const region = element.querySelector('[role="status"]')!;
    expect(region.textContent).toContain('La selección de jueces está cerrada.');
    expect(region.textContent).not.toContain('pendiente de respuesta');
  });

  const tick = async (id: string) => {
    element.querySelector<HTMLInputElement>(`#${id}`)!.click();
    await settle();
  };

  const withGluten = () =>
    formFixture({
      profile: {
        ...formFixture().profile,
        allergies: { allergens: ['Gluten'], other: 'Histamina' },
      },
    });

  it('refuses a declaration without consent next to the checkbox and keeps it (FR-253)', async () => {
    await render(withGluten());

    const consent = element.querySelector<HTMLInputElement>('#judge-allergies-consent')!;
    expect(consent.checked).toBe(false);
    await submit();

    expect(api.submit).not.toHaveBeenCalled();
    expect(consent.getAttribute('aria-invalid')).toBe('true');
    const error = element.querySelector(`#${consent.getAttribute('aria-describedby')}`);
    expect(error?.textContent).toContain('marca el consentimiento');
    expect(document.activeElement).toBe(consent);
    expect(element.querySelector<HTMLInputElement>('#judge-allergies-other')!.value).toBe(
      'Histamina',
    );
  });

  it('sends the declaration with the accepted version of the text', async () => {
    api.submit.mockReturnValue(of({ id: 'a1', status: 'Pending' }));
    await render(withGluten());

    await tick('judge-allergies-consent');
    await submit();

    expect(api.submit.mock.calls[0][1].allergies).toEqual({
      allergens: ['Gluten'],
      other: 'Histamina',
      consent: { accepted: true, version: 'provisional-1' },
    });
  });

  it('asks to reload when the consent text is not the current one', async () => {
    await render({ ...withGluten(), allergiesConsentVersion: 'final-2' });

    await tick('judge-allergies-consent');
    await submit();

    expect(api.submit).not.toHaveBeenCalled();
    expect(element.querySelector('[role="alert"]')?.textContent).toContain('Recarga la página');
  });

  it('shows the consent version refused by the API next to the checkbox', async () => {
    api.submit.mockReturnValue(
      apiError(400, 'urn:birrapoint:validation', {
        'allergies.consent.version': ['outdated'],
      }),
    );
    await render(withGluten());

    await tick('judge-allergies-consent');
    await submit();

    const consent = element.querySelector<HTMLInputElement>('#judge-allergies-consent')!;
    const error = element.querySelector(`#${consent.getAttribute('aria-describedby')}`);
    expect(error?.textContent).toContain('Recarga la página');
    expect(document.activeElement).toBe(consent);
  });
});
