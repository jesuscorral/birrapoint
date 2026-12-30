import 'fake-indexeddb/auto';

import { ComponentFixture, TestBed } from '@angular/core/testing';
import Keycloak from 'keycloak-js';
import { of, switchMap, throwError, timer } from 'rxjs';
import type { Observable } from 'rxjs';

import { ApiError } from '../../core/api/api-error';
import { ErasureApiService } from '../../core/api/erasure-api.service';
import type { ErasurePreview } from '../../core/api/erasure-api.service';
import { ActiveRoleService } from '../../core/auth/active-role.service';
import { db } from '../../core/offline/db';
import type { DraftRow, OutboxRow } from '../../core/offline/db';
import { EraseDataComponent } from './erase-data.component';

const NOTHING_PENDING: ErasurePreview = {
  keepsAccount: false,
  blockedBy: [],
  withdrawals: [],
  paidBeers: 0,
};

describe('EraseDataComponent', () => {
  let fixture: ComponentFixture<EraseDataComponent>;
  const api = { preview: jest.fn(), erase: jest.fn() };
  const keycloak = { logout: jest.fn() };

  const text = (): string =>
    (fixture.nativeElement as HTMLElement).textContent!.replace(/\s+/g, ' ');

  async function settle(): Promise<void> {
    // IndexedDB answers in timers of its own.
    await new Promise((resolve) => setTimeout(resolve, 50));
    await fixture.whenStable();
    fixture.detectChanges();
  }

  async function press(label: string): Promise<void> {
    const buttons = [...(fixture.nativeElement as HTMLElement).querySelectorAll('button')];
    buttons.find((b) => b.textContent!.trim() === label)!.click();
    await settle();
  }

  async function type(word: string): Promise<void> {
    const input = (fixture.nativeElement as HTMLElement).querySelector('input')!;
    input.value = word;
    input.dispatchEvent(new Event('input'));
    await settle();
  }

  async function open(preview: Partial<ErasurePreview> = {}): Promise<void> {
    api.preview.mockReturnValue(of({ ...NOTHING_PENDING, ...preview }));
    fixture = TestBed.createComponent(EraseDataComponent);
    fixture.detectChanges();
    await press('Ver qué se borra');
  }

  const erase = async (word = 'BORRAR'): Promise<void> => {
    await type(word);
    await press('Borrar mis datos para siempre');
  };

  // Like HTTP, it never fails before the caller is waiting.
  const refused = (urn: ApiError['urn'], status = 409): Observable<never> =>
    timer(0).pipe(switchMap(() => throwError(() => new ApiError({ status, title: 'x', urn }))));

  beforeEach(() => {
    jest.resetAllMocks();
    api.erase.mockReturnValue(of(undefined));
    keycloak.logout.mockResolvedValue(undefined);
    TestBed.configureTestingModule({
      providers: [
        { provide: ErasureApiService, useValue: api },
        { provide: Keycloak, useValue: keycloak },
      ],
    });
  });

  it('says what goes, what stays and what cannot be recalled before asking for the word', async () => {
    await open({
      withdrawals: [
        { id: 'a', name: 'Copa Dorada', judge: true, beers: 0 },
        { id: 'b', name: 'Lupulada', judge: false, beers: 2 },
      ],
      paidBeers: 1,
    });

    expect(text()).toContain('Tu cuenta de BirraPoint. No podrás volver a entrar con ella.');
    expect(text()).toContain('«Juez anónimo»');
    expect(text()).toContain('Copa Dorada: dejas de ser juez.');
    expect(text()).toContain('Lupulada: se retiran 2 cervezas.');
    expect(text()).toContain('Has pagado 1 cerveza que se retirará.');
    expect(text()).toContain('No se puede deshacer.');
    expect(api.erase).not.toHaveBeenCalled();
  });

  it('tells an organizer that the account stays', async () => {
    await open({ keepsAccount: true });

    expect(text()).toContain('Tu cuenta sigue abierta, porque organizas concursos.');
    expect(text()).not.toContain('No podrás volver a entrar');
  });

  it('names the competitions that prevent it and offers no form', async () => {
    await open({
      blockedBy: [
        { id: 'a', name: 'Copa Dorada', reason: 'InEvaluation' },
        { id: 'b', name: 'Lupulada', reason: 'SendingResults' },
      ],
    });

    expect(text()).toContain('Copa Dorada: se está evaluando.');
    expect(text()).toContain('Lupulada: se están preparando o enviando los resultados.');
    expect((fixture.nativeElement as HTMLElement).querySelector('form')).toBeNull();
  });

  it('needs the exact word', async () => {
    await open();

    await erase('borrar');

    expect(api.erase).not.toHaveBeenCalled();
    expect(text()).toContain('Escribe BORRAR, en mayúsculas.');
  });

  it('empties the device and signs out once it is done', async () => {
    await db.drafts.put({ beerEntryId: 'entry-1' } as DraftRow);
    await db.outbox.put({ idempotencyKey: 'key-1' } as OutboxRow);
    const activeRole = TestBed.inject(ActiveRoleService);
    activeRole.setActiveRole('JUDGE');
    await open();

    await erase();

    expect(api.erase).toHaveBeenCalledWith('BORRAR');
    expect(await db.drafts.count()).toBe(0);
    expect(await db.outbox.count()).toBe(0);
    expect(activeRole.getActiveRole()).toBeNull();
    expect(keycloak.logout).toHaveBeenCalledWith({
      redirectUri: `${window.location.origin}/cuenta-borrada`,
    });
  });

  it('shows the competition when the evaluation started meanwhile', async () => {
    await open();
    api.erase.mockReturnValue(refused('urn:birrapoint:erasure-blocked'));
    api.preview.mockReturnValue(
      of({
        ...NOTHING_PENDING,
        blockedBy: [{ id: 'a', name: 'Copa Dorada', reason: 'InEvaluation' }],
      }),
    );

    await erase();

    expect(text()).toContain('No se ha borrado nada.');
    expect(text()).toContain('Copa Dorada: se está evaluando.');
    expect(keycloak.logout).not.toHaveBeenCalled();
  });

  it('says nothing was erased when a payment cannot be cancelled, and can be tried again', async () => {
    await open();
    api.erase.mockReturnValueOnce(refused('urn:birrapoint:payments-unavailable', 503));

    await erase();
    expect(text()).toContain('no hemos podido cancelarlo');
    expect(keycloak.logout).not.toHaveBeenCalled();

    await press('Borrar mis datos para siempre');
    expect(keycloak.logout).toHaveBeenCalled();
  });
});
