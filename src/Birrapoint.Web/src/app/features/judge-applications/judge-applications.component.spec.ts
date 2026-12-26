import { TestBed } from '@angular/core/testing';
import type { ComponentFixture } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import Keycloak from 'keycloak-js';
import { of, Subject, throwError } from 'rxjs';

import { ApiError } from '../../core/api/api-error';
import { JudgeApplicationsApiService } from '../../core/api/judge-applications-api.service';
import type { MyJudgeApplication } from '../../core/api/judge-applications-api.service';
import { JudgeApplicationsComponent } from './judge-applications.component';

function item(overrides: Partial<MyJudgeApplication> = {}): MyJudgeApplication {
  return {
    id: 'a1',
    competitionName: 'Copa Dorada',
    competitionSlug: 'copa-dorada',
    status: 'Pending',
    selectionClosed: false,
    submittedAt: '2027-01-02T10:00:00Z',
    decidedAt: null,
    allergies: null,
    allergiesEditable: true,
    ...overrides,
  };
}

describe('JudgeApplicationsComponent', () => {
  let api: { listMine: jest.Mock; withdraw: jest.Mock; setAllergies: jest.Mock };
  let fixture: ComponentFixture<JudgeApplicationsComponent>;
  let element: HTMLElement;

  beforeEach(() => {
    api = {
      listMine: jest.fn(),
      withdraw: jest.fn().mockReturnValue(of(undefined)),
      setAllergies: jest.fn().mockReturnValue(of(undefined)),
    };
    TestBed.configureTestingModule({
      providers: [
        provideRouter([]),
        { provide: JudgeApplicationsApiService, useValue: api },
        { provide: Keycloak, useValue: { tokenParsed: { realm_access: { roles: ['JUDGE'] } } } },
      ],
    });
  });

  afterEach(() => element?.remove());

  async function settle() {
    await fixture.whenStable();
    fixture.detectChanges();
  }

  async function render(items: MyJudgeApplication[]) {
    api.listMine.mockReturnValue(of(items));
    fixture = TestBed.createComponent(JudgeApplicationsComponent);
    element = fixture.nativeElement as HTMLElement;
    document.body.appendChild(element);
    fixture.detectChanges();
    await settle();
  }

  const button = (text: string) =>
    [...element.querySelectorAll('button')].find((b) => b.textContent?.trim() === text);

  it('lists each application with its status (FR-218)', async () => {
    await render([
      item(),
      item({ id: 'a2', competitionName: 'Copa Negra', status: 'Accepted' }),
      item({ id: 'a3', competitionName: 'Copa Roja', status: 'Rejected' }),
      item({ id: 'a4', competitionName: 'Copa Gris', status: 'Withdrawn' }),
    ]);

    expect(element.querySelector('h1')?.textContent?.trim()).toBe('Mis solicitudes');
    const rows = [...element.querySelectorAll('li')].map((li) => li.textContent);
    expect(rows[0]).toContain('Pendiente');
    expect(rows[1]).toContain('Aceptada');
    expect(rows[2]).toContain('Rechazada');
    expect(rows[3]).toContain('Retirada');
    expect(element.querySelector('a[href="/concursos/copa-dorada"]')).not.toBeNull();
  });

  it('says when the selection is closed for a pending application', async () => {
    await render([item({ selectionClosed: true })]);

    expect(element.textContent).toContain('La selección de jueces está cerrada.');
  });

  it('withdraws a pending application after confirmation and keeps focus on it (FR-219)', async () => {
    await render([item()]);

    button('Retirar solicitud')!.click();
    await settle();
    expect(api.withdraw).not.toHaveBeenCalled();
    button('Sí, retirar')!.click();
    await settle();

    expect(api.withdraw).toHaveBeenCalledWith('a1');
    expect(element.querySelector('li')?.textContent).toContain('Retirada');
    expect(button('Retirar solicitud')).toBeUndefined();
    expect(element.querySelector('[role="status"]')?.textContent).toContain('Copa Dorada');
    expect(document.activeElement?.textContent).toContain('Copa Dorada');
  });

  it('reloads when the organizer answered before the withdrawal', async () => {
    api.withdraw.mockReturnValue(
      throwError(
        () =>
          new ApiError({
            status: 409,
            title: 'Conflict',
            urn: 'urn:birrapoint:invalid-state-transition',
          }),
      ),
    );
    await render([item()]);
    api.listMine.mockReturnValue(of([item({ status: 'Accepted' })]));

    button('Retirar solicitud')!.click();
    await settle();
    button('Sí, retirar')!.click();
    await settle();

    expect(element.querySelector('[role="alert"]')?.textContent).toContain('ya ha respondido');
    expect(element.querySelector('li')?.textContent).toContain('Aceptada');
  });

  it('offers the published competitions when there are none', async () => {
    await render([]);

    expect(element.textContent).toContain('Todavía no has enviado ninguna solicitud.');
    expect(element.querySelector('a[href="/concursos"]')).not.toBeNull();
  });

  const glutenItem = (overrides: Partial<MyJudgeApplication> = {}) =>
    item({ allergies: { allergens: ['Gluten'], other: 'Histamina' }, ...overrides });

  async function press(element: HTMLElement) {
    element.click();
    await settle();
  }

  const byId = <T extends HTMLElement>(id: string) => element.querySelector<T>(`#${id}`)!;

  it('shows the declaration and saves a correction with consent (FR-255)', async () => {
    await render([glutenItem({ status: 'Accepted' })]);
    expect(element.querySelector('li')?.textContent).toContain(
      'Cereales que contienen gluten, Otros: Histamina',
    );

    await press(button('Corregir alergias')!);
    expect(byId<HTMLInputElement>('allergies-a1-consent').checked).toBe(false);
    await press(byId('allergies-a1-Milk'));
    await press(byId('allergies-a1-consent'));
    await press(button('Guardar')!);

    expect(api.setAllergies).toHaveBeenCalledWith('a1', {
      allergens: ['Gluten', 'Milk'],
      other: 'Histamina',
      consent: { accepted: true, version: 'provisional-1' },
    });
    expect(element.querySelector('li')?.textContent).toContain('Leche (incluida la lactosa)');
    expect(element.querySelector('[role="status"]')?.textContent).toContain('guardad');
    expect(document.activeElement?.textContent).toContain('Copa Dorada');
  });

  it('clears the declaration when everything is unticked', async () => {
    await render([glutenItem()]);

    await press(button('Corregir alergias')!);
    await press(byId('allergies-a1-Gluten'));
    const other = byId<HTMLInputElement>('allergies-a1-other');
    other.value = '';
    other.dispatchEvent(new Event('input'));
    await settle();
    await press(button('Guardar')!);

    expect(api.setAllergies).toHaveBeenCalledWith('a1', null);
    expect(element.querySelector('li')?.textContent).toContain('No has declarado');
  });

  it.each([
    ['Accepted', 'la evaluación ha empezado'],
    ['Rejected', 'rechazada'],
  ] as const)('says why a %s application cannot be changed', async (status, reason) => {
    await render([glutenItem({ status, allergiesEditable: false })]);

    expect(button('Corregir alergias')).toBeUndefined();
    expect(element.querySelector('li')?.textContent).toContain('Histamina');
    expect(element.querySelector('li')?.textContent).toContain(reason);
  });

  it('names the question once while correcting it', async () => {
    await render([glutenItem()]);

    await press(button('Corregir alergias')!);

    const headings = [...element.querySelectorAll('li h3, li legend')].map((node) =>
      node.textContent?.trim(),
    );
    expect(headings).toEqual(['Alergias e intolerancias']);
  });

  const refusal = (urn: ApiError['urn'], errors?: Record<string, string[]>) =>
    new ApiError({ status: 409, title: 'Conflict', urn, errors });

  it('shows the alert and closes the editor when the selection is frozen', async () => {
    api.setAllergies.mockReturnValue(throwError(() => refusal('urn:birrapoint:selection-frozen')));
    await render([glutenItem()]);
    api.listMine.mockReturnValue(of([glutenItem({ allergiesEditable: false })]));

    await press(button('Corregir alergias')!);
    await press(byId('allergies-a1-consent'));
    await press(button('Guardar')!);

    expect(element.querySelector('[role="alert"]')?.textContent).toContain('Copa Dorada');
    expect(element.querySelector('form')).toBeNull();
  });

  describe('when another editor is opened while a save is in flight', () => {
    const second = () =>
      glutenItem({ id: 'a2', competitionName: 'Copa Negra', competitionSlug: 'copa-negra' });

    async function saveFirstThenTypeInSecond() {
      const response = new Subject<void>();
      api.setAllergies.mockReturnValue(response);
      await render([glutenItem(), second()]);
      await press(element.querySelector<HTMLElement>('#edit-allergies-a1 button')!);
      await press(byId('allergies-a1-consent'));
      await press(button('Guardar')!);
      await press(element.querySelector<HTMLElement>('#edit-allergies-a2 button')!);
      const other = byId<HTMLInputElement>('allergies-a2-other');
      other.value = 'Kiwi';
      other.dispatchEvent(new Event('input'));
      other.focus();
      await settle();
      return response;
    }

    function expectSecondUntouched() {
      const other = byId<HTMLInputElement>('allergies-a2-other');
      expect(other?.value).toBe('Kiwi');
      expect(document.activeElement).toBe(other);
    }

    it('keeps it open and focused when the save succeeds', async () => {
      const response = await saveFirstThenTypeInSecond();

      response.next();
      response.complete();
      await settle();

      expectSecondUntouched();
      expect(element.querySelector('[role="status"]')?.textContent).toContain('Copa Dorada');
    });

    it.each([
      'urn:birrapoint:selection-frozen',
      'urn:birrapoint:invalid-state-transition',
    ] as const)('keeps its draft through the reload after %s', async (urn) => {
      const response = await saveFirstThenTypeInSecond();
      api.listMine.mockReturnValue(of([glutenItem({ allergiesEditable: false }), second()]));

      response.error(refusal(urn));
      await settle();

      expectSecondUntouched();
      expect(element.querySelector('[role="alert"]')?.textContent).toContain('Copa Dorada');
    });

    it('does not put the errors of the save on it', async () => {
      const response = await saveFirstThenTypeInSecond();

      response.error(refusal('urn:birrapoint:validation', { 'allergies.other': ['too long'] }));
      await settle();

      expectSecondUntouched();
      expect(byId('allergies-a2-other').getAttribute('aria-invalid')).not.toBe('true');
      expect(element.querySelector('[role="alert"]')?.textContent).toContain('Copa Dorada');
    });
  });

  it.each([
    ['closes its own editor', 'a1', 0],
    ['leaves the editor of another application open', 'a2', 1],
  ])('withdrawing an application %s', async (_case, edited, forms) => {
    await render([item(), item({ id: 'a2', competitionName: 'Copa Negra' })]);
    await press(element.querySelector<HTMLElement>(`#edit-allergies-${edited} button`)!);

    await press(
      element.querySelector<HTMLElement>('button[aria-label="Retirar solicitud: Copa Dorada"]')!,
    );
    await press(button('Sí, retirar')!);

    expect(api.withdraw).toHaveBeenCalledWith('a1');
    expect(element.querySelectorAll('form').length).toBe(forms);
  });
});
