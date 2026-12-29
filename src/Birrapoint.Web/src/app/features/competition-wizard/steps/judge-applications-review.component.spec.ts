import { TestBed } from '@angular/core/testing';
import type { ComponentFixture } from '@angular/core/testing';
import { of, Subject, throwError } from 'rxjs';

import { ApiError } from '../../../core/api/api-error';
import { JudgeApplicationsApiService } from '../../../core/api/judge-applications-api.service';
import type { JudgeApplicationReview } from '../../../core/api/judge-applications-api.service';
import { JudgeApplicationsReviewComponent } from './judge-applications-review.component';

function item(overrides: Partial<JudgeApplicationReview> = {}): JudgeApplicationReview {
  return {
    id: 'a1',
    displayName: 'Ana García',
    email: 'ana@example.com',
    bjcpRank: 'Certificado',
    bjcpId: 'E1234',
    preferredCategory: 'Lagers',
    preferences: 'Sábados',
    allergies: null,
    status: 'Pending',
    submittedAt: '2027-01-02T10:00:00Z',
    decidedAt: null,
    ...overrides,
  };
}

function conflict(urn: ApiError['urn'], extensions?: Record<string, unknown>) {
  return throwError(() => new ApiError({ status: 409, title: 'Conflict', urn, extensions }));
}

