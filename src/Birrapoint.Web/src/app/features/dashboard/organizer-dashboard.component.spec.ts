import { provideRouter } from '@angular/router';
import type { ComponentFixture } from '@angular/core/testing';
import { TestBed } from '@angular/core/testing';
import Keycloak from 'keycloak-js';
import { of, throwError } from 'rxjs';

import { ApiError, toApiError } from '../../core/api/api-error';
import { OrganizerDashboardComponent } from './organizer-dashboard.component';
import { CompetitionsApiService } from '../../core/api/competitions-api.service';
import type { CompetitionSummary } from '../../core/api/competitions-api.service';

function competitionFixture(overrides: Partial<CompetitionSummary> = {}): CompetitionSummary {
  return {
    id: 'c1',
    name: 'Golden Ale Cup',
    venue: 'Town Hall',
    startDate: '2026-08-01',
    endDate: '2026-08-02',
    state: 'Draft',
    slug: null,
    ...overrides,
  };
}

function findButtonByText(root: Element, text: string): HTMLButtonElement {
  const buttons = Array.from(root.querySelectorAll('button')) as HTMLButtonElement[];
  const button = buttons.find((candidate) => candidate.textContent?.trim() === text);
  if (!button) {
    throw new Error(`Button with text "${text}" not found`);
  }
  return button;
}

function clickAdvance(fixture: ComponentFixture<OrganizerDashboardComponent>, label: string): void {
  findButtonByText(fixture.nativeElement as Element, label).click();
  fixture.detectChanges();
}

function clickConfirm(fixture: ComponentFixture<OrganizerDashboardComponent>): void {
  findButtonByText(fixture.nativeElement as Element, 'Confirmar').click();
  fixture.detectChanges();
}

