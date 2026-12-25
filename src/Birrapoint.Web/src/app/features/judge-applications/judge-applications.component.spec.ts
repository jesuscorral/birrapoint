import { TestBed } from '@angular/core/testing';
import type { ComponentFixture } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import Keycloak from 'keycloak-js';
import { of, throwError } from 'rxjs';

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
    ...overrides,
  };
}

describe('JudgeApplicationsComponent', () => {
  let api: { listMine: jest.Mock; withdraw: jest.Mock };
  let fixture: ComponentFixture<JudgeApplicationsComponent>;
  let element: HTMLElement;

  beforeEach(() => {
    api = { listMine: jest.fn(), withdraw: jest.fn().mockReturnValue(of(undefined)) };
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
});