describe('JudgeApplicationsReviewComponent', () => {
  let api: { list: jest.Mock; decide: jest.Mock };
  let fixture: ComponentFixture<JudgeApplicationsReviewComponent>;
  let element: HTMLElement;
  let hasAccepted: jest.Mock;

  beforeEach(() => {
    api = { list: jest.fn(), decide: jest.fn().mockReturnValue(of(undefined)) };
    TestBed.configureTestingModule({
      providers: [{ provide: JudgeApplicationsApiService, useValue: api }],
    });
  });

  afterEach(() => element?.remove());

  async function settle() {
    await fixture.whenStable();
    fixture.detectChanges();
  }

  async function render(items: JudgeApplicationReview[], readOnly = false) {
    api.list.mockReturnValue(of(items));
    fixture = TestBed.createComponent(JudgeApplicationsReviewComponent);
    fixture.componentRef.setInput('competitionId', 'c1');
    fixture.componentRef.setInput('readOnly', readOnly);
    hasAccepted = jest.fn();
    fixture.componentInstance.hasAcceptedChange.subscribe(hasAccepted);
    element = fixture.nativeElement as HTMLElement;
    document.body.appendChild(element);
    fixture.detectChanges();
    await settle();
  }

  const button = (name: string) =>
    element.querySelector<HTMLButtonElement>(`button[aria-label="${name}"]`);
  const rows = () => [...element.querySelectorAll('tbody tr')];

  async function click(name: string) {
    button(name)!.click();
    await settle();
  }

  it('shows each applicant with data and status (FR-223)', async () => {
    await render([item()]);

    expect(element.querySelector('h2')?.textContent?.trim()).toBe('Solicitudes de jueces');
    const text = rows()[0].textContent;
    for (const value of [
      'Ana García',
      'ana@example.com',
      'Certificado',
      'E1234',
      'Lagers',
      'Sábados',
      'Pendiente',
    ]) {
      expect(text).toContain(value);
    }
  });

  it('accepts and then allows the change of decision, keeping focus on the applicant (FR-221)', async () => {
    await render([item()]);

    await click('Aceptar a Ana García');

    expect(api.decide).toHaveBeenCalledWith('c1', 'a1', 'Accepted');
    expect(rows()[0].textContent).toContain('Aceptada');
    expect(button('Aceptar a Ana García')).toBeNull();
    expect(element.querySelector('[role="status"]')?.textContent).toContain('aceptada');
    expect(document.activeElement?.textContent).toContain('Ana García');
    expect(hasAccepted).toHaveBeenLastCalledWith(true);

    await click('Rechazar a Ana García');

    expect(api.decide).toHaveBeenLastCalledWith('c1', 'a1', 'Rejected');
    expect(rows()[0].textContent).toContain('Rechazada');
    expect(button('Aceptar a Ana García')).not.toBeNull();
  });

  it('offers no decision for a withdrawn application', async () => {
    await render([item({ status: 'Withdrawn' })]);

    expect(rows()[0].querySelectorAll('button').length).toBe(0);
  });

  it('names the tables of a seated judge who cannot be rejected (FR-221)', async () => {
    api.decide.mockReturnValue(
      conflict('urn:birrapoint:judge-seated', {
        tables: [
          { id: 't1', name: 'Mesa 1' },
          { id: 't2', name: 'Mesa 2' },
        ],
      }),
    );
    await render([item({ status: 'Accepted' })]);

    await click('Rechazar a Ana García');

    const alert = element.querySelector('[role="alert"]')?.textContent;
    expect(alert).toContain('Ana García');
    expect(alert).toContain('Mesa 1, Mesa 2');
    expect(rows()[0].textContent).toContain('Aceptada');
    expect(hasAccepted).toHaveBeenCalledTimes(1);
  });

  it('removes the actions once the selection is frozen (FR-220)', async () => {
    api.decide.mockReturnValue(conflict('urn:birrapoint:selection-frozen'));
    await render([item()]);

    await click('Aceptar a Ana García');

    expect(element.querySelector('[role="alert"]')?.textContent).toContain(
      'selección de jueces está cerrada',
    );
    expect(element.querySelectorAll('tbody button').length).toBe(0);
  });

  it('reloads when the application was withdrawn meanwhile', async () => {
    api.decide.mockReturnValue(conflict('urn:birrapoint:invalid-state-transition'));
    await render([item()]);
    api.list.mockReturnValue(of([item({ status: 'Withdrawn' })]));

    await click('Aceptar a Ana García');

    expect(element.querySelector('[role="alert"]')?.textContent).toContain('retirado');
    expect(rows()[0].textContent).toContain('Retirada');
  });

  it('has no actions in the read-only wizard', async () => {
    await render([item()], true);

    expect(element.querySelectorAll('tbody button').length).toBe(0);
  });

  it('keeps its live regions empty until something happens and says when there are none', async () => {
    await render([]);

    expect(element.querySelector('[role="status"]')?.textContent?.trim()).toBe('');
    expect(element.querySelector('[role="alert"]')?.textContent?.trim()).toBe('');
    expect(element.textContent).toContain('Todavía no hay solicitudes.');
  });

  it('says the email is taken when the reloaded application was not withdrawn', async () => {
    api.decide.mockReturnValue(conflict('urn:birrapoint:invalid-state-transition'));
    await render([item()]);

    await click('Aceptar a Ana García');

    const alert = element.querySelector('[role="alert"]')?.textContent;
    expect(alert).toContain(
      'Otro juez aceptado de esta competición ya usa el correo ana@example.com',
    );
    expect(alert).not.toContain('retirado');
    expect(document.activeElement?.textContent).toContain('Ana García');
  });

  it('shows what was declared and never claims there are no allergies (FR-256, FR-258)', async () => {
    await render([
      item({ allergies: { allergens: ['Gluten'], other: 'Histamina' } }),
      item({ id: 'a2', displayName: 'Luis' }),
    ]);

    expect(rows()[0].textContent).toContain('Cereales que contienen gluten, Otros: Histamina');
    expect(rows()[1].textContent).toContain('No declaradas');
    expect(element.textContent?.toLowerCase()).not.toContain('sin alergias');
  });

  it.each(['Rejected', 'Withdrawn'] as const)(
    'does not claim anything about the declaration of a %s application (FR-256)',
    async (status) => {
      await render([item({ status })]);

      expect(rows()[0].textContent).toContain('No se muestran');
      expect(rows()[0].textContent).not.toContain('No declaradas');
    },
  );

  it('hides the declaration of a just rejected application', async () => {
    await render([item({ allergies: { allergens: ['Gluten'], other: null } })]);

    await click('Rechazar a Ana García');

    expect(rows()[0].textContent).toContain('No se muestran');
    expect(rows()[0].textContent).not.toContain('gluten');
  });

  it('reads the declaration of a rejected application once it is accepted', async () => {
    await render([item({ status: 'Rejected' })]);
    const reload = new Subject<JudgeApplicationReview[]>();
    api.list.mockReturnValue(reload);

    await click('Aceptar a Ana García');

    expect(rows()[0].textContent).not.toContain('No declaradas');
    expect(button('Rechazar a Ana García')!.disabled).toBe(true);

    reload.next([item({ status: 'Accepted', allergies: { allergens: ['Gluten'], other: null } })]);
    await settle();

    expect(rows()[0].textContent).toContain('Cereales que contienen gluten');
    expect(button('Rechazar a Ana García')!.disabled).toBe(false);
  });

  it('does not bring back the old row while retrying a failed reload', async () => {
    await render([item({ status: 'Rejected' })]);
    api.list.mockReturnValue(throwError(() => new Error('offline')));
    await click('Aceptar a Ana García');
    api.list.mockReturnValue(new Subject<JudgeApplicationReview[]>());

    [...element.querySelectorAll('button')]
      .find((b) => b.textContent?.trim() === 'Reintentar')!
      .click();
    await settle();

    expect(element.textContent).not.toContain('No declaradas');
    expect(element.textContent).toContain('Cargando solicitudes');
  });
});
