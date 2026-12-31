import { ActivatedRoute, convertToParamMap, provideRouter, Router } from '@angular/router';
import { signal } from '@angular/core';
import type { WritableSignal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { HubConnectionState } from '@microsoft/signalr';
import Keycloak from 'keycloak-js';
import { of, Subject, throwError } from 'rxjs';
import type { CdkDragDrop } from '@angular/cdk/drag-drop';

import { GENERIC_MESSAGE } from '../../core/api/error-messages';
import { ApiError } from '../../core/api/api-error';
import { SyncService } from '../../core/offline/sync.service';
import { CompetitionHubService } from '../../core/realtime/competition-hub.service';
import type {
  DiscrepancyRaisedEvent,
  DiscrepancyResolvedEvent,
  JudgeRemovedEvent,
  TableClosedEvent,
  TableOrderFixedEvent,
  TableProgressChangedEvent,
} from '../../core/realtime/competition-hub.events';
import { DiscrepancyApiService } from '../discrepancy/discrepancy-api.service';
import type { DiscrepancyView } from '../discrepancy/discrepancy-api.service';
import { JudgeTableOrderComponent } from './judge-table-order.component';
import { TastingOrderApiService } from './tasting-order-api.service';
import type {
  CloseReadiness,
  JudgeSample,
  JudgeTableMember,
  JudgeTableSummary,
} from './tasting-order-api.service';

function tableFixture(overrides: Partial<JudgeTableSummary> = {}): JudgeTableSummary {
  return {
    tableId: 't1',
    name: 'Table 1',
    competitionState: 'Active',
    tableState: 'Open',
    orderFixed: false,
    orderFixedBy: null,
    ...overrides,
  };
}

function sampleFixture(overrides: Partial<JudgeSample> = {}): JudgeSample {
  return {
    beerEntryId: 'e1',
    blindCode: 'AB12',
    styleCode: '4A',
    styleName: 'Munich Helles',
    abvPercent: 5.2,
    sequenceOrder: null,
    evaluationStatus: 'NotStarted',
    ...overrides,
  };
}

function judgeMemberFixture(overrides: Partial<JudgeTableMember> = {}): JudgeTableMember {
  return { displayName: 'Ada Lovelace', bjcpRank: null, ...overrides };
}

function samplesFixture(): JudgeSample[] {
  return [
    sampleFixture({ beerEntryId: 'e1', blindCode: 'AB12' }),
    sampleFixture({
      beerEntryId: 'e2',
      blindCode: 'CD34',
      styleCode: '21A',
      styleName: 'American IPA',
    }),
    sampleFixture({ beerEntryId: 'e3', blindCode: 'EF56' }),
  ];
}

// All samples fixed (sequenceOrder assigned) and fully evaluated — the state a table must be in
// before "Close table" becomes available.
function doneSamplesFixture(): JudgeSample[] {
  return samplesFixture().map((sample, i) => ({
    ...sample,
    sequenceOrder: i + 1,
    evaluationStatus: 'Submitted' as const,
  }));
}

function buttonWithLabel(root: Element, label: string): HTMLButtonElement {
  const buttons = [...root.querySelectorAll('button')] as HTMLButtonElement[];
  const match = buttons.find((button) => button.getAttribute('aria-label') === label);
  if (!match) {
    throw new Error(`No button with aria-label "${label}" found`);
  }
  return match;
}

function buttonWithText(root: Element, text: string): HTMLButtonElement {
  const buttons = [...root.querySelectorAll('button')] as HTMLButtonElement[];
  const match = buttons.find((button) => button.textContent?.trim() === text);
  if (!match) {
    throw new Error(`No button with text "${text}" found`);
  }
  return match;
}

function findButtonWithText(root: Element, text: string): HTMLButtonElement | undefined {
  const buttons = [...root.querySelectorAll('button')] as HTMLButtonElement[];
  return buttons.find((button) => button.textContent?.trim() === text);
}

function discrepancyFixture(overrides: Partial<DiscrepancyView> = {}): DiscrepancyView {
  return {
    alertId: 'a1',
    blindCode: 'AB12',
    totals: [
      { judgeDisplayName: 'Ada Lovelace', total: 40, isMine: true, evaluationId: 'e1' },
      { judgeDisplayName: 'Grace Hopper', total: 28, isMine: false, evaluationId: 'e2' },
    ],
    ...overrides,
  };
}

describe('JudgeTableOrderComponent', () => {
  let fakeApi: {
    getMyTables: jest.Mock;
    getTableSamples: jest.Mock;
    getTableJudges: jest.Mock;
    fixOrder: jest.Mock;
    closeTable: jest.Mock;
    getCloseReadiness: jest.Mock;
  };
  let fakeDiscrepancyApi: { getDiscrepancies: jest.Mock };
  let fakeSync: { rejectOutboxForTable: jest.Mock };
  let fakeHub: {
    start: jest.Mock;
    joinTable: jest.Mock;
    leaveTable: jest.Mock;
    on: jest.Mock;
    state: WritableSignal<HubConnectionState>;
  };
  let hubState: WritableSignal<HubConnectionState>;
  let tableProgressSubject: Subject<TableProgressChangedEvent>;
  let orderFixedSubject: Subject<TableOrderFixedEvent>;
  let tableClosedSubject: Subject<TableClosedEvent>;
  let discrepancyRaisedSubject: Subject<DiscrepancyRaisedEvent>;
  let discrepancyResolvedSubject: Subject<DiscrepancyResolvedEvent>;
  let judgeRemovedSubject: Subject<JudgeRemovedEvent>;
  let navigateSpy: jest.SpiedFunction<Router['navigate']>;

  beforeEach(() => {
    orderFixedSubject = new Subject<TableOrderFixedEvent>();
    tableClosedSubject = new Subject<TableClosedEvent>();
    discrepancyRaisedSubject = new Subject<DiscrepancyRaisedEvent>();
    discrepancyResolvedSubject = new Subject<DiscrepancyResolvedEvent>();
    judgeRemovedSubject = new Subject<JudgeRemovedEvent>();
    tableProgressSubject = new Subject<TableProgressChangedEvent>();
    hubState = signal(HubConnectionState.Connected);
    fakeApi = {
      getMyTables: jest.fn().mockReturnValue(of([tableFixture()])),
      getTableSamples: jest.fn().mockReturnValue(of(samplesFixture())),
      getTableJudges: jest.fn().mockReturnValue(of([])),
      fixOrder: jest.fn(),
      closeTable: jest.fn(),
      getCloseReadiness: jest.fn().mockReturnValue(of({ canClose: true, reasons: [] })),
    };
    fakeDiscrepancyApi = { getDiscrepancies: jest.fn().mockReturnValue(of([])) };
    fakeSync = { rejectOutboxForTable: jest.fn().mockResolvedValue([]) };
    fakeHub = {
      state: hubState,
      start: jest.fn().mockResolvedValue(undefined),
      joinTable: jest.fn().mockResolvedValue(undefined),
      leaveTable: jest.fn().mockResolvedValue(undefined),
      on: jest.fn((event: string) => {
        if (event === 'TableClosed') {
          return tableClosedSubject.asObservable();
        }
        if (event === 'DiscrepancyRaised') {
          return discrepancyRaisedSubject.asObservable();
        }
        if (event === 'DiscrepancyResolved') {
          return discrepancyResolvedSubject.asObservable();
        }
        if (event === 'JudgeRemoved') {
          return judgeRemovedSubject.asObservable();
        }
        if (event === 'TableProgressChanged') {
          return tableProgressSubject.asObservable();
        }
        return orderFixedSubject.asObservable();
      }),
    };

    TestBed.configureTestingModule({
      providers: [
        { provide: TastingOrderApiService, useValue: fakeApi },
        { provide: DiscrepancyApiService, useValue: fakeDiscrepancyApi },
        { provide: SyncService, useValue: fakeSync },
        { provide: CompetitionHubService, useValue: fakeHub },
        {
          provide: Keycloak,
          useValue: { tokenParsed: { realm_access: { roles: ['JUDGE'] } }, logout: jest.fn() },
        },
        provideRouter([]),
        {
          provide: ActivatedRoute,
          useValue: { snapshot: { paramMap: convertToParamMap({ tableId: 't1' }) } },
        },
      ],
    });
  });

  function createComponent() {
    const fixture = TestBed.createComponent(JudgeTableOrderComponent);
    navigateSpy = jest.spyOn(TestBed.inject(Router), 'navigate').mockResolvedValue(true);
    fixture.detectChanges();
    return fixture;
  }

  async function flush() {
    await Promise.resolve();
    await Promise.resolve();
  }

  it('loads samples and the table summary on init', async () => {
    const fixture = createComponent();
    await flush();
    fixture.detectChanges();

    expect(fakeApi.getTableSamples).toHaveBeenCalledWith('t1');
    expect(fakeApi.getMyTables).toHaveBeenCalled();
    const text = fixture.nativeElement.textContent as string;
    expect(text).toContain('Table 1');
    expect(text).toContain('AB12');
    expect(text).toContain('CD34');
    expect(text).toContain('EF56');
  });

  it('shows a loading state instead of the empty-state message while the API call is in flight', async () => {
    const samples$ = new Subject<JudgeSample[]>();
    fakeApi.getTableSamples.mockReturnValue(samples$);
    const fixture = createComponent();

    let text = fixture.nativeElement.textContent as string;
    expect(text).toContain('Cargando');
    expect(text).not.toContain('Todavía no hay cervezas asignadas a esta mesa.');

    samples$.next([]);
    samples$.complete();
    await flush();
    fixture.detectChanges();

    text = fixture.nativeElement.textContent as string;
    expect(text).not.toContain('Cargando');
    expect(text).toContain('Todavía no hay cervezas asignadas a esta mesa.');
  });

  it('renders the ABV of each sample (Session 2026-09-20)', async () => {
    fakeApi.getTableSamples.mockReturnValue(
      of([sampleFixture({ beerEntryId: 'e1', blindCode: 'AB12', abvPercent: 6.8 })]),
    );
    const fixture = createComponent();
    await flush();
    fixture.detectChanges();

    expect(fixture.nativeElement.textContent).toContain('6.8% ABV');
  });

  describe('other judges at this table (Session 2026-09-20, informational only)', () => {
    it('fetches and renders every other judge assigned to the table', async () => {
      fakeApi.getTableJudges.mockReturnValue(
        of([judgeMemberFixture({ displayName: 'Grace Hopper', bjcpRank: 'Certificado' })]),
      );
      const fixture = createComponent();
      await flush();
      fixture.detectChanges();

      expect(fakeApi.getTableJudges).toHaveBeenCalledWith('t1');
      const section = fixture.nativeElement.querySelector(
        '[aria-label="Otros jueces de esta mesa"]',
      ) as HTMLElement;
      expect(section).not.toBeNull();
      expect(section.textContent).toContain('Grace Hopper');
      expect(section.textContent).toContain('Certificado');
    });

    it('renders no section when there are no other judges at the table', async () => {
      const fixture = createComponent();
      await flush();
      fixture.detectChanges();

      expect(
        fixture.nativeElement.querySelector('[aria-label="Otros jueces de esta mesa"]'),
      ).toBeNull();
    });

    it('never renders an interactive control inside the other-judges section', async () => {
      fakeApi.getTableJudges.mockReturnValue(of([judgeMemberFixture()]));
      const fixture = createComponent();
      await flush();
      fixture.detectChanges();

      const section = fixture.nativeElement.querySelector(
        '[aria-label="Otros jueces de esta mesa"]',
      ) as HTMLElement;
      expect(section.querySelector('button, a, input')).toBeNull();
    });
  });

  it('joins the table SignalR group on init and leaves it on destroy', async () => {
    const fixture = createComponent();
    await flush();

    expect(fakeHub.start).toHaveBeenCalled();
    expect(fakeHub.joinTable).toHaveBeenCalledWith('t1');

    fixture.destroy();
    await flush();

    expect(fakeHub.leaveTable).toHaveBeenCalledWith('t1');
  });

  it('reorders the local sample list on a CDK drop event', async () => {
    const fixture = createComponent();
    await flush();
    fixture.detectChanges();

    const dropEvent = { previousIndex: 0, currentIndex: 2 } as CdkDragDrop<unknown>;
    fixture.componentInstance['onDrop'](dropEvent);
    fixture.detectChanges();

    expect(fixture.componentInstance['samples']().map((s) => s.beerEntryId)).toEqual([
      'e2',
      'e3',
      'e1',
    ]);
  });

  it('reorders the local sample list with the keyboard move-down control', async () => {
    const fixture = createComponent();
    await flush();
    fixture.detectChanges();

    buttonWithLabel(fixture.nativeElement, 'Bajar AB12').click();
    fixture.detectChanges();

    expect(fixture.componentInstance['samples']().map((s) => s.beerEntryId)).toEqual([
      'e2',
      'e1',
      'e3',
    ]);
  });

  it('reorders the local sample list with the keyboard move-up control', async () => {
    const fixture = createComponent();
    await flush();
    fixture.detectChanges();

    buttonWithLabel(fixture.nativeElement, 'Subir CD34').click();
    fixture.detectChanges();

    expect(fixture.componentInstance['samples']().map((s) => s.beerEntryId)).toEqual([
      'e2',
      'e1',
      'e3',
    ]);
  });

  it('disables move-up for the first row and move-down for the last row', async () => {
    const fixture = createComponent();
    await flush();
    fixture.detectChanges();

    expect(buttonWithLabel(fixture.nativeElement, 'Subir AB12').disabled).toBe(true);
    expect(buttonWithLabel(fixture.nativeElement, 'Bajar EF56').disabled).toBe(true);
  });

  it('fixes the order only after the confirm step, then locks the UI', async () => {
    fakeApi.fixOrder.mockReturnValue(
      of(samplesFixture().map((s, i) => ({ ...s, sequenceOrder: i + 1 }))),
    );
    fakeApi.getMyTables
      .mockReturnValueOnce(of([tableFixture()]))
      .mockReturnValue(of([tableFixture({ orderFixed: true, orderFixedBy: 'Ada Lovelace' })]));
    const fixture = createComponent();
    await flush();
    fixture.detectChanges();

    buttonWithText(fixture.nativeElement, 'Fijar orden').click();
    fixture.detectChanges();

    expect(fakeApi.fixOrder).not.toHaveBeenCalled();
    expect(fixture.nativeElement.textContent).toContain('no se puede deshacer');

    buttonWithText(fixture.nativeElement, 'Confirmar fijar orden').click();
    fixture.detectChanges();
    await flush();
    fixture.detectChanges();

    expect(fakeApi.fixOrder).toHaveBeenCalledWith('t1', ['e1', 'e2', 'e3']);
    expect(fixture.componentInstance['orderFixed']()).toBe(true);
    expect(fixture.nativeElement.textContent).toContain('Ada Lovelace');
    expect(fixture.nativeElement.querySelector('button[aria-label="Subir AB12"]')).toBeNull();
  });

  it('cancelling the confirm step does not call fixOrder', async () => {
    const fixture = createComponent();
    await flush();
    fixture.detectChanges();

    buttonWithText(fixture.nativeElement, 'Fijar orden').click();
    fixture.detectChanges();
    buttonWithText(fixture.nativeElement, 'Cancelar').click();
    fixture.detectChanges();

    expect(fakeApi.fixOrder).not.toHaveBeenCalled();
    expect(fixture.nativeElement.textContent).not.toContain('no se puede deshacer');
  });

  it('locks the UI on a live TableOrderFixed event without calling fixOrder', async () => {
    const fixture = createComponent();
    await flush();
    fixture.detectChanges();

    orderFixedSubject.next({
      tableId: 't1',
      orderedSamples: [
        { beerEntryId: 'e2', blindCode: 'CD34', sequenceOrder: 1 },
        { beerEntryId: 'e1', blindCode: 'AB12', sequenceOrder: 2 },
        { beerEntryId: 'e3', blindCode: 'EF56', sequenceOrder: 3 },
      ],
      fixedByDisplayName: 'Grace Hopper',
    });
    fixture.detectChanges();

    expect(fakeApi.fixOrder).not.toHaveBeenCalled();
    expect(fixture.componentInstance['orderFixed']()).toBe(true);
    expect(fixture.componentInstance['samples']().map((s) => s.beerEntryId)).toEqual([
      'e2',
      'e1',
      'e3',
    ]);
    expect(fixture.nativeElement.textContent).toContain('Grace Hopper');
  });

  it('ignores a TableOrderFixed event for a different table', async () => {
    const fixture = createComponent();
    await flush();
    fixture.detectChanges();

    orderFixedSubject.next({
      tableId: 'other-table',
      orderedSamples: [{ beerEntryId: 'e1', blindCode: 'AB12', sequenceOrder: 1 }],
      fixedByDisplayName: 'Someone Else',
    });
    fixture.detectChanges();

    expect(fixture.componentInstance['orderFixed']()).toBe(false);
  });

  it('shows "already fixed by {fixedBy}" and reconciles the order on a 409 order-already-fixed race', async () => {
    fakeApi.fixOrder.mockReturnValue(
      throwError(
        () =>
          new ApiError({
            status: 409,
            title: 'Tasting order already fixed',
            urn: 'urn:birrapoint:order-already-fixed',
            extensions: { fixedBy: 'Grace Hopper' },
          }),
      ),
    );
    const reconciled = samplesFixture().map((s, i) => ({ ...s, sequenceOrder: i + 1 }));
    fakeApi.getTableSamples
      .mockReturnValueOnce(of(samplesFixture()))
      .mockReturnValue(of(reconciled));
    const fixture = createComponent();
    await flush();
    fixture.detectChanges();

    buttonWithText(fixture.nativeElement, 'Fijar orden').click();
    fixture.detectChanges();
    buttonWithText(fixture.nativeElement, 'Confirmar fijar orden').click();
    fixture.detectChanges();
    await flush();
    fixture.detectChanges();

    expect(fixture.nativeElement.textContent).toContain(
      'El orden ya ha sido fijado por Grace Hopper',
    );
    expect(fixture.componentInstance['orderFixed']()).toBe(true);
  });

  it('shows a plain message on a 409 invalid-state-transition', async () => {
    fakeApi.fixOrder.mockReturnValue(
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
    await flush();
    fixture.detectChanges();

    buttonWithText(fixture.nativeElement, 'Fijar orden').click();
    fixture.detectChanges();
    buttonWithText(fixture.nativeElement, 'Confirmar fijar orden').click();
    fixture.detectChanges();
    await flush();
    fixture.detectChanges();

    expect(fixture.nativeElement.textContent).toContain('no está abierta para fijar el orden');
  });

  it('surfaces a generic error message on other fixOrder failures', async () => {
    fakeApi.fixOrder.mockReturnValue(
      throwError(
        () =>
          new ApiError({
            status: 400,
            title: 'Invalid request',
            urn: 'urn:birrapoint:validation',
            detail: 'orderedBeerEntryIds must be an exact permutation.',
          }),
      ),
    );
    const fixture = createComponent();
    await flush();
    fixture.detectChanges();

    buttonWithText(fixture.nativeElement, 'Fijar orden').click();
    fixture.detectChanges();
    buttonWithText(fixture.nativeElement, 'Confirmar fijar orden').click();
    fixture.detectChanges();
    await flush();
    fixture.detectChanges();

    expect(fixture.nativeElement.textContent).toContain('Hay datos que no son válidos');
  });

  it('shows no evaluation entry point while the order is not fixed', async () => {
    const fixture = createComponent();
    await flush();
    fixture.detectChanges();

    expect(fixture.nativeElement.querySelector('a[href*="/samples/"]')).toBeNull();
    expect(fixture.nativeElement.textContent).not.toContain('Evaluar');
  });

  it('shows an Evaluate link only for the first NotStarted sample once the order is fixed', async () => {
    fakeApi.fixOrder.mockReturnValue(
      of(samplesFixture().map((s, i) => ({ ...s, sequenceOrder: i + 1 }))),
    );
    const fixture = createComponent();
    await flush();
    fixture.detectChanges();
    buttonWithText(fixture.nativeElement, 'Fijar orden').click();
    fixture.detectChanges();
    buttonWithText(fixture.nativeElement, 'Confirmar fijar orden').click();
    fixture.detectChanges();
    await flush();
    fixture.detectChanges();

    const evaluateLink = fixture.nativeElement.querySelector(
      'a[href="/judge/tables/t1/samples/e1"]',
    ) as HTMLAnchorElement | null;
    expect(evaluateLink).not.toBeNull();
    expect(evaluateLink?.textContent).toContain('Evaluar');

    // e2/e3 are NotStarted too but not first in sequence — locked, not linked.
    expect(fixture.nativeElement.querySelector('a[href="/judge/tables/t1/samples/e2"]')).toBeNull();
    expect(fixture.nativeElement.querySelector('a[href="/judge/tables/t1/samples/e3"]')).toBeNull();
    expect(fixture.nativeElement.textContent).toContain('Bloqueada');
  });

  it('shows a read-only "Submitted" label (no link) for an already-submitted sample', async () => {
    fakeApi.fixOrder.mockReturnValue(
      of(
        samplesFixture().map((s, i) => ({
          ...s,
          sequenceOrder: i + 1,
          evaluationStatus: s.beerEntryId === 'e1' ? 'Submitted' : s.evaluationStatus,
        })),
      ),
    );
    const fixture = createComponent();
    await flush();
    fixture.detectChanges();
    buttonWithText(fixture.nativeElement, 'Fijar orden').click();
    fixture.detectChanges();
    buttonWithText(fixture.nativeElement, 'Confirmar fijar orden').click();
    fixture.detectChanges();
    await flush();
    fixture.detectChanges();

    expect(fixture.nativeElement.querySelector('a[href="/judge/tables/t1/samples/e1"]')).toBeNull();
    expect(fixture.nativeElement.textContent).toContain('Enviada');
    // e2 is now the first NotStarted sample and becomes reachable.
    expect(
      fixture.nativeElement.querySelector('a[href="/judge/tables/t1/samples/e2"]'),
    ).not.toBeNull();
  });

  it('shows a read-only "Pending consensus" label (no link) for a sample under discrepancy review', async () => {
    fakeApi.fixOrder.mockReturnValue(
      of(
        samplesFixture().map((s, i) => ({
          ...s,
          sequenceOrder: i + 1,
          evaluationStatus: s.beerEntryId === 'e1' ? 'PendingConsensus' : s.evaluationStatus,
        })),
      ),
    );
    const fixture = createComponent();
    await flush();
    fixture.detectChanges();
    buttonWithText(fixture.nativeElement, 'Fijar orden').click();
    fixture.detectChanges();
    buttonWithText(fixture.nativeElement, 'Confirmar fijar orden').click();
    fixture.detectChanges();
    await flush();
    fixture.detectChanges();

    expect(fixture.nativeElement.querySelector('a[href="/judge/tables/t1/samples/e1"]')).toBeNull();
    expect(fixture.nativeElement.textContent).toContain('Pendiente de consenso');
  });

  it('surfaces a load error message when fetching samples fails', async () => {
    fakeApi.getTableSamples.mockReturnValue(
      throwError(
        () => new ApiError({ status: 404, title: 'Not found', urn: null, detail: 'Not found.' }),
      ),
    );
    const fixture = createComponent();
    await flush();
    fixture.detectChanges();

    expect(fixture.nativeElement.textContent).toContain(GENERIC_MESSAGE);
  });

  describe('closing the table', () => {
    it('shows a Close table button once the order is fixed and every sample is done', async () => {
      fakeApi.getMyTables.mockReturnValue(
        of([tableFixture({ orderFixed: true, orderFixedBy: 'Ada Lovelace' })]),
      );
      fakeApi.getTableSamples.mockReturnValue(of(doneSamplesFixture()));
      const fixture = createComponent();
      await flush();
      fixture.detectChanges();

      expect(buttonWithText(fixture.nativeElement, 'Cerrar mesa')).not.toBeNull();
    });

    function readyTable(readiness: CloseReadiness): void {
      fakeApi.getMyTables.mockReturnValue(
        of([tableFixture({ orderFixed: true, orderFixedBy: 'Ada Lovelace' })]),
      );
      fakeApi.getTableSamples.mockReturnValue(of(doneSamplesFixture()));
      fakeApi.getCloseReadiness.mockReturnValue(of(readiness));
    }

    async function render() {
      const fixture = createComponent();
      await flush();
      fixture.detectChanges();
      return fixture;
    }

    const closeButton = (root: Element) => buttonWithText(root, 'Cerrar mesa');
    const closeAlert = (root: Element) => root.querySelector('.close-table [role="alert"]');

    it('enables the button when the server says the table can close', async () => {
      readyTable({ canClose: true, reasons: [] });
      const fixture = await render();

      expect(closeButton(fixture.nativeElement).getAttribute('aria-disabled')).toBeNull();
    });

    it('explains every reason next to the disabled button instead of opening the confirmation', async () => {
      readyTable({
        canClose: false,
        reasons: [
          { code: 'evaluations-incomplete', blindCodes: ['A03', 'A07'] },
          { code: 'order-not-fixed', blindCodes: [] },
          { code: 'discrepancy-open', blindCodes: ['A05'] },
        ],
      });
      const fixture = await render();
      const button = closeButton(fixture.nativeElement);

      // Focusable and clickable: the native attribute would remove both.
      expect(button.getAttribute('aria-disabled')).toBe('true');
      expect(button.disabled).toBe(false);
      expect(closeAlert(fixture.nativeElement)).toBeNull();

      button.click();
      fixture.detectChanges();

      const alert = closeAlert(fixture.nativeElement)!;
      expect(alert.textContent).toContain('faltan evaluaciones de A03, A07');
      expect(alert.textContent).toContain('el orden de cata no está fijado');
      expect(alert.textContent).toContain('discrepancias sin resolver en A05');
      expect(alert.querySelector('a[href="/judge/tables/t1/discrepancies"]')).not.toBeNull();
      expect(fixture.nativeElement.querySelector('[role="alertdialog"]')).toBeNull();
      expect(fakeApi.closeTable).not.toHaveBeenCalled();
    });

    it.each([
      ['TableProgressChanged', () => tableProgressSubject.next({ tableId: 't1' })],
      [
        'DiscrepancyRaised',
        () =>
          discrepancyRaisedSubject.next({
            alertId: 'a1',
            tableId: 't1',
            blindCode: 'AB12',
            involvedJudgeIds: [],
          }),
      ],
      [
        'DiscrepancyResolved',
        () => discrepancyResolvedSubject.next({ alertId: 'a1', tableId: 't1', blindCode: 'AB12' }),
      ],
      ['JudgeRemoved', () => judgeRemovedSubject.next({ tableId: 't1', judgeId: 'j2' })],
      [
        'TableOrderFixed',
        () =>
          orderFixedSubject.next({ tableId: 't1', orderedSamples: [], fixedByDisplayName: 'Ada' }),
      ],
      [
        'a hub reconnection',
        () => {
          hubState.set(HubConnectionState.Reconnecting);
          TestBed.tick();
          hubState.set(HubConnectionState.Connected);
          TestBed.tick();
        },
      ],
    ])('enables the button and clears the reasons on %s', async (_name, emit) => {
      readyTable({
        canClose: false,
        reasons: [{ code: 'evaluations-incomplete', blindCodes: ['A03'] }],
      });
      const fixture = await render();
      closeButton(fixture.nativeElement).click();
      fixture.detectChanges();
      expect(closeAlert(fixture.nativeElement)).not.toBeNull();

      fakeApi.getCloseReadiness.mockReturnValue(of({ canClose: true, reasons: [] }));
      emit();
      await flush();
      fixture.detectChanges();

      expect(closeButton(fixture.nativeElement).getAttribute('aria-disabled')).toBeNull();
      expect(closeAlert(fixture.nativeElement)).toBeNull();
    });

    it('stays disabled when readiness cannot be loaded, and activating it tries again', async () => {
      readyTable({ canClose: true, reasons: [] });
      fakeApi.getCloseReadiness.mockReturnValue(
        throwError(() => new ApiError({ status: 0, title: 'Offline', urn: null })),
      );
      const fixture = await render();
      expect(closeButton(fixture.nativeElement).getAttribute('aria-disabled')).toBe('true');

      closeButton(fixture.nativeElement).click();
      fixture.detectChanges();
      expect(closeAlert(fixture.nativeElement)!.textContent).toContain('No se ha podido comprobar');

      fakeApi.getCloseReadiness.mockReturnValue(of({ canClose: true, reasons: [] }));
      closeButton(fixture.nativeElement).click();
      fixture.detectChanges();
      expect(closeButton(fixture.nativeElement).getAttribute('aria-disabled')).toBeNull();
      expect(closeAlert(fixture.nativeElement)).toBeNull();
    });

    const settled = () => new Promise((resolve) => setTimeout(resolve));

    it('asks for readiness again once the hub subscriptions are in place', async () => {
      readyTable({
        canClose: false,
        reasons: [{ code: 'evaluations-incomplete', blindCodes: ['A03'] }],
      });
      let joined!: () => void;
      fakeHub.joinTable.mockReturnValue(
        new Promise<void>((resolve) => {
          joined = resolve;
        }),
      );
      const fixture = await render();

      // The last submission lands before this client is in the table group: no event arrives.
      fakeApi.getCloseReadiness.mockReturnValue(of({ canClose: true, reasons: [] }));
      joined();
      await settled();
      fixture.detectChanges();

      expect(closeButton(fixture.nativeElement).getAttribute('aria-disabled')).toBeNull();
    });

    it('keeps the newest readiness when an older response arrives last', async () => {
      readyTable({ canClose: false, reasons: [{ code: 'order-not-fixed', blindCodes: [] }] });
      const fixture = await render();
      await settled();
      const older = new Subject<CloseReadiness>();
      const newer = new Subject<CloseReadiness>();
      fakeApi.getCloseReadiness.mockReturnValueOnce(older).mockReturnValueOnce(newer);

      tableProgressSubject.next({ tableId: 't1' });
      tableProgressSubject.next({ tableId: 't1' });
      newer.next({ canClose: true, reasons: [] });
      older.next({
        canClose: false,
        reasons: [{ code: 'evaluations-incomplete', blindCodes: ['A03'] }],
      });
      fixture.detectChanges();

      expect(closeButton(fixture.nativeElement).getAttribute('aria-disabled')).toBeNull();
    });

    it('does not claim a failure while readiness is still loading', async () => {
      readyTable({ canClose: true, reasons: [] });
      fakeApi.getCloseReadiness.mockReturnValue(new Subject<CloseReadiness>());
      const fixture = await render();

      closeButton(fixture.nativeElement).click();
      fixture.detectChanges();

      expect(closeAlert(fixture.nativeElement)).toBeNull();
    });

    it('shows a 409 from the close call next to the button and refreshes readiness', async () => {
      readyTable({ canClose: true, reasons: [] });
      fakeApi.closeTable.mockReturnValue(
        throwError(
          () =>
            new ApiError({
              status: 409,
              title: 'Evaluations incomplete',
              urn: 'urn:birrapoint:evaluations-incomplete',
              extensions: { missing: ['A03'] },
            }),
        ),
      );
      const fixture = await render();
      fakeApi.getCloseReadiness.mockReturnValue(
        of({
          canClose: false,
          reasons: [{ code: 'evaluations-incomplete', blindCodes: ['A03'] }],
        }),
      );

      closeButton(fixture.nativeElement).click();
      fixture.detectChanges();
      buttonWithText(fixture.nativeElement, 'Confirmar cierre de mesa').click();
      fixture.detectChanges();

      expect(closeAlert(fixture.nativeElement)!.textContent).toContain('A03');
      expect(closeButton(fixture.nativeElement).getAttribute('aria-disabled')).toBe('true');
    });

    it('closes the table only after the confirm step, then locks the UI', async () => {
      fakeApi.getMyTables.mockReturnValue(
        of([tableFixture({ orderFixed: true, orderFixedBy: 'Ada Lovelace' })]),
      );
      fakeApi.getTableSamples.mockReturnValue(of(doneSamplesFixture()));
      fakeApi.closeTable.mockReturnValue(of({ tableId: 't1' }));
      const fixture = createComponent();
      await flush();
      fixture.detectChanges();

      buttonWithText(fixture.nativeElement, 'Cerrar mesa').click();
      fixture.detectChanges();

      expect(fakeApi.closeTable).not.toHaveBeenCalled();
      expect(fixture.nativeElement.textContent).toContain('no se puede deshacer');

      buttonWithText(fixture.nativeElement, 'Confirmar cierre de mesa').click();
      fixture.detectChanges();
      await flush();
      fixture.detectChanges();

      expect(fakeApi.closeTable).toHaveBeenCalledWith('t1');
      expect(fixture.nativeElement.textContent).toContain('Mesa cerrada');
      expect(findButtonWithText(fixture.nativeElement, 'Cerrar mesa')).toBeUndefined();
    });

    it('cancelling the confirm step does not call closeTable', async () => {
      fakeApi.getMyTables.mockReturnValue(
        of([tableFixture({ orderFixed: true, orderFixedBy: 'Ada Lovelace' })]),
      );
      fakeApi.getTableSamples.mockReturnValue(of(doneSamplesFixture()));
      const fixture = createComponent();
      await flush();
      fixture.detectChanges();

      buttonWithText(fixture.nativeElement, 'Cerrar mesa').click();
      fixture.detectChanges();
      buttonWithText(fixture.nativeElement, 'Cancelar').click();
      fixture.detectChanges();

      expect(fakeApi.closeTable).not.toHaveBeenCalled();
      expect(fixture.nativeElement.textContent).not.toContain('no se puede deshacer');
      expect(fixture.nativeElement.textContent).not.toContain('Mesa cerrada');
    });

    it('shows the missing blind codes on a 409 evaluations-incomplete', async () => {
      fakeApi.getMyTables.mockReturnValue(
        of([tableFixture({ orderFixed: true, orderFixedBy: 'Ada Lovelace' })]),
      );
      fakeApi.getTableSamples.mockReturnValue(of(doneSamplesFixture()));
      fakeApi.closeTable.mockReturnValue(
        throwError(
          () =>
            new ApiError({
              status: 409,
              title: 'Evaluations incomplete',
              urn: 'urn:birrapoint:evaluations-incomplete',
              extensions: { missing: ['AB12', 'EF56'] },
            }),
        ),
      );
      const fixture = createComponent();
      await flush();
      fixture.detectChanges();

      buttonWithText(fixture.nativeElement, 'Cerrar mesa').click();
      fixture.detectChanges();
      buttonWithText(fixture.nativeElement, 'Confirmar cierre de mesa').click();
      fixture.detectChanges();
      await flush();
      fixture.detectChanges();

      expect(fixture.nativeElement.textContent).toContain('AB12');
      expect(fixture.nativeElement.textContent).toContain('EF56');
      expect(fixture.nativeElement.textContent).not.toContain('Mesa cerrada');
    });

    it('shows the affected blind codes on a 409 discrepancy-open', async () => {
      fakeApi.getMyTables.mockReturnValue(
        of([tableFixture({ orderFixed: true, orderFixedBy: 'Ada Lovelace' })]),
      );
      fakeApi.getTableSamples.mockReturnValue(of(doneSamplesFixture()));
      fakeApi.closeTable.mockReturnValue(
        throwError(
          () =>
            new ApiError({
              status: 409,
              title: 'Discrepancy open',
              urn: 'urn:birrapoint:discrepancy-open',
              extensions: { blindCodes: ['CD34'] },
            }),
        ),
      );
      const fixture = createComponent();
      await flush();
      fixture.detectChanges();

      buttonWithText(fixture.nativeElement, 'Cerrar mesa').click();
      fixture.detectChanges();
      buttonWithText(fixture.nativeElement, 'Confirmar cierre de mesa').click();
      fixture.detectChanges();
      await flush();
      fixture.detectChanges();

      expect(fixture.nativeElement.textContent).toContain('CD34');
      expect(fixture.nativeElement.textContent).not.toContain('Mesa cerrada');
    });

    it('treats a 409 table-closed race as success: shows the closed banner, no error', async () => {
      fakeApi.getMyTables.mockReturnValue(
        of([tableFixture({ orderFixed: true, orderFixedBy: 'Ada Lovelace' })]),
      );
      fakeApi.getTableSamples.mockReturnValue(of(doneSamplesFixture()));
      fakeApi.closeTable.mockReturnValue(
        throwError(
          () =>
            new ApiError({
              status: 409,
              title: 'Table already closed',
              urn: 'urn:birrapoint:table-closed',
            }),
        ),
      );
      const fixture = createComponent();
      await flush();
      fixture.detectChanges();

      buttonWithText(fixture.nativeElement, 'Cerrar mesa').click();
      fixture.detectChanges();
      buttonWithText(fixture.nativeElement, 'Confirmar cierre de mesa').click();
      fixture.detectChanges();
      await flush();
      fixture.detectChanges();

      expect(fixture.nativeElement.textContent).toContain('Mesa cerrada');
      expect(fixture.nativeElement.querySelector('[role="alert"]')).toBeNull();
      expect(findButtonWithText(fixture.nativeElement, 'Cerrar mesa')).toBeUndefined();
    });

    it('flips to the closed banner on a live TableClosed event without calling the API', async () => {
      fakeApi.getMyTables.mockReturnValue(
        of([tableFixture({ orderFixed: true, orderFixedBy: 'Ada Lovelace' })]),
      );
      fakeApi.getTableSamples.mockReturnValue(of(doneSamplesFixture()));
      const fixture = createComponent();
      await flush();
      fixture.detectChanges();

      tableClosedSubject.next({ tableId: 't1' });
      fixture.detectChanges();

      expect(fakeApi.closeTable).not.toHaveBeenCalled();
      expect(fixture.nativeElement.textContent).toContain('Mesa cerrada');
      expect(findButtonWithText(fixture.nativeElement, 'Cerrar mesa')).toBeUndefined();
    });

    it('ignores a TableClosed event for a different table', async () => {
      fakeApi.getMyTables.mockReturnValue(
        of([tableFixture({ orderFixed: true, orderFixedBy: 'Ada Lovelace' })]),
      );
      fakeApi.getTableSamples.mockReturnValue(of(doneSamplesFixture()));
      const fixture = createComponent();
      await flush();
      fixture.detectChanges();

      tableClosedSubject.next({ tableId: 'other-table' });
      fixture.detectChanges();

      expect(fixture.nativeElement.textContent).not.toContain('Mesa cerrada');
    });

    it('shows the closed banner immediately when loading an already-closed table', async () => {
      fakeApi.getMyTables.mockReturnValue(
        of([
          tableFixture({
            tableState: 'Closed',
            orderFixed: true,
            orderFixedBy: 'Ada Lovelace',
          }),
        ]),
      );
      fakeApi.getTableSamples.mockReturnValue(of(doneSamplesFixture()));
      const fixture = createComponent();
      await flush();
      fixture.detectChanges();

      expect(fixture.nativeElement.textContent).toContain('Mesa cerrada');
      expect(findButtonWithText(fixture.nativeElement, 'Cerrar mesa')).toBeUndefined();
    });
  });

  describe('discrepancy alerts', () => {
    it('shows no banner when there are no open discrepancies', async () => {
      const fixture = createComponent();
      await flush();
      fixture.detectChanges();

      expect(fixture.nativeElement.textContent).not.toContain('discrepancia abierta');
    });

    it('shows a banner linking to the discrepancy page when open discrepancies exist', async () => {
      fakeDiscrepancyApi.getDiscrepancies.mockReturnValue(of([discrepancyFixture()]));
      const fixture = createComponent();
      await flush();
      fixture.detectChanges();

      expect(fixture.nativeElement.textContent).toContain('1 discrepancia abierta en esta mesa.');
      expect(
        fixture.nativeElement.querySelector('a[href="/judge/tables/t1/discrepancies"]'),
      ).not.toBeNull();
    });

    it('pluralizes the banner text for more than one open discrepancy', async () => {
      fakeDiscrepancyApi.getDiscrepancies.mockReturnValue(
        of([discrepancyFixture(), discrepancyFixture({ alertId: 'a2', blindCode: 'CD34' })]),
      );
      const fixture = createComponent();
      await flush();
      fixture.detectChanges();

      expect(fixture.nativeElement.textContent).toContain('2 discrepancias abiertas en esta mesa.');
    });

    it('re-fetches and updates the banner count on a live DiscrepancyRaised event for this table', async () => {
      const fixture = createComponent();
      await flush();
      fixture.detectChanges();

      fakeDiscrepancyApi.getDiscrepancies.mockReturnValue(of([discrepancyFixture()]));
      discrepancyRaisedSubject.next({
        alertId: 'a1',
        tableId: 't1',
        blindCode: 'AB12',
        involvedJudgeIds: ['j1', 'j2'],
      });
      await flush();
      fixture.detectChanges();

      expect(fixture.nativeElement.textContent).toContain('1 discrepancia abierta en esta mesa.');
    });

    it('re-fetches and updates the banner count on a live DiscrepancyResolved event for this table', async () => {
      fakeDiscrepancyApi.getDiscrepancies.mockReturnValue(of([discrepancyFixture()]));
      const fixture = createComponent();
      await flush();
      fixture.detectChanges();
      expect(fixture.nativeElement.textContent).toContain('1 discrepancia abierta en esta mesa.');

      fakeDiscrepancyApi.getDiscrepancies.mockReturnValue(of([]));
      discrepancyResolvedSubject.next({ alertId: 'a1', tableId: 't1', blindCode: 'AB12' });
      await flush();
      fixture.detectChanges();

      expect(fixture.nativeElement.textContent).not.toContain('discrepancia abierta');
    });

    it('ignores a DiscrepancyRaised event for a different table', async () => {
      const fixture = createComponent();
      await flush();
      fixture.detectChanges();

      fakeDiscrepancyApi.getDiscrepancies.mockReturnValue(of([discrepancyFixture()]));
      discrepancyRaisedSubject.next({
        alertId: 'a1',
        tableId: 'other-table',
        blindCode: 'AB12',
        involvedJudgeIds: ['j1', 'j2'],
      });
      await flush();
      fixture.detectChanges();

      expect(fixture.nativeElement.textContent).not.toContain('discrepancia abierta');
    });

    it('shows a link to resolve discrepancies on a 409 discrepancy-open close error', async () => {
      fakeApi.getMyTables.mockReturnValue(
        of([tableFixture({ orderFixed: true, orderFixedBy: 'Ada Lovelace' })]),
      );
      fakeApi.getTableSamples.mockReturnValue(of(doneSamplesFixture()));
      fakeApi.closeTable.mockReturnValue(
        throwError(
          () =>
            new ApiError({
              status: 409,
              title: 'Discrepancy open',
              urn: 'urn:birrapoint:discrepancy-open',
              extensions: { blindCodes: ['CD34'] },
            }),
        ),
      );
      const fixture = createComponent();
      await flush();
      fixture.detectChanges();

      buttonWithText(fixture.nativeElement, 'Cerrar mesa').click();
      fixture.detectChanges();
      buttonWithText(fixture.nativeElement, 'Confirmar cierre de mesa').click();
      fixture.detectChanges();
      await flush();
      fixture.detectChanges();

      expect(
        fixture.nativeElement.querySelector('a[href="/judge/tables/t1/discrepancies"]'),
      ).not.toBeNull();
    });
  });

  describe('live judge removal (US12)', () => {
    it('joins the table SignalR group on init and leaves it on destroy', async () => {
      const fixture = createComponent();
      await flush();

      expect(fakeHub.joinTable).toHaveBeenCalledWith('t1');

      fixture.destroy();
      await flush();

      expect(fakeHub.leaveTable).toHaveBeenCalledWith('t1');
    });

    it('when this judge is the one removed: purges the outbox and navigates away with an ejection notice', async () => {
      fakeApi.getTableSamples
        .mockReturnValueOnce(of(samplesFixture()))
        .mockReturnValue(
          throwError(() => new ApiError({ status: 404, title: 'Not found', urn: null })),
        );
      const fixture = createComponent();
      await flush();
      fixture.detectChanges();

      judgeRemovedSubject.next({ tableId: 't1', judgeId: 'some-judge' });
      await flush();

      expect(fakeSync.rejectOutboxForTable).toHaveBeenCalledWith('t1');
      expect(navigateSpy).toHaveBeenCalledWith(['/judge', 'tables'], {
        state: { ejected: true, tableName: 'Table 1' },
      });
    });

    it('when a different judge at this table is removed: this session stays put, no-op', async () => {
      const fixture = createComponent();
      await flush();
      fixture.detectChanges();

      judgeRemovedSubject.next({ tableId: 't1', judgeId: 'some-other-judge' });
      await flush();

      expect(fakeSync.rejectOutboxForTable).not.toHaveBeenCalled();
      expect(navigateSpy).not.toHaveBeenCalled();
    });

    it('ignores a JudgeRemoved event for a different table', async () => {
      const fixture = createComponent();
      await flush();
      fixture.detectChanges();

      judgeRemovedSubject.next({ tableId: 'other-table', judgeId: 'some-judge' });
      await flush();

      expect(fakeApi.getTableSamples).toHaveBeenCalledTimes(1);
      expect(fakeSync.rejectOutboxForTable).not.toHaveBeenCalled();
      expect(navigateSpy).not.toHaveBeenCalled();
    });
  });
});
