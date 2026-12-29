import { TestBed } from '@angular/core/testing';
import type { ComponentFixture } from '@angular/core/testing';
import { of } from 'rxjs';

import type { CompetitionState } from '../../../core/api/competitions-api.service';
import { JudgeApplicationsApiService } from '../../../core/api/judge-applications-api.service';
import type { JudgeApplicationReview } from '../../../core/api/judge-applications-api.service';
import { JudgesStepComponent } from './judges-step.component';

const LINK = `${window.location.origin}/concursos/golden-ale-cup`;

function application(status: JudgeApplicationReview['status']): JudgeApplicationReview {
  return {
    id: 'a1',
    displayName: 'Ana García',
    email: 'ana@example.com',
    bjcpRank: null,
    bjcpId: null,
    preferredCategory: null,
    preferences: null,
    allergies: null,
    status,
    submittedAt: '2027-01-02T10:00:00Z',
    decidedAt: null,
  };
}

describe('JudgesStepComponent', () => {
  let api: { list: jest.Mock; decide: jest.Mock };
  let writeText: jest.Mock;
  let fixture: ComponentFixture<JudgesStepComponent>;
  let element: HTMLElement;
  let statuses: string[];

  beforeEach(() => {
    api = { list: jest.fn(), decide: jest.fn().mockReturnValue(of(undefined)) };
    writeText = jest.fn().mockResolvedValue(undefined);
    Object.defineProperty(navigator, 'clipboard', { value: { writeText }, configurable: true });
    TestBed.configureTestingModule({
      providers: [{ provide: JudgeApplicationsApiService, useValue: api }],
    });
  });

  async function settle() {
    await fixture.whenStable();
    fixture.detectChanges();
  }

  async function render(state: CompetitionState, items: JudgeApplicationReview[] = []) {
    api.list.mockReturnValue(of(items));
    fixture = TestBed.createComponent(JudgesStepComponent);
    fixture.componentRef.setInput('competitionId', 'c1');
    fixture.componentRef.setInput('state', state);
    fixture.componentRef.setInput('slug', state === 'Draft' ? null : 'golden-ale-cup');
    statuses = [];
    fixture.componentInstance.statusChange.subscribe((status) => statuses.push(status));
    element = fixture.nativeElement as HTMLElement;
    fixture.detectChanges();
    await settle();
  }

  const button = (label: string) =>
    [...element.querySelectorAll('button')].find((b) => b.textContent?.trim() === label);
  const link = () =>
    element.querySelector<HTMLAnchorElement>('a[href="/concursos/golden-ale-cup"]');

  it('shows the public link and copies it, and announces the copy (FR-324)', async () => {
    await render('Active');

    expect(link()?.textContent?.trim()).toBe(LINK);
    button('Copiar enlace')!.click();
    await settle();

    expect(writeText).toHaveBeenCalledWith(LINK);
    expect(element.querySelector('.link-status[role="status"]')?.textContent).toContain(
      'Enlace copiado',
    );
  });

  it('keeps the link on screen and says so when the browser refuses to copy', async () => {
    writeText.mockImplementation(async () => {
      throw new Error('denied');
    });
    await render('Active');

    button('Copiar enlace')!.click();
    await settle();

    expect(element.querySelector('.link-status')?.textContent).toContain('No se ha podido copiar');
    expect(link()).toBeTruthy();
  });

  it('explains in a draft that judges can apply once it is published, and lets the organizer go on', async () => {
    await render('Draft');
    const next = jest.fn();
    fixture.componentInstance.saved.subscribe(next);

    expect(element.textContent).toContain('cuando publiques la competición');
    expect(button('Copiar enlace')).toBeUndefined();
    button('Siguiente')!.click();

    expect(next).toHaveBeenCalled();
  });

  it.each(['InEvaluation', 'Finalized'] as const)(
    'shows the applications without the link or decisions in %s',
    async (state) => {
      await render(state, [application('Accepted')]);

      expect(link()).toBeNull();
      expect(button('Copiar enlace')).toBeUndefined();
      expect(element.textContent).toContain('Ana García');
      expect(button('Rechazar')).toBeUndefined();
    },
  );

  it('is complete only while at least one judge is accepted (FR-325)', async () => {
    await render('Active', [application('Pending')]);
    expect(statuses.at(-1)).toBe('partial');

    button('Aceptar')!.click();
    await settle();
    expect(statuses.at(-1)).toBe('complete');

    button('Rechazar')!.click();
    await settle();
    expect(statuses.at(-1)).toBe('partial');
  });
});
