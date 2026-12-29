import { TestBed } from '@angular/core/testing';
import type { ComponentFixture } from '@angular/core/testing';
import { ActivatedRoute, convertToParamMap, provideRouter, Router } from '@angular/router';
import { Subject, of, throwError } from 'rxjs';

import { ApiError } from '../../../core/api/api-error';
import { BrewerEntriesApiService } from '../../../core/api/brewer-entries-api.service';
import type { EntryForm } from '../../../core/api/brewer-entries-api.service';
import { ExternalNavigation } from '../../../core/navigation/external-navigation.service';
import { CATEGORIES, LIMITS } from '../../../shared/entries/beer-form/beer.fixtures';
import { BeerRegistrationComponent } from './beer-registration.component';
import { PRIVACY_TEXT_VERSION } from './privacy-text';

function form(overrides: Partial<EntryForm> = {}): EntryForm {
  return {
    competitionName: 'Copa Dorada',
    registrationState: 'Open',
    categories: CATEGORIES,
    placesLeft: null,
    beersLeft: 10,
    limits: LIMITS,
    consentVersion: PRIVACY_TEXT_VERSION,
    email: 'ana@example.test',
    pricePerBeerCents: null,
    paymentsPaused: false,
    brewer: {},
    ...overrides,
  };
}

const registered = of({ entries: [{ id: 'e1', beerName: 'La Primera', status: 'Registered' }] });

function apiError(status: number, urn: ApiError['urn'], rest: Partial<ApiError> = {}) {
  return throwError(
    () =>
      new ApiError({
        status,
        title: 'Error',
        urn,
        errors: rest.errors,
        extensions: rest.extensions,
      }),
  );
}

