import { TestBed } from '@angular/core/testing';
import { ActivatedRoute, convertToParamMap } from '@angular/router';
import Keycloak from 'keycloak-js';
import { of, Subject, throwError } from 'rxjs';

import { ApiError } from '../../core/api/api-error';
import { MonitoringApiService } from '../../core/api/monitoring-api.service';
import type { TableProgressDetail } from '../../core/api/monitoring-api.service';
import * as live from '../../core/realtime/live-competition';
import { TableProgressComponent } from './table-progress.component';

const TABLE: TableProgressDetail = {
  tableId: 't1',
  name: 'Mesa 1',
  state: 'Open',
  orderFixed: true,
  completed: 2,
  expected: 4,
  percent: 50,
  judges: [
    { judgeId: 'ana', displayName: 'Ana', removed: false, completed: 1 },
    { judgeId: 'berta', displayName: 'Berta', removed: false, completed: 1 },
    { judgeId: 'carla', displayName: 'Carla', removed: true, completed: 1 },
  ],
  samples: [
    {
      beerEntryId: 'e1',
      blindCode: 'AB12',
      styleCode: '21A',
      styleName: 'American IPA',
      sequenceOrder: 1,
      completed: 2,
      expected: 2,
      hasOpenDiscrepancy: true,
    },
    {
      beerEntryId: 'e2',
      blindCode: 'CD34',
      styleCode: '4A',
      styleName: 'Munich Helles',
      sequenceOrder: 2,
      completed: 0,
      expected: 2,
      hasOpenDiscrepancy: false,
    },
  ],
  evaluations: [
    { judgeId: 'ana', beerEntryId: 'e1', status: 'PendingConsensus', total: 39 },
    { judgeId: 'berta', beerEntryId: 'e1', status: 'PendingConsensus', total: 24 },
    { judgeId: 'carla', beerEntryId: 'e1', status: 'Confirmed', total: 40 },
  ],
  discrepancies: [
    {
      alertId: 'a1',
      beerEntryId: 'e1',
      blindCode: 'AB12',
      judges: [
        { judgeId: 'ana', displayName: 'Ana', total: 39 },
        { judgeId: 'berta', displayName: 'Berta', total: 24 },
      ],
    },
  ],
};

describe('TableProgressComponent', () => {
  let api: { getTableProgress: jest.Mock };
  let refresh: Subject<void>;
  let watch: jest.SpyInstance;

  beforeEach(() => {
    refresh = new Subject();
    watch = jest
      .spyOn(live, 'liveCompetition')
      .mockReturnValue({ refresh$: refresh, events$: new Subject(), connected$: new Subject() });
    api = { getTableProgress: jest.fn().mockReturnValue(of(TABLE)) };
    TestBed.configureTestingModule({
      providers: [
        { provide: Keycloak, useValue: { tokenParsed: undefined, logout: jest.fn() } },
        { provide: MonitoringApiService, useValue: api },
        {
          provide: ActivatedRoute,
          useValue: { snapshot: { paramMap: convertToParamMap({ id: 'c1', tableId: 't1' }) } },
        },
      ],
    });
  });

  afterEach(() => jest.restoreAllMocks());

  function render() {
    const fixture = TestBed.createComponent(TableProgressComponent);
    fixture.detectChanges();
    return { fixture, element: fixture.nativeElement as HTMLElement };
  }

  const rows = (element: HTMLElement, group: string) =>
    [...element.querySelectorAll(`table[data-group="${group}"] tbody tr`)].map((row) =>
      [...row.children].map((cell) => cell.textContent?.replace(/\s+/g, ' ').trim()),
    );

  it('shows each judge with the state of each beer', () => {
    const { element } = render();

    expect(api.getTableProgress).toHaveBeenCalledWith('c1', 't1');
    expect(watch).toHaveBeenCalledWith('c1', 't1');
    expect(element.querySelector('h1')?.textContent).toContain('Mesa 1');
    expect(element.textContent).toContain('2 / 4 (50%)');
    expect(rows(element, 'judges')).toEqual([
      ['Ana', '1 de 2', 'Pendiente de consenso (39)', 'Pendiente'],
      ['Berta', '1 de 2', 'Pendiente de consenso (24)', 'Pendiente'],
      ['Carla Retirado', 'No cuenta', 'Enviada (40)', 'No enviada'],
    ]);
  });

  it('shows each beer with the state of each judge', () => {
    const { element } = render();

    expect(rows(element, 'samples')).toEqual([
      [
        'AB12 21A American IPA',
        '2 de 2',
        'Pendiente de consenso (39)',
        'Pendiente de consenso (24)',
        'Enviada (40)',
      ],
      ['CD34 4A Munich Helles', '0 de 2', 'Pendiente', 'Pendiente', 'No enviada'],
    ]);
  });

  it('shows the open discrepancies with the judges and their totals', () => {
    const { element } = render();

    const text = element.querySelector('.discrepancies')?.textContent?.replace(/\s+/g, ' ');
    expect(text).toContain('AB12: Ana 39, Berta 24');
  });

  it('does not highlight the consensus of a removed judge, which nobody waits for', () => {
    api.getTableProgress.mockReturnValue(
      of({
        ...TABLE,
        evaluations: [
          { judgeId: 'carla', beerEntryId: 'e1', status: 'PendingConsensus', total: 40 },
        ],
        discrepancies: [],
      }),
    );
    const { element } = render();

    expect(element.textContent).toContain('Pendiente de consenso (40)');
    expect(element.querySelector('[data-state="consensus"]')).toBeNull();
  });

  it('links to what each judge wrote and changes nothing', () => {
    const { element } = render();

    expect(
      element.querySelector('a[href="/organizer/competitions/c1/monitor/tables/t1/judges/carla"]'),
    ).not.toBeNull();
    expect(element.querySelector('main button, main input, main select')).toBeNull();
  });

  it('says what is missing in a table without judges or beers, and that the order is not fixed', () => {
    api.getTableProgress.mockReturnValue(
      of({
        ...TABLE,
        orderFixed: false,
        completed: 0,
        expected: 0,
        percent: 0,
        judges: [],
        samples: [],
        evaluations: [],
        discrepancies: [],
      }),
    );
    const { element } = render();

    expect(element.textContent).toContain('Esta mesa no tiene jueces.');
    expect(element.textContent).toContain('Esta mesa no tiene cervezas.');
    expect(element.textContent).toContain('Orden de cata sin fijar');
    expect(element.textContent).not.toContain('%');
  });

  it('loads again when something changes at the table', () => {
    const { fixture, element } = render();
    api.getTableProgress.mockReturnValue(
      of({ ...TABLE, completed: 3, percent: 75, state: 'Closed' }),
    );

    refresh.next();
    fixture.detectChanges();

    expect(element.textContent).toContain('3 / 4 (75%)');
    expect(element.textContent).toContain('Cerrada');
  });

  it('keeps what it shows when a later load fails, and recovers with the next one', () => {
    const { fixture, element } = render();
    api.getTableProgress.mockReturnValueOnce(throwError(() => new Error('offline')));

    refresh.next();
    fixture.detectChanges();
    expect(element.querySelector('[role="alert"]')).not.toBeNull();
    expect(element.textContent).toContain('Ana');

    refresh.next();
    fixture.detectChanges();
    expect(element.querySelector('[role="alert"]')).toBeNull();
  });

  it('says so when the table does not exist for this organizer', () => {
    api.getTableProgress.mockReturnValue(
      throwError(() => new ApiError({ status: 404, title: '', urn: null, detail: '' })),
    );
    const { element } = render();

    expect(element.textContent).toContain('No encontramos esta mesa.');
  });
});
