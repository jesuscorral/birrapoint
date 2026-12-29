import { TestBed } from '@angular/core/testing';
import type { ComponentFixture } from '@angular/core/testing';
import { ActivatedRoute, convertToParamMap, provideRouter } from '@angular/router';
import Keycloak from 'keycloak-js';
import { of, throwError } from 'rxjs';

import { ApiError } from '../../core/api/api-error';
import { EntryPaymentsApiService } from '../../core/api/entry-payments-api.service';
import type { EntryPayment } from '../../core/api/entry-payments-api.service';
import { ExternalNavigation } from '../../core/navigation/external-navigation.service';
import { BrewerPaymentComponent } from './brewer-payment.component';

function payment(overrides: Partial<EntryPayment> = {}): EntryPayment {
  return {
    id: 'p1',
    competitionName: 'Copa Dorada',
    competitionSlug: 'copa-dorada',
    status: 'Pending',
    beers: [
      { id: 'e1', beerName: 'La Primera' },
      { id: 'e2', beerName: 'La Segunda' },
    ],
    pricePerBeerCents: 850,
    totalCents: 1700,
    currency: 'EUR',
    payUntil: '2027-01-10T10:31:00Z',
    canContinue: true,
    ...overrides,
  };
}

const refusal = (
  status: number,
  urn: ApiError['urn'] = null,
  extensions: Record<string, unknown> = {},
) => throwError(() => new ApiError({ status, title: 'x', urn, extensions }));

