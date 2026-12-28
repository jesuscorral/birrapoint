import { TestBed } from '@angular/core/testing';
import type { ComponentFixture } from '@angular/core/testing';
import { ActivatedRoute, convertToParamMap, provideRouter, Router } from '@angular/router';
import Keycloak from 'keycloak-js';
import { of, Subject, throwError } from 'rxjs';

import { ApiError } from '../../core/api/api-error';
import { PaymentAccountApiService } from '../../core/api/payment-account-api.service';
import type { PaymentAccountStatus } from '../../core/api/payment-account-api.service';
import { ExternalNavigation } from '../../core/navigation/external-navigation.service';
import { OrganizerPaymentsComponent } from './organizer-payments.component';

const status = (
  connected: boolean,
  detailsSubmitted: boolean,
  chargesEnabled: boolean,
): PaymentAccountStatus => ({ connected, detailsSubmitted, chargesEnabled });

const NONE = status(false, false, false);
const INCOMPLETE = status(true, false, false);
const REVIEW = status(true, true, false);
const READY = status(true, true, true);

const failure = (urn: ApiError['urn'], extensions = {}, status = 503) =>
  throwError(() => new ApiError({ status, title: 'x', urn, extensions }));

describe('OrganizerPaymentsComponent', () => {
  const api = { get: jest.fn(), connect: jest.fn(), refresh: jest.fn() };
  const external = { go: jest.fn() };
  let fixture: ComponentFixture<OrganizerPaymentsComponent>;
  let root: HTMLElement;
  let navigate: jest.SpyInstance;

  afterEach(() => root?.remove());

  async function settle() {
    fixture.detectChanges();
    await fixture.whenStable();
    fixture.detectChanges();
  }

  async function render(outcome?: string) {
    TestBed.configureTestingModule({
      providers: [
        provideRouter([]),
        { provide: PaymentAccountApiService, useValue: api },
        { provide: ExternalNavigation, useValue: external },
        {
          provide: ActivatedRoute,
          useValue: { snapshot: { queryParamMap: convertToParamMap({ stripe: outcome }) } },
        },
        {
          provide: Keycloak,
          useValue: { tokenParsed: { realm_access: { roles: ['ORGANIZER'] } } },
        },
      ],
    });
    navigate = jest.spyOn(TestBed.inject(Router), 'navigate').mockResolvedValue(true);
    fixture = TestBed.createComponent(OrganizerPaymentsComponent);
    root = fixture.nativeElement as HTMLElement;
    document.body.appendChild(root);
    await settle();
  }

  beforeEach(() => {
    jest.resetAllMocks();
    api.get.mockReturnValue(of(NONE));
  });

  const button = (name: string) =>
    [...root.querySelectorAll('button')].find((b) => b.textContent?.trim() === name);
  const text = () => root.textContent ?? '';

  it.each([
    [NONE, 'Sin conectar', 'Conectar con Stripe'],
    [INCOMPLETE, 'Incompleta', 'Continuar en Stripe'],
    [REVIEW, 'En revisión', 'Continuar en Stripe'],
    [READY, 'Lista para cobrar', undefined],
  ])('says each status in words, with the action that applies', async (value, words, action) => {
    api.get.mockReturnValue(of(value));
    await render();

    expect(root.querySelector('.state')?.textContent).toContain(words);
    if (action) {
      expect(button(action)).toBeDefined();
    } else {
      expect(button('Conectar con Stripe') ?? button('Continuar en Stripe')).toBeUndefined();
    }
  });

  it('says that the account is for Spain before going to Stripe (FR-288)', async () => {
    await render();

    expect(text()).toContain('España');
    expect(text()).toContain('no se puede cambiar');
  });

  it('goes to the page of Stripe with one press', async () => {
    const answer = new Subject<{ url: string }>();
    api.connect.mockReturnValue(answer);
    await render();

    button('Conectar con Stripe')!.click();
    await settle();
    button('Conectar con Stripe')!.click();
    expect(api.connect).toHaveBeenCalledTimes(1);
    answer.next({ url: 'https://connect.stripe.com/setup/x' });

    expect(external.go).toHaveBeenCalledWith('https://connect.stripe.com/setup/x');
  });

  it('can be used again when the browser brings the page back', async () => {
    api.connect.mockReturnValue(of({ url: 'https://connect.stripe.com/setup/x' }));
    await render();
    button('Conectar con Stripe')!.click();
    await settle();

    window.dispatchEvent(new Event('pageshow'));
    await settle();
    button('Conectar con Stripe')!.click();

    expect(api.connect).toHaveBeenCalledTimes(2);
  });

  it('asks Stripe for the status on returning and cleans the address (FR-282)', async () => {
    api.refresh.mockReturnValue(of({ ...READY, refreshed: true }));
    await render('return');

    expect(text()).toContain('Lista para cobrar');
    expect(api.get).not.toHaveBeenCalled();
    expect(navigate).toHaveBeenCalledWith(
      [],
      expect.objectContaining({ queryParams: {}, replaceUrl: true }),
    );
  });

  it('says when Stripe could not be asked and shows the last status', async () => {
    api.refresh.mockReturnValue(of({ ...INCOMPLETE, refreshed: false }));
    await render('return');

    expect(text()).toContain('Incompleta');
    expect(text()).toContain('último estado conocido');
  });

  it('shows the stored status when the refresh fails', async () => {
    api.refresh.mockReturnValue(failure(null));
    api.get.mockReturnValue(of(REVIEW));
    await render('return');

    expect(text()).toContain('En revisión');
  });

  it('explains an expired link and offers a new one, without leaving alone', async () => {
    api.refresh.mockReturnValue(of({ ...INCOMPLETE, refreshed: true }));
    await render('expired');

    expect(root.querySelector('[role="alert"]')?.textContent).toContain('caducado');
    expect(button('Continuar en Stripe')).toBeDefined();
    expect(api.connect).not.toHaveBeenCalled();
  });

  it('asks Stripe for the status also when the link had already been used (FR-282)', async () => {
    api.refresh.mockReturnValue(of({ ...READY, refreshed: true }));
    await render('expired');

    expect(text()).toContain('Lista para cobrar');
    expect(root.querySelector('[role="alert"]')?.textContent).not.toContain('botón');
    expect(api.get).not.toHaveBeenCalled();
  });

  it('updates the status on request while under review', async () => {
    api.get.mockReturnValue(of(REVIEW));
    api.refresh.mockReturnValue(of({ ...READY, refreshed: true }));
    await render();

    button('Actualizar estado')!.click();
    await settle();

    expect(text()).toContain('Lista para cobrar');
  });

  it('shows an error with a retry, and not "Sin conectar", when the status cannot be loaded', async () => {
    api.get.mockReturnValueOnce(failure(null));
    await render();
    expect(text()).not.toContain('Sin conectar');
    expect(root.querySelector('[role="alert"]')?.textContent).toContain('No se ha podido cargar');

    button('Reintentar')!.click();
    await settle();

    expect(text()).toContain('Sin conectar');
  });

  it.each([
    [
      'urn:birrapoint:payments-unavailable' as const,
      { retryable: true },
      'Inténtalo de nuevo',
      true,
    ],
    [
      'urn:birrapoint:payments-unavailable' as const,
      { retryable: false },
      'no están disponibles',
      false,
    ],
    ['urn:birrapoint:email-not-verified' as const, {}, 'Verifica tu dirección de correo', true],
    [null, {}, 'Espera un minuto', true, 429],
    [null, {}, 'Inténtalo de nuevo', true],
  ])(
    'stays on the page with a message when connecting fails: %s %j',
    async (urn, extra, message, again, code = 503) => {
      api.connect.mockReturnValue(failure(urn, extra, code));
      await render();

      button('Conectar con Stripe')!.click();
      await settle();

      expect(root.querySelector('[role="alert"]')?.textContent).toContain(message);
      expect(button('Conectar con Stripe') !== undefined).toBe(again);
      expect(external.go).not.toHaveBeenCalled();
    },
  );
});