describe('OrganizerDashboardComponent', () => {
  let fakeApi: { list: jest.Mock; changeState: jest.Mock };
  let fakeKeycloak: { logout: jest.Mock; tokenParsed?: { realm_access?: { roles: string[] } } };

  beforeEach(() => {
    sessionStorage.clear();
    fakeApi = {
      list: jest.fn().mockReturnValue(of([competitionFixture()])),
      changeState: jest.fn().mockReturnValue(of({ state: 'Active' })),
    };
    fakeKeycloak = { logout: jest.fn(), tokenParsed: { realm_access: { roles: ['ORGANIZER'] } } };
    TestBed.configureTestingModule({
      providers: [
        { provide: CompetitionsApiService, useValue: fakeApi },
        { provide: Keycloak, useValue: fakeKeycloak },
        provideRouter([]),
      ],
    });
  });

  function createComponent() {
    const fixture = TestBed.createComponent(OrganizerDashboardComponent);
    fixture.detectChanges();
    return fixture;
  }

  it('renders the shared page shell topbar', () => {
    const fixture = createComponent();

    expect(fixture.nativeElement.querySelector('header')).not.toBeNull();
    expect(fixture.nativeElement.querySelectorAll('main').length).toBe(1);
  });

  it('loads and renders each competition with its name, venue, dates, and state', () => {
    const fixture = createComponent();

    expect(fakeApi.list).toHaveBeenCalled();
    const text = fixture.nativeElement.textContent as string;
    expect(text).toContain('Golden Ale Cup');
    expect(text).toContain('Town Hall');
    expect(text).toContain('2026-08-01');
    expect(text).toContain('2026-08-02');
    expect(text).toContain('Borrador');
  });

  it('links a Draft competition to the setup wizard', () => {
    const fixture = createComponent();

    const link = fixture.nativeElement.querySelector('a[href="/organizer/competitions/c1"]');
    expect(link).not.toBeNull();
  });

  it('links an Active competition to the wizard, step 6 (tables)', () => {
    fakeApi.list.mockReturnValue(of([competitionFixture({ state: 'Active' })]));
    const fixture = createComponent();

    const link = fixture.nativeElement.querySelector('a[href="/organizer/competitions/c1?step=6"]');
    expect(link).not.toBeNull();
  });

  it.each(['InEvaluation', 'Finalized'] as const)(
    'links a %s competition to the live monitoring dashboard',
    (state) => {
      fakeApi.list.mockReturnValue(of([competitionFixture({ state })]));
      const fixture = createComponent();

      const link = fixture.nativeElement.querySelector(
        'a[href="/organizer/competitions/c1/monitor"]',
      );
      expect(link).not.toBeNull();
    },
  );

  it('shows an empty state with a create action when the organizer has no competitions', () => {
    fakeApi.list.mockReturnValue(of([]));
    const fixture = createComponent();

    const text = fixture.nativeElement.textContent as string;
    expect(text).toContain('Todavía no hay competiciones');
    const link = fixture.nativeElement.querySelector('a[href="/organizer/competitions/new"]');
    expect(link).not.toBeNull();
  });

  it('surfaces an error message when loading competitions fails', () => {
    fakeApi.list.mockReturnValue(
      throwError(
        () => new ApiError({ status: 500, title: 'Ha ocurrido un error inesperado.', urn: null }),
      ),
    );
    const fixture = createComponent();

    const alert = fixture.nativeElement.querySelector('[role="alert"]');
    expect(alert?.textContent).toContain('Ha ocurrido un error inesperado.');
  });

  it('always shows a "New competition" action, whether or not there are competitions', () => {
    const fixture = createComponent();

    const link = fixture.nativeElement.querySelector('a[href="/organizer/competitions/new"]');
    expect(link).not.toBeNull();
    expect(link.textContent).toContain('Nueva competición');
  });

  // Settings link / Cambiar rol / Log out moved into BpPageShellComponent itself (Session
  // 2026-09-20 — every screen gets these now, not just this one) — covered generically by
  // bp-page-shell.component.spec.ts instead of duplicated here.

  describe('advance-state action (FR-051)', () => {
    it.each([
      ['Draft', 'Publicar'],
      ['Active', 'Iniciar evaluación'],
      ['InEvaluation', 'Finalizar'],
    ] as const)('shows a "%s" state as "%s"', (state, label) => {
      fakeApi.list.mockReturnValue(of([competitionFixture({ state })]));
      const fixture = createComponent();

      expect(() => findButtonByText(fixture.nativeElement as Element, label)).not.toThrow();
    });

    it('renders no advance-state control for a Finalized competition', () => {
      fakeApi.list.mockReturnValue(of([competitionFixture({ state: 'Finalized' })]));
      const fixture = createComponent();

      const buttons = Array.from(
        (fixture.nativeElement as Element).querySelectorAll('button'),
      ) as HTMLButtonElement[];
      const advanceLabels = ['Publicar', 'Iniciar evaluación', 'Finalizar'];
      expect(
        buttons.some((button) => advanceLabels.includes(button.textContent?.trim() ?? '')),
      ).toBe(false);
    });

    it('renders the navigation link and the advance control as independent siblings, not nested', () => {
      const fixture = createComponent();

      const link = fixture.nativeElement.querySelector('a.competition-list-item');
      expect(link.querySelector('button')).toBeNull();

      const advanceButton = findButtonByText(fixture.nativeElement as Element, 'Publicar');
      expect(advanceButton.closest('a')).toBeNull();
    });

    it('requires an explicit confirm step before calling the API', () => {
      const fixture = createComponent();

      clickAdvance(fixture, 'Publicar');

      expect(fakeApi.changeState).not.toHaveBeenCalled();
      const dialog = fixture.nativeElement.querySelector('[role="alertdialog"]');
      expect(dialog).not.toBeNull();

      clickConfirm(fixture);

      expect(fakeApi.changeState).toHaveBeenCalledWith('c1', 'Active');
    });

    it('can be cancelled without calling the API', () => {
      const fixture = createComponent();

      clickAdvance(fixture, 'Publicar');
      findButtonByText(fixture.nativeElement as Element, 'Cancelar').click();
      fixture.detectChanges();

      expect(fakeApi.changeState).not.toHaveBeenCalled();
      expect(fixture.nativeElement.querySelector('[role="alertdialog"]')).toBeNull();
    });

    it('refetches the competitions list after a successful advance', () => {
      const fixture = createComponent();
      expect(fakeApi.list).toHaveBeenCalledTimes(1);

      clickAdvance(fixture, 'Publicar');
      clickConfirm(fixture);

      expect(fakeApi.list).toHaveBeenCalledTimes(2);
    });

    it('announces the successful advance via a status region', () => {
      const fixture = createComponent();

      clickAdvance(fixture, 'Publicar');
      clickConfirm(fixture);

      const status = fixture.nativeElement.querySelector('[role="status"]');
      expect(status?.textContent).toContain('Activa');
    });

    it('names how many tables are blocking on 409 tables-still-open', () => {
      fakeApi.list.mockReturnValue(of([competitionFixture({ state: 'InEvaluation' })]));
      fakeApi.changeState.mockReturnValue(
        throwError(
          () =>
            new ApiError({
              status: 409,
              title: 'Tables still open',
              urn: 'urn:birrapoint:tables-still-open',
              extensions: { openTableIds: ['t1', 't2'] },
            }),
        ),
      );
      const fixture = createComponent();

      clickAdvance(fixture, 'Finalizar');
      clickConfirm(fixture);

      const alert = fixture.nativeElement.querySelector('[role="alert"]');
      expect(alert?.textContent).toContain('Mesas sin cerrar: 2');
      expect(fixture.nativeElement.querySelector('[role="alertdialog"]')).toBeNull();
    });

    it('surfaces a plain message and refetches the list on 409 invalid-state-transition', () => {
      fakeApi.changeState.mockReturnValue(
        throwError(
          () =>
            new ApiError({
              status: 409,
              title: 'Invalid state transition',
              urn: 'urn:birrapoint:invalid-state-transition',
            }),
        ),
      );
      const fixture = createComponent();
      expect(fakeApi.list).toHaveBeenCalledTimes(1);

      clickAdvance(fixture, 'Publicar');
      clickConfirm(fixture);

      const alert = fixture.nativeElement.querySelector('[role="alert"]');
      expect(alert?.textContent).toContain('ya ha cambiado');
      expect(fakeApi.list).toHaveBeenCalledTimes(2);
    });
  });

  describe('publishing (FR-182, FR-183, FR-186)', () => {
    let writeText: jest.Mock;

    beforeEach(() => {
      writeText = jest.fn().mockResolvedValue(undefined);
      Object.defineProperty(navigator, 'clipboard', { value: { writeText }, configurable: true });
    });

    const published = () => competitionFixture({ state: 'Active', slug: 'golden-ale-cup' });

    it('says in the confirmation that the competition becomes publicly visible', () => {
      const fixture = createComponent();

      clickAdvance(fixture, 'Publicar');

      const dialog = fixture.nativeElement.querySelector('[role="alertdialog"]') as HTMLElement;
      const text = dialog.textContent?.replace(/\s+/g, ' ');
      expect(text).toContain('"Golden Ale Cup" pasará al estado «Activa» y no se puede deshacer.');
      expect(text).toContain('visible públicamente');
    });

    it('names every missing item on 409 publication-incomplete', () => {
      fakeApi.changeState.mockReturnValue(
        throwError(() =>
          toApiError(409, {
            type: 'urn:birrapoint:publication-incomplete',
            title: 'Publication incomplete',
            missing: ['registrationStart', 'registrationEnd', 'categories'],
          }),
        ),
      );
      const fixture = createComponent();

      clickAdvance(fixture, 'Publicar');
      clickConfirm(fixture);

      const alert = fixture.nativeElement.querySelector('[role="alert"]');
      expect(alert?.textContent).toContain('la fecha de inicio de inscripciones');
      expect(alert?.textContent).toContain('la fecha de fin de inscripciones');
      expect(alert?.textContent).toContain('al menos una categoría con algún estilo');
    });

    it('says that a price needs an account that can charge (FR-290)', () => {
      fakeApi.changeState.mockReturnValue(
        throwError(() =>
          toApiError(409, { type: 'urn:birrapoint:payment-account-required', title: 'x' }),
        ),
      );
      const fixture = createComponent();

      clickAdvance(fixture, 'Publicar');
      clickConfirm(fixture);

      const alert = fixture.nativeElement.querySelector('[role="alert"]');
      expect(alert?.textContent).toContain('No se puede publicar "Golden Ale Cup"');
      expect(alert?.textContent).toContain('«Cobros»');
    });

    it('shows no public link while the competition is a draft', () => {
      const fixture = createComponent();

      expect(fixture.nativeElement.querySelector('.public-link')).toBeNull();
    });

    it('shows the public link of a published competition', () => {
      fakeApi.list.mockReturnValue(of([published()]));
      const fixture = createComponent();

      const link = fixture.nativeElement.querySelector('a[href="/concursos/golden-ale-cup"]');
      expect(link?.textContent).toContain(`${window.location.origin}/concursos/golden-ale-cup`);
    });

    it('includes the visible address in the accessible name of the public link', () => {
      fakeApi.list.mockReturnValue(of([published()]));
      const fixture = createComponent();

      const link = fixture.nativeElement.querySelector(
        'a[href="/concursos/golden-ale-cup"]',
      ) as HTMLAnchorElement;
      const name = link.getAttribute('aria-label');
      expect(name).toContain(link.textContent!.trim());
      expect(name).toContain('Página pública de Golden Ale Cup');
    });

    it('copies the public link and announces it', async () => {
      fakeApi.list.mockReturnValue(of([published()]));
      const fixture = createComponent();
      const live = fixture.nativeElement.querySelector(
        '.public-link [role="status"]',
      ) as HTMLElement;
      expect(live.textContent?.trim()).toBe('');

      findButtonByText(fixture.nativeElement as Element, 'Copiar enlace').click();
      await fixture.whenStable();
      fixture.detectChanges();

      expect(writeText).toHaveBeenCalledWith(`${window.location.origin}/concursos/golden-ale-cup`);
      expect(live.textContent).toContain('Enlace copiado');
    });

    it('says so when the browser refuses to copy', async () => {
      writeText.mockRejectedValue(new Error('denied'));
      fakeApi.list.mockReturnValue(of([published()]));
      const fixture = createComponent();

      findButtonByText(fixture.nativeElement as Element, 'Copiar enlace').click();
      await fixture.whenStable();
      fixture.detectChanges();

      const live = fixture.nativeElement.querySelector(
        '.public-link [role="status"]',
      ) as HTMLElement;
      expect(live.textContent).toContain('No se ha podido copiar');
      expect(live.classList).toContain('text-bp-danger-600');
      expect(live.classList).not.toContain('text-bp-exito-600');
    });
  });

  // The messages sit at the top of the page, far from the button pressed further down the list.
  describe('outcome of an advance comes into view (FR-183)', () => {
    let scrollIntoView: jest.Mock;

    beforeEach(() => {
      scrollIntoView = jest.fn();
      Element.prototype.scrollIntoView = scrollIntoView;
    });

    afterEach(() => {
      delete (Element.prototype as Partial<Element>).scrollIntoView;
      delete (window as Partial<Window>).matchMedia;
    });

    function preferReducedMotion(matches: boolean): void {
      window.matchMedia = jest.fn().mockReturnValue({ matches });
    }

    it.each([
      [false, 'smooth'],
      [true, 'auto'],
    ])('focuses and scrolls to a refusal (reduced motion: %s)', (reduced, behavior) => {
      preferReducedMotion(reduced);
      fakeApi.changeState.mockReturnValue(
        throwError(() => new ApiError({ status: 500, title: 'Refused', urn: null })),
      );
      const fixture = createComponent();

      clickAdvance(fixture, 'Publicar');
      clickConfirm(fixture);

      const alert = fixture.nativeElement.querySelector('[role="alert"]') as HTMLElement;
      expect(document.activeElement).toBe(alert);
      expect(scrollIntoView).toHaveBeenCalledWith({ block: 'nearest', behavior });
      expect(scrollIntoView.mock.contexts[0]).toBe(alert);
    });

    it('does the same with the success message', () => {
      preferReducedMotion(false);
      const fixture = createComponent();

      clickAdvance(fixture, 'Publicar');
      clickConfirm(fixture);

      const status = fixture.nativeElement.querySelector('[role="status"]');
      expect(document.activeElement).toBe(status);
      expect(scrollIntoView).toHaveBeenCalled();
    });
  });
});
