import { Component, signal } from '@angular/core';
import type { WritableSignal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { HubConnectionState } from '@microsoft/signalr';
import { Subject } from 'rxjs';

import { CompetitionHubService } from './competition-hub.service';
import { liveCompetition } from './live-competition';

const flush = async () => {
  for (let i = 0; i < 5; i++) {
    await Promise.resolve();
  }
};

describe('liveCompetition', () => {
  let events: Map<string, Subject<unknown>>;
  let hub: {
    state: WritableSignal<HubConnectionState>;
    start: jest.Mock;
    joinCompetitionAsOrganizer: jest.Mock;
    leaveCompetition: jest.Mock;
    on: jest.Mock;
  };
  let refreshes: number;

  beforeEach(() => {
    jest.useFakeTimers();
    refreshes = 0;
    events = new Map();
    hub = {
      state: signal(HubConnectionState.Connected),
      start: jest.fn().mockResolvedValue(undefined),
      joinCompetitionAsOrganizer: jest.fn().mockResolvedValue(undefined),
      leaveCompetition: jest.fn().mockResolvedValue(undefined),
      on: jest.fn((name: string) => {
        const subject = events.get(name) ?? new Subject<unknown>();
        events.set(name, subject);
        return subject;
      }),
    };
    TestBed.configureTestingModule({
      providers: [{ provide: CompetitionHubService, useValue: hub }],
    });
  });

  afterEach(() => jest.useRealTimers());

  /** The page is open and in the group; the refresh that joining asks for is over (FR-387). */
  async function joined(tableId?: string) {
    const fixture = open(tableId);
    await flush();
    jest.advanceTimersByTime(1000);
    refreshes = 0;
    return fixture;
  }

  function open(tableId?: string) {
    @Component({ template: '' })
    class HostComponent {
      readonly live = liveCompetition('c1', tableId);
      constructor() {
        this.live.refresh$.subscribe(() => refreshes++);
      }
    }
    const fixture = TestBed.createComponent(HostComponent);
    fixture.detectChanges();
    return fixture;
  }

  const emit = (name: string, tableId = 't1') => events.get(name)!.next({ tableId });

  it('asks for the data again on every event of the competition', async () => {
    await joined();
    expect(hub.joinCompetitionAsOrganizer).toHaveBeenCalledWith('c1');

    const names = [
      'EvaluationCompleted',
      'TableOrderFixed',
      'DiscrepancyRaised',
      'DiscrepancyResolved',
      'TableClosed',
      'JudgeRemoved',
    ];
    names.forEach((name, i) => {
      emit(name);
      expect(refreshes).toBe(i + 1);
      jest.advanceTimersByTime(1000);
    });
  });

  it('joins a burst of events in two refreshes, the last one after all of them', async () => {
    await joined();

    for (let i = 0; i < 10; i++) {
      emit('EvaluationCompleted');
    }
    expect(refreshes).toBe(1);
    jest.advanceTimersByTime(250);
    expect(refreshes).toBe(2);
  });

  it('ignores the other tables when it watches one', async () => {
    await joined('t1');

    emit('EvaluationCompleted', 't2');
    expect(refreshes).toBe(0);
    emit('EvaluationCompleted', 't1');
    expect(refreshes).toBe(1);
  });

  it('refreshes when the connection comes back', async () => {
    const fixture = await joined();

    hub.state.set(HubConnectionState.Reconnecting);
    fixture.detectChanges();
    hub.state.set(HubConnectionState.Connected);
    fixture.detectChanges();

    expect(refreshes).toBe(1);
    expect(hub.joinCompetitionAsOrganizer).toHaveBeenCalledTimes(1);
  });

  it('refreshes once joined, as an event may have been missed since the page asked for its data', async () => {
    open();
    expect(refreshes).toBe(0);
    await flush();

    expect(refreshes).toBe(1);
  });

  it('joins and refreshes when the connection arrives after the page', async () => {
    hub.state.set(HubConnectionState.Disconnected);
    const fixture = open();
    await flush();
    expect(hub.joinCompetitionAsOrganizer).not.toHaveBeenCalled();

    hub.state.set(HubConnectionState.Connected);
    fixture.detectChanges();
    await flush();

    expect(hub.joinCompetitionAsOrganizer).toHaveBeenCalledTimes(1);
    expect(refreshes).toBe(1);
  });

  it('leaves the group on destroy, only if it had asked to join', async () => {
    (await joined()).destroy();
    expect(hub.leaveCompetition).toHaveBeenCalledWith('c1');

    hub.leaveCompetition.mockClear();
    hub.state.set(HubConnectionState.Disconnected);
    open().destroy();
    expect(hub.leaveCompetition).not.toHaveBeenCalled();
  });

  it('starts again when the connection is lost for good, and joins and refreshes on the new one', async () => {
    const fixture = await joined();
    hub.start.mockClear();

    hub.state.set(HubConnectionState.Disconnected);
    fixture.detectChanges();
    jest.advanceTimersByTime(5000);
    expect(hub.start).toHaveBeenCalledTimes(1);

    // A new connection: neither the group nor the listeners of the old one are in it.
    hub.on.mockClear();
    hub.state.set(HubConnectionState.Connected);
    fixture.detectChanges();
    await flush();
    expect(hub.joinCompetitionAsOrganizer).toHaveBeenCalledTimes(2);
    expect(hub.on).toHaveBeenCalledTimes(6);
    expect(refreshes).toBe(1);

    jest.advanceTimersByTime(1000);
    emit('EvaluationCompleted');
    expect(refreshes).toBe(2);
  });

  it('keeps trying while the connection cannot start, until the page closes', async () => {
    hub.state.set(HubConnectionState.Disconnected);
    hub.start.mockRejectedValue(new Error('no connection'));
    const fixture = open();
    for (let attempt = 1; attempt <= 3; attempt++) {
      await flush();
      expect(hub.start).toHaveBeenCalledTimes(attempt);
      jest.advanceTimersByTime(5000);
    }
    expect(refreshes).toBe(0);

    // One attempt is on its way when the page closes.
    fixture.destroy();
    await flush();
    jest.advanceTimersByTime(60_000);
    expect(hub.start).toHaveBeenCalledTimes(4);
  });
});
