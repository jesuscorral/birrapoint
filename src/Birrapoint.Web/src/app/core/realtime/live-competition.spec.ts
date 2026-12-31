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
    open();
    await flush();
    expect(hub.joinCompetitionAsOrganizer).toHaveBeenCalledWith('c1');
    expect(refreshes).toBe(0);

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
    open();
    await flush();

    for (let i = 0; i < 10; i++) {
      emit('EvaluationCompleted');
    }
    expect(refreshes).toBe(1);
    jest.advanceTimersByTime(250);
    expect(refreshes).toBe(2);
  });

  it('ignores the other tables when it watches one', async () => {
    open('t1');
    await flush();

    emit('EvaluationCompleted', 't2');
    expect(refreshes).toBe(0);
    emit('EvaluationCompleted', 't1');
    expect(refreshes).toBe(1);
  });

  it('refreshes when the connection comes back', async () => {
    const fixture = open();
    await flush();

    hub.state.set(HubConnectionState.Reconnecting);
    fixture.detectChanges();
    hub.state.set(HubConnectionState.Connected);
    fixture.detectChanges();

    expect(refreshes).toBe(1);
    expect(hub.joinCompetitionAsOrganizer).toHaveBeenCalledTimes(1);
  });

  it('refreshes once joined when it was not connected yet, as something may have been missed', async () => {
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
    const joined = open();
    await flush();
    joined.destroy();
    expect(hub.leaveCompetition).toHaveBeenCalledWith('c1');

    hub.leaveCompetition.mockClear();
    hub.state.set(HubConnectionState.Disconnected);
    open().destroy();
    expect(hub.leaveCompetition).not.toHaveBeenCalled();
  });

  it('stays quiet when the connection cannot start', async () => {
    hub.state.set(HubConnectionState.Disconnected);
    hub.start.mockRejectedValue(new Error('no connection'));
    open();
    await flush();

    expect(refreshes).toBe(0);
  });
});
