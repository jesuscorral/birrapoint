import Keycloak from 'keycloak-js';
import { ActivatedRoute, convertToParamMap, provideRouter } from '@angular/router';
import { signal } from '@angular/core';
import type { WritableSignal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { HubConnectionState } from '@microsoft/signalr';
import { of, Subject, throwError } from 'rxjs';

import { ApiError } from '../../core/api/api-error';
import { DispatchApiService } from '../../core/api/dispatch-api.service';
import type { DispatchStatusRow, ResultsArchiveResult } from '../../core/api/dispatch-api.service';
import { CompetitionHubService } from '../../core/realtime/competition-hub.service';
import type { DispatchProgressEvent } from '../../core/realtime/competition-hub.events';
import { ResultsDispatchComponent } from './results-dispatch.component';

function rowsFixture(overrides: Partial<DispatchStatusRow>[] = []): DispatchStatusRow[] {
  const base: DispatchStatusRow[] = [
    {
      participantId: 'p1',
      email: 'ada@example.com',
      status: 'Completed',
      attempts: 1,
      lastError: null,
    },
    {
      participantId: 'p2',
      email: 'grace@example.com',
      status: 'Failed',
      attempts: 3,
      lastError: 'SMTP timeout',
    },
  ];
  return overrides.length > 0 ? (overrides as DispatchStatusRow[]) : base;
}

describe('ResultsDispatchComponent', () => {
  let fakeDispatchApi: {
    getDispatchStatus: jest.Mock;
    retryDispatch: jest.Mock;
    downloadResultsArchive: jest.Mock;
  };
  let fakeHub: {
    start: jest.Mock;
    joinCompetitionAsOrganizer: jest.Mock;
    leaveCompetition: jest.Mock;
    on: jest.Mock;
    state: WritableSignal<HubConnectionState>;
  };
  let dispatchProgressSubject: Subject<DispatchProgressEvent>;
  let createObjectURLMock: jest.Mock;
  let revokeObjectURLMock: jest.Mock;
  let clickSpy: jest.SpyInstance;

  beforeEach(() => {
    dispatchProgressSubject = new Subject<DispatchProgressEvent>();

    fakeDispatchApi = {
      getDispatchStatus: jest.fn().mockReturnValue(of(rowsFixture())),
      retryDispatch: jest.fn().mockReturnValue(of(undefined)),
      downloadResultsArchive: jest
        .fn()
        .mockReturnValue(of<ResultsArchiveResult>({ ready: true, blob: new Blob(['zip']) })),
    };
    fakeHub = {
      start: jest.fn().mockResolvedValue(undefined),
      joinCompetitionAsOrganizer: jest.fn().mockResolvedValue(undefined),
      leaveCompetition: jest.fn().mockResolvedValue(undefined),
      on: jest.fn(() => dispatchProgressSubject.asObservable()),
      state: signal(HubConnectionState.Connected),
    };

    createObjectURLMock = jest.fn().mockReturnValue('blob:fake-url');
    revokeObjectURLMock = jest.fn();
    Object.defineProperty(URL, 'createObjectURL', {
      value: createObjectURLMock,
      writable: true,
    });
    Object.defineProperty(URL, 'revokeObjectURL', {
      value: revokeObjectURLMock,
      writable: true,
    });
    clickSpy = jest.spyOn(HTMLAnchorElement.prototype, 'click').mockImplementation(() => undefined);

    TestBed.configureTestingModule({
      providers: [
        {
          provide: Keycloak,
          useValue: { tokenParsed: { realm_access: { roles: ['ORGANIZER'] } }, logout: jest.fn() },
        },
        { provide: DispatchApiService, useValue: fakeDispatchApi },
        { provide: CompetitionHubService, useValue: fakeHub },
        provideRouter([]),
        // Must come after provideRouter([]) — it registers its own root ActivatedRoute, which
        // would otherwise win over this mock and silently drop the :id route param.
        {
          provide: ActivatedRoute,
          useValue: { snapshot: { paramMap: convertToParamMap({ id: 'c1' }) } },
        },
      ],
    });
  });

  afterEach(() => {
    clickSpy.mockRestore();
  });

  function createComponent() {
    const fixture = TestBed.createComponent(ResultsDispatchComponent);
    fixture.detectChanges();
    return fixture;
  }

  async function flush() {
    await Promise.resolve();
    await Promise.resolve();
  }

  function buttonWithText(root: Element, text: string): HTMLButtonElement | null {
    const buttons = [...root.querySelectorAll('button')] as HTMLButtonElement[];
    return buttons.find((button) => button.textContent?.trim() === text) ?? null;
  }

  it('renders the shared page shell topbar', () => {
    const fixture = createComponent();

    expect(fixture.nativeElement.querySelector('header')).not.toBeNull();
    expect(fixture.nativeElement.querySelectorAll('main').length).toBe(1);
  });

  it('loads and renders the per-participant dispatch status table', async () => {
    const fixture = createComponent();
    await flush();
    fixture.detectChanges();

    expect(fakeDispatchApi.getDispatchStatus).toHaveBeenCalledWith('c1');
    const text = fixture.nativeElement.textContent as string;
    expect(text).toContain('ada@example.com');
    expect(text).toContain('Completado');
    expect(text).toContain('grace@example.com');
    expect(text).toContain('Fallido');
    expect(text).toContain('SMTP timeout');
  });

  it('explains a failed email in Spanish, with the technical detail below in English (FR-377)', async () => {
    const fixture = createComponent();
    await flush();
    fixture.detectChanges();

    const row = fixture.nativeElement.querySelector('[data-participant-id="p2"]') as HTMLElement;
    expect(row.textContent).toContain('No se ha podido enviar el correo.');
    expect(row.querySelector('[lang="en"]')?.textContent).toBe('SMTP timeout');
    expect(
      fixture.nativeElement.querySelector('[data-participant-id="p1"] [lang="en"]'),
    ).toBeNull();

    dispatchProgressSubject.next({
      jobType: 'SendResultEmail',
      status: 'Failed',
      detail: 'Mailbox full',
    });
    fixture.detectChanges();

    const notice = fixture.nativeElement.querySelector('.pipeline-stage') as HTMLElement;
    expect(notice.textContent).toContain('No se ha podido enviar el correo.');
    expect(notice.querySelector('[lang="en"]')?.textContent).toBe('Mailbox full');
  });

  it('surfaces a load error message when the dispatch status request fails', async () => {
    fakeDispatchApi.getDispatchStatus.mockReturnValue(
      throwError(
        () => new ApiError({ status: 500, title: 'Ha ocurrido un error inesperado.', urn: null }),
      ),
    );
    const fixture = createComponent();
    await flush();
    fixture.detectChanges();

    const alert = fixture.nativeElement.querySelector('[role="alert"]');
    expect(alert?.textContent).toContain('Algo ha fallado en el servidor');
  });

  it('joins the competition SignalR group on init and leaves it on destroy', async () => {
    const fixture = createComponent();
    await flush();

    expect(fakeHub.start).toHaveBeenCalled();
    expect(fakeHub.joinCompetitionAsOrganizer).toHaveBeenCalledWith('c1');

    fixture.destroy();
    await flush();

    expect(fakeHub.leaveCompetition).toHaveBeenCalledWith('c1');
  });

  it('shows a live pipeline-stage indicator from a DispatchProgress event', async () => {
    const fixture = createComponent();
    await flush();
    fixture.detectChanges();

    dispatchProgressSubject.next({ jobType: 'GeneratePdfs', status: 'Running' });
    fixture.detectChanges();

    expect(fixture.nativeElement.textContent).toContain('Creando los PDF');
    expect(fixture.nativeElement.textContent).toContain('curso');
  });

  it('only shows a Retry button for Failed rows', async () => {
    const fixture = createComponent();
    await flush();
    fixture.detectChanges();

    const completedRow = fixture.nativeElement.querySelector('[data-participant-id="p1"]');
    const failedRow = fixture.nativeElement.querySelector('[data-participant-id="p2"]');

    expect(buttonWithText(completedRow, 'Reintentar')).toBeNull();
    expect(buttonWithText(failedRow, 'Reintentar')).not.toBeNull();
  });

  it('retries a single failed participant and refreshes the list', async () => {
    const fixture = createComponent();
    await flush();
    fixture.detectChanges();
    fakeDispatchApi.getDispatchStatus.mockClear();

    const failedRow = fixture.nativeElement.querySelector('[data-participant-id="p2"]');
    buttonWithText(failedRow, 'Reintentar')!.click();
    fixture.detectChanges();
    await flush();
    fixture.detectChanges();

    expect(fakeDispatchApi.retryDispatch).toHaveBeenCalledWith('c1', ['p2']);
    expect(fakeDispatchApi.getDispatchStatus).toHaveBeenCalledWith('c1');
  });

  it('surfaces a retry error without crashing', async () => {
    fakeDispatchApi.retryDispatch.mockReturnValue(
      throwError(
        () => new ApiError({ status: 500, title: 'Ha ocurrido un error inesperado.', urn: null }),
      ),
    );
    const fixture = createComponent();
    await flush();
    fixture.detectChanges();

    const failedRow = fixture.nativeElement.querySelector('[data-participant-id="p2"]');
    buttonWithText(failedRow, 'Reintentar')!.click();
    fixture.detectChanges();
    await flush();
    fixture.detectChanges();

    const alert = fixture.nativeElement.querySelector('[role="alert"]');
    expect(alert?.textContent).toContain('Algo ha fallado en el servidor');
  });

  it('offers a "Retry all failed" bulk action when more than one row failed', async () => {
    fakeDispatchApi.getDispatchStatus.mockReturnValue(
      of(
        rowsFixture([
          { participantId: 'p1', email: 'a@x.com', status: 'Failed', attempts: 3, lastError: 'x' },
          { participantId: 'p2', email: 'b@x.com', status: 'Failed', attempts: 3, lastError: 'y' },
        ]),
      ),
    );
    const fixture = createComponent();
    await flush();
    fixture.detectChanges();

    const bulkButton = buttonWithText(fixture.nativeElement, 'Reintentar todos los fallidos');
    expect(bulkButton).not.toBeNull();
    bulkButton!.click();
    fixture.detectChanges();
    await flush();

    expect(fakeDispatchApi.retryDispatch).toHaveBeenCalledWith('c1', ['p1', 'p2']);
  });

  it('does not offer the bulk retry action when zero or one rows failed', async () => {
    const fixture = createComponent();
    await flush();
    fixture.detectChanges();

    expect(buttonWithText(fixture.nativeElement, 'Reintentar todos los fallidos')).toBeNull();
  });

  it('disables the download action until the archive is ready', async () => {
    fakeDispatchApi.getDispatchStatus.mockReturnValue(
      of([
        { participantId: 'p1', email: 'a@x.com', status: 'Pending', attempts: 0, lastError: null },
      ]),
    );
    const fixture = createComponent();
    await flush();
    fixture.detectChanges();

    const downloadButton = buttonWithText(fixture.nativeElement, 'Descargar resultados (ZIP)');
    expect(downloadButton!.disabled).toBe(true);
  });

  it('enables downloading once a live BundleZip Completed event arrives', async () => {
    fakeDispatchApi.getDispatchStatus.mockReturnValue(
      of([
        { participantId: 'p1', email: 'a@x.com', status: 'Pending', attempts: 0, lastError: null },
      ]),
    );
    const fixture = createComponent();
    await flush();
    fixture.detectChanges();

    dispatchProgressSubject.next({ jobType: 'BundleZip', status: 'Completed' });
    fixture.detectChanges();

    const downloadButton = buttonWithText(fixture.nativeElement, 'Descargar resultados (ZIP)');
    expect(downloadButton!.disabled).toBe(false);
  });

  it('treats every row reaching a terminal status as a fallback readiness signal', async () => {
    const fixture = createComponent();
    await flush();
    fixture.detectChanges();

    const downloadButton = buttonWithText(fixture.nativeElement, 'Descargar resultados (ZIP)');
    expect(downloadButton!.disabled).toBe(false);
  });

  it('triggers a blob download when the archive is ready', async () => {
    const fixture = createComponent();
    await flush();
    fixture.detectChanges();

    buttonWithText(fixture.nativeElement, 'Descargar resultados (ZIP)')!.click();
    await flush();
    fixture.detectChanges();

    expect(fakeDispatchApi.downloadResultsArchive).toHaveBeenCalledWith('c1');
    expect(createObjectURLMock).toHaveBeenCalled();
    expect(clickSpy).toHaveBeenCalled();

    // The revoke is deferred to a macrotask (not called synchronously right after click()) so a
    // still-in-flight download in some engines, incl. iOS Safari, isn't cancelled by revoking the
    // object URL too eagerly — wait out that same macrotask here.
    await new Promise((resolve) => setTimeout(resolve, 0));
    expect(revokeObjectURLMock).toHaveBeenCalledWith('blob:fake-url');
  });

  it('shows a status message instead of downloading when the archive is not actually ready yet', async () => {
    fakeDispatchApi.downloadResultsArchive.mockReturnValue(
      of<ResultsArchiveResult>({ ready: false, status: 'Running' }),
    );
    const fixture = createComponent();
    await flush();
    fixture.detectChanges();

    buttonWithText(fixture.nativeElement, 'Descargar resultados (ZIP)')!.click();
    await flush();
    fixture.detectChanges();

    expect(clickSpy).not.toHaveBeenCalled();
    expect(fixture.nativeElement.textContent).toContain('curso');
  });

  it('refreshes the dispatch status list on a manual refresh action', async () => {
    const fixture = createComponent();
    await flush();
    fixture.detectChanges();
    fakeDispatchApi.getDispatchStatus.mockClear();

    buttonWithText(fixture.nativeElement, 'Actualizar estado')!.click();
    await flush();
    fixture.detectChanges();

    expect(fakeDispatchApi.getDispatchStatus).toHaveBeenCalledWith('c1');
  });
});
