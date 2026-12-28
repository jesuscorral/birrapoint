import { TestBed } from '@angular/core/testing';
import type { ComponentFixture } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import Keycloak from 'keycloak-js';
import { of, throwError } from 'rxjs';

import { ApiError } from '../../core/api/api-error';
import { BrewerEntriesApiService } from '../../core/api/brewer-entries-api.service';
import type { MyCompetition } from '../../core/api/brewer-entries-api.service';
import { EntryPaymentsApiService } from '../../core/api/entry-payments-api.service';
import { ExternalNavigation } from '../../core/navigation/external-navigation.service';
import { BrewerEntriesComponent } from './brewer-entries.component';
import { competition, entry } from './brewer.fixtures';
import { SavedEntryNotice } from './saved-entry-notice';

describe('BrewerEntriesComponent', () => {
  const api = { listMine: jest.fn(), withdraw: jest.fn() };
  const payments = { openCheckout: jest.fn(), cancel: jest.fn() };
  const external = { go: jest.fn() };
  let fixture: ComponentFixture<BrewerEntriesComponent>;
  let root: HTMLElement;

  beforeEach(() => {
    api.listMine.mockReset();
    api.withdraw.mockReset().mockReturnValue(of(null));
    payments.openCheckout
      .mockReset()
      .mockReturnValue(of({ checkoutUrl: 'https://pay.example.test/1' }));
    payments.cancel.mockReset().mockReturnValue(of(null));
    external.go.mockReset();
    TestBed.configureTestingModule({
      providers: [
        provideRouter([]),
        { provide: BrewerEntriesApiService, useValue: api },
        { provide: EntryPaymentsApiService, useValue: payments },
        { provide: ExternalNavigation, useValue: external },
        { provide: Keycloak, useValue: { tokenParsed: { realm_access: { roles: ['BREWER'] } } } },
      ],
    });
  });

  afterEach(() => root?.remove());

  async function settle() {
    fixture.detectChanges();
    await fixture.whenStable();
    fixture.detectChanges();
  }

  async function render(list: MyCompetition[]) {
    api.listMine.mockReturnValue(of(list));
    fixture = TestBed.createComponent(BrewerEntriesComponent);
    root = fixture.nativeElement as HTMLElement;
    document.body.appendChild(root);
    await settle();
  }

  const byName = (name: string) =>
    [...root.querySelectorAll<HTMLElement>('a, button')].find(
      (e) => (e.getAttribute('aria-label') ?? e.textContent?.trim()) === name,
    );
  const status = () => root.querySelector('[role="status"]')!;

  it('shows an empty state that links to the published competitions', async () => {
    await render([]);

    expect(root.querySelector('h1')?.textContent?.trim()).toBe('Mis cervezas');
    expect(root.textContent).toContain('Todavía no tienes cervezas inscritas.');
    expect(root.querySelector('main a[href="/concursos"]')).not.toBeNull();
  });

  it('lists the beers by competition with their status and why they are locked (FR-262)', async () => {
    await render([
      competition(),
      competition({
        competitionId: 'c2',
        competitionName: 'Copa Negra',
        competitionSlug: 'copa-negra',
        canAdd: false,
        entries: [
          entry({ id: 'e2', beerName: 'La Mesa', lockedReason: 'at-table' }),
          entry({ id: 'e3', beerName: 'La Tarde', lockedReason: 'registration-closed' }),
          entry({ id: 'e4', beerName: 'La Fuera', status: 'Withdrawn', lockedReason: 'withdrawn' }),
        ],
      }),
    ]);

    const regions = [...root.querySelectorAll('section[aria-labelledby]')].map(
      (s) => root.querySelector(`#${s.getAttribute('aria-labelledby')}`)?.textContent,
    );
    expect(regions).toEqual(['Copa Dorada', 'Copa Negra']);
    expect([...root.querySelectorAll('article h3')].map((h) => h.textContent?.trim())).toEqual([
      'La Primera',
      'La Mesa',
      'La Tarde',
      'La Fuera',
    ]);

    const headings = [...root.querySelectorAll('h2')].map((h) => h.textContent?.trim());
    expect(headings).toEqual(['Copa Dorada', 'Copa Negra']);
    expect(root.textContent).toContain('18A — Blonde Ale');
    expect(root.textContent).toContain('Pale Ales');
    expect(root.textContent).toContain('Inscrita');
    expect(root.textContent).toContain('Retirada');
    expect(root.textContent).toContain('Ya está asignada a una mesa.');
    expect(root.textContent).toContain('La inscripción está cerrada');
    expect(byName('Editar La Primera')?.getAttribute('href')).toBe('/brewer/entries/e1');
    expect(byName('Ver datos de La Mesa')?.getAttribute('href')).toBe('/brewer/entries/e2');
    expect(byName('Retirar La Mesa')).toBeUndefined();
    expect(byName('Añadir cerveza a Copa Dorada')?.getAttribute('href')).toBe(
      '/concursos/copa-dorada/cervezas',
    );
    expect(byName('Añadir cerveza a Copa Negra')).toBeUndefined();
  });

  it('withdraws a beer only after confirming that it is final (FR-271)', async () => {
    await render([competition()]);

    byName('Retirar La Primera')!.click();
    await settle();
    const dialog = root.querySelector('[role="alertdialog"]')!;
    expect(dialog.textContent).toContain('no se puede deshacer');
    expect(dialog.textContent).toContain('plaza');
    expect(api.withdraw).not.toHaveBeenCalled();

    api.listMine.mockReturnValue(
      of([competition({ entries: [entry({ status: 'Withdrawn', lockedReason: 'withdrawn' })] })]),
    );
    byName('Retirar cerveza')!.click();
    await settle();

    expect(api.withdraw).toHaveBeenCalledWith('e1');
    expect(status().textContent).toContain('Has retirado La Primera.');
    expect(root.textContent).toContain('Retirada');
    expect(document.activeElement).toBe(root.querySelector('h3'));
  });

  it('says why a beer could no longer be withdrawn and shows its current state', async () => {
    api.withdraw.mockReturnValue(
      throwError(
        () =>
          new ApiError({
            status: 409,
            title: 'x',
            urn: 'urn:birrapoint:entry-locked',
            extensions: { reason: 'at-table' },
          }),
      ),
    );
    await render([competition()]);

    byName('Retirar La Primera')!.click();
    await settle();
    byName('Retirar cerveza')!.click();
    await settle();

    expect(root.querySelector('[role="alert"]')?.textContent).toContain(
      'Ya está asignada a una mesa.',
    );
    expect(api.listMine).toHaveBeenCalledTimes(2);
  });

  it('announces a saved change and focuses that beer (US63)', async () => {
    TestBed.inject(SavedEntryNotice).saved('e1');

    await render([competition()]);
    await new Promise((resolve) => setTimeout(resolve, 150));
    await settle();

    expect(status().textContent).toContain('Se han guardado los cambios.');
    expect(document.activeElement).toBe(root.querySelector('#entry-e1'));
  });

  it('names a beer without a name everywhere it is mentioned (FR-247)', async () => {
    await render([competition({ entries: [entry({ beerName: null })] })]);

    expect(root.querySelector('h3')?.textContent?.trim()).toBe('Cerveza sin nombre');
    expect(byName('Editar Cerveza sin nombre')).toBeDefined();
    byName('Retirar Cerveza sin nombre')!.click();
    await settle();
    expect(root.querySelector('[role="alertdialog"]')!.textContent).toContain(
      '«Cerveza sin nombre»',
    );
    byName('Retirar cerveza')!.click();
    await settle();

    expect(status().textContent).toContain('Has retirado Cerveza sin nombre.');
  });

  it('still says a beer was withdrawn when the list then cannot be reloaded', async () => {
    await render([competition()]);
    api.listMine.mockReturnValue(throwError(() => new Error()));

    byName('Retirar La Primera')!.click();
    await settle();
    byName('Retirar cerveza')!.click();
    await settle();

    expect(status().textContent).toContain('Has retirado La Primera.');
    expect(root.textContent).toContain('No se han podido cargar tus cervezas.');
    expect(document.activeElement).toBe(root.querySelector('h1'));
  });

  describe('beers waiting for payment (FR-305)', () => {
    const payment = {
      id: 'p1',
      status: 'Pending' as const,
      payUntil: '2027-01-10T10:31:00Z',
      canContinue: true,
    };
    const pending = (overrides = {}) =>
      competition({
        entries: [
          entry({ status: 'PendingPayment', payment, ...overrides }),
          entry({ id: 'e2', beerName: 'La Segunda', status: 'PendingPayment', payment }),
          entry({ id: 'e3', beerName: 'La Libre' }),
        ],
      });

    it('shows until when and continues in the page already open', async () => {
      await render([pending()]);

      expect(root.textContent).toContain('Pendiente de pago');
      expect(root.textContent!.replace(/\s+/g, ' ')).toMatch(/10 de enero.*\d{2}:31/);
      byName('Continuar al pago de La Primera')!.click();
      await settle();

      expect(payments.openCheckout).toHaveBeenCalledWith('p1');
      expect(external.go).toHaveBeenCalledWith('https://pay.example.test/1');
    });

    it('can be used again when the browser brings the page back', async () => {
      await render([pending()]);
      byName('Continuar al pago de La Primera')!.click();
      await settle();
      const busy = () => root.querySelectorAll('[aria-busy="true"], button:disabled').length;
      expect(busy()).toBeGreaterThan(0);

      window.dispatchEvent(new Event('pageshow'));
      await settle();

      expect(busy()).toBe(0);
    });

    it('withdraws every beer of the payment together, after naming them (FR-303)', async () => {
      await render([pending()]);

      byName('Retirar La Primera')!.click();
      await settle();
      const dialog = root.querySelector('[role="alertdialog"]')!;
      expect(dialog.textContent).toContain('La Primera');
      expect(dialog.textContent).toContain('La Segunda');
      expect(dialog.textContent).not.toContain('La Libre');
      byName('Retirar cervezas')!.click();
      await settle();

      expect(payments.cancel).toHaveBeenCalledWith('p1');
      expect(api.withdraw).not.toHaveBeenCalled();
      expect(status().textContent).toContain('Has retirado');
    });

    it('says that a payment made meanwhile cannot be cancelled', async () => {
      payments.cancel.mockReturnValue(
        throwError(
          () =>
            new ApiError({
              status: 409,
              title: 'x',
              urn: 'urn:birrapoint:payment-not-pending',
              extensions: { status: 'Paid' },
            }),
        ),
      );
      await render([pending()]);

      byName('Retirar La Primera')!.click();
      await settle();
      byName('Retirar cervezas')!.click();
      await settle();

      expect(root.querySelector('[role="alert"]')!.textContent).toContain('se está confirmando');
    });

    it('can still be paid or withdrawn when registration has closed', async () => {
      await render([pending({ lockedReason: 'registration-closed' })]);

      expect(byName('Continuar al pago de La Primera')).toBeDefined();
      expect(byName('Retirar La Primera')).toBeDefined();
      expect(byName('Ver datos de La Primera')).toBeDefined();
    });

    it('shows an expired one without actions', async () => {
      await render([
        competition({
          entries: [
            entry({
              status: 'Expired',
              lockedReason: 'expired',
              payment: { ...payment, canContinue: false },
            }),
          ],
        }),
      ]);

      expect(root.textContent).toContain('Caducada');
      expect(root.textContent).toContain('su plaza quedó libre');
      expect(byName('Retirar La Primera')).toBeUndefined();
      expect(byName('Continuar al pago de La Primera')).toBeUndefined();
    });
  });

  describe('beers already charged', () => {
    const charged = (status: 'Paid' | 'RefundDue') => ({
      id: 'p1',
      status,
      payUntil: '2027-01-10T10:31:00Z',
      canContinue: false,
    });

    it('warns that the money of a paid beer is not returned automatically (FR-321)', async () => {
      await render([competition({ entries: [entry({ payment: charged('Paid') })] })]);

      byName('Retirar La Primera')!.click();
      await settle();

      expect(root.querySelector('[role="alertdialog"]')!.textContent).toContain(
        'no se devuelve automáticamente',
      );
      byName('Retirar cerveza')!.click();
      await settle();
      expect(api.withdraw).toHaveBeenCalledWith('e1');
    });

    it('says nothing about money when registering was free', async () => {
      await render([competition()]);

      byName('Retirar La Primera')!.click();
      await settle();

      expect(root.querySelector('[role="alertdialog"]')!.textContent).not.toContain('dinero');
    });

    it('says that the money of one that was not registered has to be returned (FR-320)', async () => {
      await render([
        competition({
          entries: [
            entry({ status: 'Expired', lockedReason: 'expired', payment: charged('RefundDue') }),
          ],
        }),
      ]);

      expect(root.textContent).toContain('devolverte el dinero');
      expect(root.textContent).not.toContain('El plazo para pagarla terminó');
      expect(byName('Ver el pago de La Primera')?.getAttribute('href')).toBe('/brewer/payments/p1');
      expect(byName('Continuar al pago de La Primera')).toBeUndefined();
      expect(byName('Retirar La Primera')).toBeUndefined();
    });
  });

  it('offers to retry when the list cannot be loaded', async () => {
    api.listMine.mockReturnValueOnce(throwError(() => new Error())).mockReturnValue(of([]));
    fixture = TestBed.createComponent(BrewerEntriesComponent);
    root = fixture.nativeElement as HTMLElement;
    document.body.appendChild(root);
    await settle();

    byName('Reintentar')!.click();
    await settle();

    expect(root.textContent).toContain('Todavía no tienes cervezas inscritas.');
    expect(document.activeElement).toBe(root.querySelector('h1'));
  });
});
