import { DestroyRef, effect, inject, untracked } from '@angular/core';
import { HubConnectionState } from '@microsoft/signalr';
import type { MonoTypeOperatorFunction, Observable } from 'rxjs';
import { merge, Subject, throttleTime } from 'rxjs';

import type { CompetitionHubServerEvents } from './competition-hub.events';
import { CompetitionHubService } from './competition-hub.service';

const EVENTS = [
  'EvaluationCompleted',
  'TableOrderFixed',
  'DiscrepancyRaised',
  'DiscrepancyResolved',
  'TableClosed',
  'JudgeRemoved',
] as const;

type LiveEventName = (typeof EVENTS)[number];

export type LiveEvent = {
  [K in LiveEventName]: { name: K; payload: CompetitionHubServerEvents[K] };
}[LiveEventName];

export interface LiveCompetition {
  /** The data on screen may be old: ask for it again. */
  refresh$: Observable<unknown>;
  /** Each event as it arrives. */
  events$: Observable<LiveEvent>;
  /** The connection came back, or came late: any event may have been missed. */
  connected$: Observable<void>;
}

/** Turns a burst of events into one at once and one after it. */
export function burst<T>(): MonoTypeOperatorFunction<T> {
  return throttleTime(250, undefined, { leading: true, trailing: true });
}

/**
 * Follows the judging of a competition as its organizer (FR-387), for as long as the calling component lives; only one table
 * when `tableId` is given. Call it in an injection context. Events are notifications and REST has the truth
 * (contracts/signalr-hub.md), so whatever may have been missed, a lost connection included, ends in a refresh. Without a
 * connection the screen keeps working, without live changes.
 */
export function liveCompetition(competitionId: string, tableId?: string): LiveCompetition {
  const hub = inject(CompetitionHubService);
  const connected = new Subject<void>();
  const events = new Subject<LiveEvent>();
  const connectedAtStart = untracked(hub.state) === HubConnectionState.Connected;
  let asked = false;
  let joined = false;

  const listen = <K extends LiveEventName>(name: K) =>
    hub.on(name).subscribe((payload) => {
      if (tableId === undefined || payload.tableId === tableId) {
        events.next({ name, payload } as LiveEvent);
      }
    });
  let stopListening: (() => void)[] = [];

  const join = async () => {
    asked = true;
    stopListening = EVENTS.map((name) => {
      const subscription = listen(name);
      return () => subscription.unsubscribe();
    });
    try {
      await hub.joinCompetitionAsOrganizer(competitionId);
      joined = true;
      if (!connectedAtStart) {
        connected.next();
      }
    } catch {
      // Best effort: the next connection tries again.
      stopListening.forEach((stop) => stop());
      asked = false;
    }
  };

  // The service only reports Connected once it is back in its groups.
  effect(() => {
    if (hub.state() !== HubConnectionState.Connected) {
      return;
    }
    untracked(() => {
      if (joined) {
        connected.next();
      } else if (!asked) {
        void join();
      }
    });
  });

  hub.start().catch(() => {
    // Best effort, see above.
  });

  inject(DestroyRef).onDestroy(() => {
    stopListening.forEach((stop) => stop());
    connected.complete();
    events.complete();
    if (asked) {
      // Asked before the next page joins the same competition, so the server handles both in that order.
      hub.leaveCompetition(competitionId).catch(() => undefined);
    }
  });

  return {
    refresh$: merge(events, connected).pipe(burst()),
    events$: events.asObservable(),
    connected$: connected.asObservable(),
  };
}
