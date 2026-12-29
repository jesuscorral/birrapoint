import { TestBed } from '@angular/core/testing';
import type { ComponentFixture } from '@angular/core/testing';
import { ActivatedRoute, convertToParamMap, provideRouter, Router } from '@angular/router';
import Keycloak from 'keycloak-js';
import { of, Subject, throwError } from 'rxjs';

import { ApiError } from '../../core/api/api-error';
import { BrewerEntriesApiService } from '../../core/api/brewer-entries-api.service';
import type { MyEntryDetail } from '../../core/api/brewer-entries-api.service';
import { CATEGORIES, LIMITS } from '../../shared/entries/beer-form/beer.fixtures';
import { BrewerEntryComponent } from './brewer-entry.component';
import { entry } from './brewer.fixtures';
import { SavedEntryNotice } from './saved-entry-notice';

function detail(overrides: Partial<MyEntryDetail> = {}): MyEntryDetail {
  return {
    competitionName: 'Copa Dorada',
    competitionSlug: 'copa-dorada',
    entry: entry(),
    categoryId: 'cat-pale',
    categories: CATEGORIES,
    limits: LIMITS,
    ...overrides,
  };
}

function refusal(status: number, urn: ApiError['urn'], rest: Partial<ApiError> = {}) {
  return throwError(
    () =>
      new ApiError({
        status,
        title: 'x',
        urn,
        errors: rest.errors,
        extensions: rest.extensions,
      }),
  );
}

const ACCOUNT = { email: 'ana@example.test', realm_access: { roles: ['BREWER'] } };