describe('BrewerPaymentComponent', () => {
  const api = { get: jest.fn(), openCheckout: jest.fn(), cancel: jest.fn() };
  const external = { go: jest.fn() };
  let query: Record<string, string>;
  let fixture: ComponentFixture<BrewerPaymentComponent>;
  let root: HTMLElement;

  beforeEach(() => {
    jest.useFakeTimers();
    query = {};
    api.get.mockReset().mockReturnValue(of(payment()));
    api.openCheckout.mockReset().mockReturnValue(of({ checkoutUrl: 'https://pay.example.test/1' }));
    api.cancel.mockReset().mockReturnValue(of(null));
    external.go.mockReset();
    TestBed.configureTestingModule({
      providers: [
        provideRouter([]),
        { provide: EntryPaymentsApiService, useValue: api },
        { provide: ExternalNavigation, useValue: external },
        { provide: Keycloak, useValue: { tokenParsed: { realm_access: { roles: ['BREWER'] } } } },
        {
          provide: ActivatedRoute,
          useFactory: () => ({
            snapshot: {
              paramMap: convertToParamMap({ id: 'p1' }),
              queryParamMap: convertToParamMap(query),
            },
          }),
        },
      ],
    });
  });

  afterEach(() => {
    fixture?.destroy();
    root?.remove();
    jest.useRealTimers();
  });

  function pass(milliseconds: number) {
    jest.advanceTimersByTime(milliseconds);
    fixture.detectChanges();
  }

  function render() {
    fixture = TestBed.createComponent(BrewerPaymentComponent);
    root = fixture.nativeElement as HTMLElement;
    document.body.appendChild(root);
    fixture.detectChanges();
    // Live regions are filled a moment after they are in the page.
    pass(500);
  }

  const text = () => root.textContent!.replace(/\s+/g, ' ');
  const status = () => root.querySelector('[role="status"]')!.textContent!;
  const button = (name: string) =>
    [...root.querySelectorAll('button')].find((b) => b.textContent?.trim() === name);

  function press(name: string) {
    button(name)!.click();
    fixture.detectChanges();
  }

  it('shows the beers, the amount and until when the places are kept (FR-304)', () => {
    query = { checkout: 'cancel' };

    render();

    expect(text()).toContain('Copa Dorada');
    expect(text()).toContain('La Primera');
    expect(text()).toContain('La Segunda');
    expect(text()).toContain('2 × 8,50 € = 17,00 €');
    expect(status()).toContain('pendiente');
    expect(text()).toMatch(/10 de enero.*\d{2}:31/);
    expect(button('Continuar al pago')).toBeDefined();
  });

  it('waits for the confirmation after paying, without claiming it earlier', () => {
    query = { checkout: 'success' };
    render();

    expect(status()).toContain('Estamos esperando la confirmación');
    expect(status()).not.toContain('Pago confirmado');

    api.get.mockReturnValue(of(payment({ status: 'Paid', canContinue: false })));
    pass(3000);

    expect(status()).toContain('Pago confirmado');
    expect(button('Continuar al pago')).toBeUndefined();
    expect(button('Retirar las cervezas')).toBeUndefined();
    const calls = api.get.mock.calls.length;
    pass(30_000);
    expect(api.get).toHaveBeenCalledTimes(calls);
  });

  it('stops asking after two minutes and offers to check again', () => {
    render();

    pass(130_000);
    const calls = api.get.mock.calls.length;
    expect(calls).toBeLessThanOrEqual(42);
    pass(60_000);
    expect(api.get).toHaveBeenCalledTimes(calls);

    press('Comprobar ahora');
    expect(api.get).toHaveBeenCalledTimes(calls + 1);
    pass(3000);
    expect(api.get).toHaveBeenCalledTimes(calls + 2);
  });

  it('no longer promises to update by itself once it stopped asking', () => {
    query = { checkout: 'success' };
    render();

    pass(130_000);

    expect(status()).not.toContain('se actualizará sola');
    expect(status()).toContain('no tienes que hacerlo otra vez');
    press('Comprobar ahora');
    expect(status()).toContain('se actualizará sola');
  });

  it('keeps what it shows when one of the checks fails', () => {
    render();
    api.get.mockReturnValueOnce(refusal(0));

    pass(3000);

    expect(text()).toContain('La Primera');
    pass(3000);
    expect(api.get).toHaveBeenCalledTimes(3);
  });

  it('goes to the page of Stripe already open (FR-302)', () => {
    render();

    press('Continuar al pago');

    expect(api.openCheckout).toHaveBeenCalledWith('p1');
    expect(external.go).toHaveBeenCalledWith('https://pay.example.test/1');
  });

  it('offers to register again once expired, but not to who already paid', () => {
    api.get.mockReturnValue(of(payment({ status: 'Expired', canContinue: false })));

    render();

    expect(status()).toContain('caducado');
    expect(status()).toContain('no pagues otra vez');
    expect(button('Continuar al pago')).toBeUndefined();
    expect(root.querySelector('a[href="/concursos/copa-dorada/cervezas"]')).not.toBeNull();
  });

  it('says that a charge without beers will be returned, and never suggests paying again (FR-320)', () => {
    api.get.mockReturnValue(of(payment({ status: 'RefundDue', canContinue: false })));

    render();

    expect(status()).toContain('no se han inscrito');
    expect(status()).toContain('devolverte el dinero');
    expect(button('Continuar al pago')).toBeUndefined();
    expect(button('Retirar las cervezas')).toBeUndefined();
    expect(root.querySelector('a[href="/concursos/copa-dorada/cervezas"]')).toBeNull();
  });

  it('shows the new state when the time to pay ended before continuing', () => {
    render();
    api.openCheckout.mockReturnValue(refusal(409, 'urn:birrapoint:payment-expired'));
    api.get.mockReturnValue(of(payment({ status: 'Expired', canContinue: false })));

    press('Continuar al pago');

    expect(external.go).not.toHaveBeenCalled();
    expect(status()).toContain('caducado');
  });

  it('withdraws all the beers, named before confirming (FR-303)', () => {
    render();

    press('Retirar las cervezas');
    const dialog = root.querySelector('[role="alertdialog"]')!;
    expect(dialog.textContent).toContain('La Primera');
    expect(dialog.textContent).toContain('La Segunda');
    expect(api.cancel).not.toHaveBeenCalled();

    api.get.mockReturnValue(of(payment({ status: 'Cancelled', canContinue: false })));
    press('Retirar cervezas');

    expect(api.cancel).toHaveBeenCalledWith('p1');
    expect(status()).toContain('retirado');
  });

  it.each([
    [refusal(409, 'urn:birrapoint:payment-not-pending', { status: 'Paid' }), 'se está confirmando'],
    [refusal(503, 'urn:birrapoint:payments-unavailable'), 'No se han retirado las cervezas'],
    [
      refusal(409, 'urn:birrapoint:payment-not-pending', { status: 'RefundDue' }),
      'ya no está pendiente',
    ],
  ])('says why the beers were not withdrawn', (answer, message) => {
    render();
    api.cancel.mockReturnValue(answer);

    press('Retirar las cervezas');
    press('Retirar cervezas');

    expect(root.querySelector('[role="alert"]')!.textContent).toContain(message);
  });

  it('says the same for an unknown payment and for the one of another brewer (FR-306)', () => {
    api.get.mockReturnValue(refusal(404));

    render();

    expect(status()).toContain('Este pago no existe');
    expect(root.querySelector('a[href="/brewer/entries"]')).not.toBeNull();
  });

  it('offers to retry when it cannot be loaded', () => {
    api.get.mockReturnValueOnce(refusal(0));
    render();

    press('Reintentar');

    expect(text()).toContain('La Primera');
  });
});
