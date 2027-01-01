import { TestBed } from '@angular/core/testing';
import { ActivatedRoute, convertToParamMap } from '@angular/router';
import Keycloak from 'keycloak-js';
import { of, Subject, throwError } from 'rxjs';

import { ApiError } from '../../core/api/api-error';
import { MonitoringApiService } from '../../core/api/monitoring-api.service';
import type { JudgeEvaluations } from '../../core/api/monitoring-api.service';
import * as live from '../../core/realtime/live-competition';
import { JudgeEvaluationsComponent } from './judge-evaluations.component';

const beer = (id: string, blindCode: string) => ({
  beerEntryId: id,
  blindCode,
  styleCode: '21A',
  styleName: 'American IPA',
  sequenceOrder: null,
});

const SHEET = {
  scores: { aroma: 10, appearance: 2, flavor: 15, mouthfeel: 4, overall: 8 },
  comments: {
    aroma: 'Cítrico y resinoso',
    appearance: 'Ámbar',
    flavor: 'Amargo',
    mouthfeel: 'Ligera',
    overall: 'Muy bebible',
  },
  total: 39,
  status: 'Confirmed',
  descriptors: { offFlavors: ['Smoky'] },
  feedback: 'Repetiría.',
  submittedAt: '2026-08-01T10:30:00Z',
};

const JUDGE: JudgeEvaluations = {
  tableId: 't1',
  tableName: 'Mesa 1',
  tableState: 'Open',
  judge: { judgeId: 'ana', displayName: 'Ana', removed: false },
  samples: [
    { ...beer('e1', 'AB12'), evaluation: SHEET },
    { ...beer('e2', 'CD34'), evaluation: null },
  ],
};

describe('JudgeEvaluationsComponent', () => {
  let api: { getJudgeEvaluations: jest.Mock };
  let refresh: Subject<void>;

  beforeEach(() => {
    refresh = new Subject();
    jest
      .spyOn(live, 'liveCompetition')
      .mockReturnValue({ refresh$: refresh, events$: new Subject(), connected$: new Subject() });
    api = { getJudgeEvaluations: jest.fn().mockReturnValue(of(JUDGE)) };
    TestBed.configureTestingModule({
      providers: [
        { provide: Keycloak, useValue: { tokenParsed: undefined, logout: jest.fn() } },
        { provide: MonitoringApiService, useValue: api },
        {
          provide: ActivatedRoute,
          useValue: {
            snapshot: { paramMap: convertToParamMap({ id: 'c1', tableId: 't1', judgeId: 'ana' }) },
          },
        },
      ],
    });
  });

  afterEach(() => jest.restoreAllMocks());

  function render() {
    const fixture = TestBed.createComponent(JudgeEvaluationsComponent);
    fixture.detectChanges();
    return { fixture, element: fixture.nativeElement as HTMLElement };
  }

  it('shows the sheet of each beer and what is pending, with nothing to change', () => {
    const { element } = render();

    expect(api.getJudgeEvaluations).toHaveBeenCalledWith('c1', 't1', 'ana');
    expect(element.querySelector('h1')?.textContent).toContain('Ana');
    expect(
      element.querySelector('a[href="/organizer/competitions/c1/monitor/tables/t1"]')?.textContent,
    ).toContain('Mesa 1');
    const [first, second] = [...element.querySelectorAll('article')].map(
      (item) => item.textContent,
    );
    expect(first).toContain('AB12');
    expect(first).toContain('Estado: Enviada');
    expect(first).toContain('10 — Cítrico y resinoso');
    expect(first).toContain('Total: 39');
    expect(first).toContain('Ahumado');
    expect(first).toContain('Repetiría.');
    expect(first).toContain('1 de agosto');
    expect(second).toContain('CD34');
    expect(second).toContain('Pendiente');
    expect(element.querySelector('main button, main input, main select')).toBeNull();
  });

  it('marks a removed judge, whose missing beers are no longer pending', () => {
    api.getJudgeEvaluations.mockReturnValue(
      of({ ...JUDGE, judge: { ...JUDGE.judge, removed: true } }),
    );
    const { element } = render();

    expect(element.textContent).toContain('Retirado');
    expect(element.textContent).toContain('No enviada');
    expect(element.textContent).not.toContain('Pendiente');
  });

  it('shows a new evaluation without reloading', () => {
    const { fixture, element } = render();
    api.getJudgeEvaluations.mockReturnValue(
      of({ ...JUDGE, samples: [JUDGE.samples[0], { ...beer('e2', 'CD34'), evaluation: SHEET }] }),
    );

    refresh.next();
    fixture.detectChanges();

    expect(element.textContent).not.toContain('Pendiente');
    expect(element.querySelectorAll('app-evaluation-record')).toHaveLength(2);
  });

  it('says so when the judge does not exist for this organizer', () => {
    api.getJudgeEvaluations.mockReturnValue(
      throwError(() => new ApiError({ status: 404, title: '', urn: null, detail: '' })),
    );

    expect(render().element.textContent).toContain('No encontramos a este juez en la mesa.');
  });
});