describe('BrewerEntryComponent', () => {
  const api = { getMine: jest.fn(), update: jest.fn() };
  let fixture: ComponentFixture<BrewerEntryComponent>;
  let root: HTMLElement;

  beforeEach(() => {
    api.getMine.mockReset().mockReturnValue(of(detail()));
    api.update.mockReset().mockReturnValue(of(entry({ version: 4 })));
    TestBed.configureTestingModule({
      providers: [
        provideRouter([]),
        { provide: BrewerEntriesApiService, useValue: api },
        { provide: Keycloak, useValue: { tokenParsed: ACCOUNT } },
        {
          provide: ActivatedRoute,
          useValue: { snapshot: { paramMap: convertToParamMap({ id: 'e1' }) } },
        },
      ],
    });
  });

  afterEach(() => root?.remove());

  async function settle() {
    fixture.detectChanges();
    await fixture.whenStable();
    fixture.detectChanges();
  }

  async function render() {
    fixture = TestBed.createComponent(BrewerEntryComponent);
    root = fixture.nativeElement as HTMLElement;
    document.body.appendChild(root);
    await settle();
  }

  const field = <T extends HTMLElement = HTMLInputElement>(name: string) =>
    root.querySelector<T & HTMLElement>(`#beer-${name}`)!;

  function type(name: string, value: string) {
    const element = field(name);
    element.value = value;
    element.dispatchEvent(new Event('input'));
    element.dispatchEvent(new Event('change'));
    fixture.detectChanges();
  }

  async function save() {
    root.querySelector('form')!.dispatchEvent(new Event('submit'));
    await settle();
  }

  const button = (name: string) =>
    [...root.querySelectorAll('button')].find((b) => b.textContent?.trim() === name);
  const alert = () => root.querySelector<HTMLElement>('.summary')!;
  const status = () => root.querySelector('[role="status"]')!.textContent;

  it('fills the form with the beer and saves it with its version (FR-267, FR-268)', async () => {
    const navigate = jest.spyOn(TestBed.inject(Router), 'navigate').mockResolvedValue(true);
    await render();
    expect(field('beerName').value).toBe('La Primera');
    expect(field<HTMLSelectElement>('styleCode').value).toBe('18A');
    expect(field('abvPercent').value).toBe('5,4');
    expect(field('collaboratorEmails').value).toBe('luis@example.test');

    type('beerName', 'La Corregida');
    await save();

    expect(api.update).toHaveBeenCalledWith('e1', {
      version: 3,
      beerName: 'La Corregida',
      categoryId: 'cat-pale',
      styleCode: '18A',
      abvPercent: 5.4,
      brewDate: '2026-05-01',
      malts: 'Pilsen',
      collaboratorEmails: ['luis@example.test'],
    });
    expect(navigate).toHaveBeenCalledWith(['/brewer/entries']);
    expect(TestBed.inject(SavedEntryNotice).take()).toBe('e1');
  });

  it('shows each problem next to its field and keeps what was typed', async () => {
    api.update.mockReturnValue(
      refusal(400, 'urn:birrapoint:validation', { errors: { styleCode: ['x'], other: ['y'] } }),
    );
    await render();
    type('beerName', 'La Corregida');

    await save();

    expect(field('styleCode').getAttribute('aria-invalid')).toBe('true');
    expect(field('beerName').value).toBe('La Corregida');
    expect(alert().textContent).toContain('Estilo');
    expect(alert().textContent).toContain('no se ha podido aceptar');
    expect(document.activeElement).toBe(alert());
  });

  it('does not overwrite a beer changed elsewhere until the brewer loads it (FR-268)', async () => {
    api.update.mockReturnValue(refusal(409, 'urn:birrapoint:concurrent-edit'));
    await render();
    type('beerName', 'La Mía');

    await save();

    expect(alert().textContent).toContain('se ha cambiado en otro sitio');
    expect(field('beerName').value).toBe('La Mía');
    expect(api.getMine).toHaveBeenCalledTimes(1);

    api.getMine.mockReturnValue(of(detail({ entry: entry({ beerName: 'La Otra', version: 9 }) })));
    button('Cargar los datos actuales')!.click();
    await settle();

    expect(field('beerName').value).toBe('La Otra');
    expect(status()).toContain('datos actuales');
    expect(document.activeElement).toBe(field('beerName'));
    jest.spyOn(TestBed.inject(Router), 'navigate').mockResolvedValue(true);
    api.update.mockReturnValue(of(entry({ version: 10 })));
    await save();
    expect(api.update.mock.calls[1][1].version).toBe(9);
  });

  it('shows all the data and the reason, without a form, when it is locked (FR-263)', async () => {
    api.getMine.mockReturnValue(of(detail({ entry: entry({ lockedReason: 'at-table' }) })));

    await render();

    expect(root.querySelector('form')).toBeNull();
    for (const value of ['Pale Ales', '18A — Blonde Ale', '5,4', 'Pilsen', 'luis@example.test']) {
      expect(root.textContent).toContain(value);
    }
    expect(root.textContent).toContain('Ya está asignada a una mesa.');
  });

  it('says that the money of one that was not registered has to be returned (FR-320)', async () => {
    const payment = {
      id: 'p1',
      status: 'RefundDue' as const,
      canContinue: false,
      payUntil: '2026-05-10T10:31:00Z',
    };
    api.getMine.mockReturnValue(
      of(detail({ entry: entry({ status: 'Expired', lockedReason: 'expired', payment }) })),
    );

    await render();

    expect(root.textContent).toContain('devolverte el dinero');
    expect(root.textContent).not.toContain('El plazo para pagarla terminó');
    expect(root.querySelector('a[href="/brewer/payments/p1"]')).not.toBeNull();
    expect(root.querySelector('form')).toBeNull();
  });

  it('keeps what was typed and stops saving when the beer got locked meanwhile', async () => {
    api.update.mockReturnValue(
      refusal(409, 'urn:birrapoint:entry-locked', {
        extensions: { reason: 'registration-closed' },
      }),
    );
    await render();
    type('beerName', 'La Tardía');

    await save();

    expect(alert().textContent).toContain('No se han guardado los cambios');
    expect(alert().textContent).toContain('La inscripción está cerrada');
    expect(field('beerName').value).toBe('La Tardía');
    expect(root.querySelector<HTMLButtonElement>('button[type="submit"]')!.disabled).toBe(true);
    await save();
    expect(api.update).toHaveBeenCalledTimes(1);
  });

  it('answers that the beer does not exist (FR-264)', async () => {
    api.getMine.mockReturnValue(refusal(404, null));

    await render();

    expect(status()).toContain('Esta cerveza no existe.');
    expect(root.querySelector('main a[href="/brewer/entries"]')).not.toBeNull();
  });

  it('asks for a name before saving a beer that has none (FR-247)', async () => {
    api.getMine.mockReturnValue(of(detail({ entry: entry({ beerName: null }) })));
    await render();
    expect(root.querySelector('h1')?.textContent?.trim()).toBe('Cerveza sin nombre');
    expect(field('beerName').value).toBe('');

    await save();

    expect(api.update).not.toHaveBeenCalled();
    expect(alert().textContent).toContain('Escribe el nombre de la cerveza.');
    expect(document.activeElement).toBe(alert());
  });

  it('heads a locked beer without a name with a stand-in', async () => {
    api.getMine.mockReturnValue(
      of(detail({ entry: entry({ beerName: null, lockedReason: 'at-table' }) })),
    );
    await render();

    expect(root.querySelector('h1')?.textContent?.trim()).toBe('Cerveza sin nombre');
  });

  it("does not count the account's own address among the collaborators (FR-267)", async () => {
    jest.spyOn(TestBed.inject(Router), 'navigate').mockResolvedValue(true);
    await render();
    const others = Array.from(
      { length: LIMITS.collaboratorsPerBeer },
      (_, i) => `c${i}@example.test`,
    );
    type('collaboratorEmails', [...others, ACCOUNT.email].join(', '));

    await save();

    expect(api.update).toHaveBeenCalled();
  });

  it('loads the current data once, and nothing can be typed while it arrives', async () => {
    api.update.mockReturnValue(refusal(409, 'urn:birrapoint:concurrent-edit'));
    await render();
    await save();
    const answer = new Subject<MyEntryDetail>();
    api.getMine.mockClear().mockReturnValue(answer);

    button('Cargar los datos actuales')!.click();
    await settle();
    const load = button('Cargar los datos actuales')!;
    load.click();

    expect(api.getMine).toHaveBeenCalledTimes(1);
    expect(load.getAttribute('aria-busy')).toBe('true');
    expect(root.querySelector('fieldset')!.disabled).toBe(true);

    answer.next(detail({ entry: entry({ beerName: 'La Nueva' }) }));
    await settle();
    expect(field('beerName').value).toBe('La Nueva');
    expect(root.querySelector('fieldset')!.disabled).toBe(false);
  });

  it('moves focus to the heading after a retry, since the button goes away', async () => {
    api.getMine.mockReturnValueOnce(throwError(() => new Error()));
    await render();

    button('Reintentar')!.click();
    await settle();

    expect(document.activeElement).toBe(root.querySelector('#entry-title'));
  });
});