describe('BeerRegistrationComponent', () => {
  const api = { getForm: jest.fn(), register: jest.fn() };
  const external = { go: jest.fn() };
  let uuid = 0;
  let fixture: ComponentFixture<BeerRegistrationComponent>;
  let root: HTMLElement;

  beforeEach(() => {
    api.getForm.mockReset().mockReturnValue(of(form()));
    api.register.mockReset().mockReturnValue(registered);
    external.go.mockReset();
    uuid = 0;
    Object.defineProperty(globalThis.crypto, 'randomUUID', {
      configurable: true,
      value: () => `submission-${++uuid}`,
    });
    TestBed.configureTestingModule({
      providers: [
        provideRouter([]),
        { provide: BrewerEntriesApiService, useValue: api },
        { provide: ExternalNavigation, useValue: external },
        {
          provide: ActivatedRoute,
          useValue: { snapshot: { paramMap: convertToParamMap({ slug: 'copa-dorada' }) } },
        },
      ],
    });
  });

  async function settle() {
    fixture.detectChanges();
    await fixture.whenStable();
    fixture.detectChanges();
  }

  async function render(response: EntryForm = form()) {
    api.getForm.mockReturnValue(of(response));
    fixture = TestBed.createComponent(BeerRegistrationComponent);
    root = fixture.nativeElement as HTMLElement;
    document.body.appendChild(root);
    await settle();
  }

  afterEach(() => root?.remove());

  const field = <T extends HTMLElement = HTMLInputElement>(id: string) =>
    root.querySelector<T & HTMLElement>(`#${id}`)!;

  function type(id: string, value: string) {
    const element = field(id);
    element.value = value;
    element.dispatchEvent(new Event('input'));
    element.dispatchEvent(new Event('change'));
    fixture.detectChanges();
  }

  const button = (name: string) =>
    [...root.querySelectorAll('button')].find(
      (b) => (b.getAttribute('aria-label') ?? b.textContent?.trim()) === name,
    );

  const beerGroups = () => [...root.querySelectorAll('fieldset.beer')];
  const beerField = (index: number, name: string) =>
    beerGroups()[index]!.querySelector<HTMLInputElement>(`[id$="-${name}"]`)!;

  function fillBeer(index: number, name: string) {
    type(beerField(index, 'beerName').id, name);
    type(beerField(index, 'categoryId').id, 'cat-pale');
    type(beerField(index, 'styleCode').id, '18A');
    type(beerField(index, 'abvPercent').id, '5,4');
  }

  function fillValid() {
    type('brewer-fullName', 'Ana Cervecera');
    fillBeer(0, 'La Primera');
    field('consent').click();
    fixture.detectChanges();
  }

  async function submit() {
    root.querySelector('form')!.dispatchEvent(new Event('submit'));
    await settle();
  }

  const summary = () => root.querySelector<HTMLElement>('.summary')!;

  it('shows the competition, the prefilled details and one beer (FR-236, FR-246)', async () => {
    await render(form({ brewer: { fullName: 'Ana Cervecera', phone: '600000000' } }));

    expect(root.querySelector('h1')?.textContent?.trim()).toBe('Inscripción de cervezas');
    expect(root.textContent).toContain('Copa Dorada');
    expect(field('brewer-email').value).toBe('ana@example.test');
    expect(field('brewer-email').readOnly).toBe(true);
    expect(field('brewer-fullName').value).toBe('Ana Cervecera');
    expect(field('brewer-phone').value).toBe('600000000');
    expect(beerGroups().map((g) => g.querySelector('legend')?.textContent?.trim())).toEqual([
      'Cerveza 1',
    ]);
    expect(root.textContent).toContain('Texto provisional');
  });

  it('adds beers up to the places left and moves focus on adding and removing', async () => {
    await render(form({ placesLeft: 2, beersLeft: 8 }));
    expect(button('Quitar cerveza 1')).toBeUndefined();

    button('Añadir otra cerveza')!.click();
    await settle();

    expect(beerGroups()).toHaveLength(2);
    expect(document.activeElement).toBe(beerField(1, 'beerName'));
    expect(button('Añadir otra cerveza')).toBeUndefined();

    button('Quitar cerveza 2')!.click();
    await settle();

    expect(beerGroups()).toHaveLength(1);
    expect(document.activeElement).toBe(beerField(0, 'beerName'));
  });

  it.each([
    [{ registrationState: 'Closed' as const }, 'La inscripción está cerrada.'],
    [{ registrationState: 'Upcoming' as const }, 'La inscripción todavía no está abierta.'],
    [{ registrationState: 'Full' as const, placesLeft: 0 }, 'No se admiten más cervezas.'],
    [{ beersLeft: 0 }, 'Ya has inscrito el máximo de cervezas'],
  ])('shows why it cannot register instead of the form: %o', async (overrides, message) => {
    await render(form(overrides));

    expect(root.querySelector('[role="status"]')?.textContent).toContain(message);
    expect(root.querySelector('form')).toBeNull();
    expect(root.textContent).toContain('Ver el concurso');
  });

  it('refuses without the required data and consent, next to each field (FR-239)', async () => {
    await render();

    await submit();

    expect(api.register).not.toHaveBeenCalled();
    for (const id of [
      'brewer-fullName',
      'consent',
      beerField(0, 'beerName').id,
      beerField(0, 'categoryId').id,
      beerField(0, 'styleCode').id,
      beerField(0, 'abvPercent').id,
    ]) {
      expect(field(id).getAttribute('aria-invalid')).toBe('true');
    }
    expect(document.activeElement).toBe(summary());
    expect(summary().textContent).toContain('Cerveza 1');
  });

  it('drops the errors of a removed beer from the summary and renumbers the others', async () => {
    await render();
    button('Añadir otra cerveza')!.click();
    await settle();
    await submit();

    button('Quitar cerveza 1')!.click();
    await settle();

    expect(summary().textContent).toContain('Cerveza 1, Nombre de la cerveza');
    expect(summary().textContent).not.toContain('Cerveza 2');
    const links = [...summary().querySelectorAll('button')];
    expect(links.filter((link) => link.textContent?.includes('Estilo'))).toHaveLength(1);
  });

  describe('a repeated send (FR-243)', () => {
    const NOT_SAVED = 'Los cambios que hiciste después NO se han guardado';
    const answer = (alreadyRegistered: boolean) =>
      of({
        entries: [{ id: 'e1', beerName: 'La Primera', status: 'Registered' }],
        alreadyRegistered,
      });
    const status = () => root.querySelector('[role="status"]')!.textContent;

    async function sendTwice(second: boolean, change: boolean, first = apiError(0, null)) {
      api.register.mockReturnValueOnce(first).mockReturnValueOnce(answer(second));
      await render();
      fillValid();
      await submit();
      if (change) {
        type(beerField(0, 'abvPercent').id, '6,1');
      }
      await submit();
    }

    it('says that later changes were not saved when the first version was registered', async () => {
      await sendTwice(true, true);

      expect(status()).toContain('primera versión');
      expect(status()).toContain(NOT_SAVED);
      expect(status()).toContain('Mis cervezas');
      expect(status()).not.toContain('Todavía no puedes editar');
      expect(root.querySelector('a[href="/brewer/entries"]')).not.toBeNull();
    });

    it('confirms as usual when the edited form was stored now', async () => {
      await sendTwice(false, true);

      expect(status()).toContain('Se ha registrado 1 cerveza.');
      expect(status()).not.toContain(NOT_SAVED);
    });

    it('confirms as usual when the repeated send had no changes', async () => {
      await sendTwice(true, false);

      expect(status()).not.toContain(NOT_SAVED);
    });

    it('does not count a send that was refused, which stored nothing', async () => {
      await sendTwice(true, true, apiError(400, 'urn:birrapoint:validation'));

      expect(status()).not.toContain(NOT_SAVED);
    });
  });

  it('tells a brewer whose account has no email, instead of offering the form', async () => {
    await render(form({ email: null }));

    expect(root.querySelector('[role="status"]')?.textContent).toContain(
      'Tu cuenta no tiene correo electrónico',
    );
    expect(root.querySelector('form')).toBeNull();
  });

  it('refuses an alcohol content outside the limits', async () => {
    await render();
    fillValid();
    type(beerField(0, 'abvPercent').id, '120');

    await submit();

    expect(api.register).not.toHaveBeenCalled();
    expect(root.textContent).toContain('entre 0 y 99,99');
  });

  it.each([
    [
      'collaboratorEmails',
      'a@x.test,b@x.test,c@x.test,d@x.test,e@x.test,f@x.test',
      'como máximo 5 colaboradores',
    ],
    ['brewDate', '2999-01-01', 'no puede ser posterior a hoy'],
  ])('refuses a wrong %s before sending', async (name, value, message) => {
    await render();
    fillValid();
    type(beerField(0, name).id, value);

    await submit();

    expect(api.register).not.toHaveBeenCalled();
    expect(beerField(0, name).getAttribute('aria-invalid')).toBe('true');
    expect(summary().textContent).toContain(message);
  });

  it('refuses a bottling date before the brewing date', async () => {
    await render();
    fillValid();
    type(beerField(0, 'brewDate').id, '2026-05-10');
    type(beerField(0, 'bottlingDate').id, '2026-05-01');

    await submit();

    expect(api.register).not.toHaveBeenCalled();
    expect(summary().textContent).toContain('anterior a la de elaboración');
  });

  it('never hides an error of the API it does not recognise', async () => {
    api.register.mockReturnValue(
      apiError(400, 'urn:birrapoint:validation', { errors: { submissionId: ['Required.'] } }),
    );
    await render();
    fillValid();

    await submit();

    expect(summary().textContent).toContain('un dato que no se ha podido aceptar');
  });

  it('sends the beers once and confirms them (FR-243, FR-244)', async () => {
    const pending = new Subject<unknown>();
    api.register.mockReturnValue(pending);
    await render();
    fillValid();
    type(beerField(0, 'collaboratorEmails').id, 'luis@example.test, marta@example.test');

    await submit();
    await submit();

    expect(api.register).toHaveBeenCalledTimes(1);
    expect(api.register).toHaveBeenCalledWith('copa-dorada', {
      submissionId: 'submission-1',
      brewer: { fullName: 'Ana Cervecera' },
      beers: [
        {
          beerName: 'La Primera',
          categoryId: 'cat-pale',
          styleCode: '18A',
          abvPercent: 5.4,
          collaboratorEmails: ['luis@example.test', 'marta@example.test'],
        },
      ],
      consent: { accepted: true, version: PRIVACY_TEXT_VERSION },
    });

    pending.next({ entries: [{ id: 'e1', beerName: 'La Primera', status: 'Registered' }] });
    await settle();

    expect(root.querySelector('form')).toBeNull();
    expect(root.textContent).toContain('La Primera');
    expect(root.querySelector('[role="status"]')?.textContent).toContain('1 cerveza');
    expect(root.textContent).toContain('Ver el concurso');
  });

  it('keeps the submission id after a connection error and renews it after a success', async () => {
    api.register.mockReturnValueOnce(apiError(0, null)).mockReturnValue(registered);
    await render();
    fillValid();

    await submit();
    expect(summary().textContent).toContain('conexión');
    expect(beerField(0, 'beerName').value).toBe('La Primera');

    await submit();
    button('Inscribir más cervezas')!.click();
    await settle();
    fillValid();
    await submit();

    expect(api.register.mock.calls.map((call) => call[1].submissionId)).toEqual([
      'submission-1',
      'submission-1',
      'submission-2',
    ]);
  });

  it('puts the errors of the API next to their fields and keeps what was typed', async () => {
    api.register.mockReturnValue(
      apiError(400, 'urn:birrapoint:validation', {
        errors: {
          'beers[1].styleCode': ['Style not allowed.'],
          'brewer.phone': ['Too long.'],
          submissionId: ['Required.'],
          'beers[0].collaboratorEmails[0]': ['Invalid.'],
          'beers[0].collaboratorEmails[1]': ['Invalid.'],
        },
      }),
    );
    await render();
    fillValid();
    button('Añadir otra cerveza')!.click();
    await settle();
    fillBeer(1, 'La Segunda');

    await submit();

    expect(beerField(1, 'styleCode').getAttribute('aria-invalid')).toBe('true');
    expect(beerField(0, 'styleCode').getAttribute('aria-invalid')).not.toBe('true');
    expect(field('brewer-phone').getAttribute('aria-invalid')).toBe('true');
    expect(beerField(1, 'beerName').value).toBe('La Segunda');
    expect(summary().textContent?.match(/Correos de colaboradores/g)).toHaveLength(1);
    expect(summary().textContent).toContain('Cerveza 2');
    expect(document.activeElement).toBe(summary());
    expect(api.getForm).toHaveBeenCalledTimes(2);
  });

  it.each([
    [
      'urn:birrapoint:registration-closed' as const,
      { registrationState: 'Closed' },
      'La inscripción está cerrada.',
    ],
    [
      'urn:birrapoint:entry-limit-reached' as const,
      { scope: 'competition', available: 3 },
      'quedan 3 plazas en el concurso',
    ],
    [
      'urn:birrapoint:entry-limit-reached' as const,
      { scope: 'brewer', available: 2 },
      'Puedes añadir 2 cervezas más',
    ],
    ['urn:birrapoint:email-not-verified' as const, {}, 'con otra cuenta que usa tu mismo correo'],
  ])('explains %s and keeps the form filled', async (urn, extensions, message) => {
    api.register.mockReturnValue(apiError(409, urn, { extensions }));
    await render();
    fillValid();

    await submit();

    expect(summary().textContent).toContain(message);
    expect(beerField(0, 'beerName').value).toBe('La Primera');
    expect(field('brewer-fullName').value).toBe('Ana Cervecera');
  });

  describe('with a price per beer (US69)', () => {
    const paid = (overrides: Partial<EntryForm> = {}) =>
      form({ pricePerBeerCents: 850, ...overrides });
    const text = () => root.textContent!.replace(/\s+/g, ' ');
    const status = () => root.querySelector('[role="status"]')!.textContent;
    const answer = (checkoutUrl: string | null, alreadyRegistered = false) =>
      of({
        entries: [{ id: 'e1', beerName: 'La Primera', status: 'PendingPayment' }],
        payment: { id: 'p1', checkoutUrl },
        alreadyRegistered,
      });

    it('shows the amount before sending and says that payment comes next', async () => {
      await render(paid());
      expect(text()).toContain('1 × 8,50 € = 8,50 €');

      button('Añadir otra cerveza')!.click();
      await settle();

      expect(text()).toContain('2 × 8,50 € = 17,00 €');
      expect(button('Continuar al pago')).toBeDefined();
      expect(button('Enviar inscripción')).toBeUndefined();
    });

    it('sends the price that was shown and goes to the page of Stripe (FR-293, FR-294)', async () => {
      api.register.mockReturnValue(answer('https://pay.example.test/1'));
      await render(paid());
      fillValid();

      await submit();

      expect(api.register.mock.calls[0][1]).toMatchObject({ pricePerBeerCents: 850 });
      expect(external.go).toHaveBeenCalledWith('https://pay.example.test/1');
      // Coming back with the browser's button must not offer the same form again.
      expect(root.querySelector('form')).toBeNull();
      expect(root.querySelector('a[href="/brewer/payments/p1"]')).not.toBeNull();
    });

    it('follows a payment that can no longer be opened in its own page', async () => {
      const navigate = jest.spyOn(TestBed.inject(Router), 'navigate').mockResolvedValue(true);
      api.register.mockReturnValue(answer(null, true));
      await render(paid());
      fillValid();

      await submit();

      expect(external.go).not.toHaveBeenCalled();
      expect(navigate).toHaveBeenCalledWith(['/brewer/payments', 'p1']);
    });

    it('does not take the brewer to pay for a version without the last changes', async () => {
      api.register
        .mockReturnValueOnce(apiError(0, null))
        .mockReturnValueOnce(answer('https://pay.example.test/1', true));
      await render(paid());
      fillValid();
      await submit();
      type(beerField(0, 'abvPercent').id, '6,1');

      await submit();

      expect(external.go).not.toHaveBeenCalled();
      expect(status()).toContain('NO se han guardado');
      expect(root.querySelector('a[href="/brewer/payments/p1"]')).not.toBeNull();
    });

    it('shows the new price when it changed, to send again on purpose', async () => {
      api.register.mockReturnValue(
        apiError(409, 'urn:birrapoint:price-changed', { extensions: { pricePerBeerCents: 1000 } }),
      );
      await render(paid());
      fillValid();

      await submit();

      expect(summary().textContent!.replace(/\s/g, ' ')).toContain('10,00 €');
      expect(text()).toContain('1 × 10,00 € = 10,00 €');
      expect(beerField(0, 'beerName').value).toBe('La Primera');
    });

    it.each([
      [409, 'urn:birrapoint:payments-paused' as const, 'en pausa'],
      [
        503,
        'urn:birrapoint:payments-unavailable' as const,
        'No se ha podido abrir la página de pago',
      ],
    ])(
      'keeps what was typed when it cannot be paid: %p %p (FR-297)',
      async (code, urn, message) => {
        api.register.mockReturnValue(apiError(code, urn));
        await render(paid());
        fillValid();

        await submit();

        expect(summary().textContent).toContain(message);
        expect(beerField(0, 'beerName').value).toBe('La Primera');
      },
    );

    it('says that registration is paused instead of offering the form (FR-298)', async () => {
      await render(paid({ paymentsPaused: true }));

      expect(status()).toContain('en pausa');
      expect(root.querySelector('form')).toBeNull();
    });
  });

  it('asks to reload instead of sending consent for another version of the text', async () => {
    await render(form({ consentVersion: 'another' }));
    fillValid();

    await submit();

    expect(api.register).not.toHaveBeenCalled();
    expect(root.textContent).toContain('Recarga la página');
  });

  it('offers to retry when the form cannot be loaded', async () => {
    api.getForm.mockReturnValueOnce(apiError(0, null));
    fixture = TestBed.createComponent(BeerRegistrationComponent);
    root = fixture.nativeElement as HTMLElement;
    await settle();

    button('Reintentar')!.click();
    await settle();

    expect(root.querySelector('form')).not.toBeNull();
  });
});
