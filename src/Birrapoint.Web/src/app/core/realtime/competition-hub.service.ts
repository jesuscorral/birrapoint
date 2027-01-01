import { Injectable, InjectionToken, inject, signal } from '@angular/core';
import { HubConnectionBuilder, HubConnectionState } from '@microsoft/signalr';
import type { HubConnection } from '@microsoft/signalr';
import Keycloak from 'keycloak-js';
import { Observable } from 'rxjs';

import { APP_CONFIG } from '../config/app-config.model';
import type { CompetitionHubServerEvents } from './competition-hub.events';

export type HubConnectionFactory = () => HubConnection;

/**
 * Injectable seam so tests substitute a hand-rolled fake HubConnection instead of a mocking
 * library (same "real/fake collaborator over mock" convention as the backend's tests).
 * The default factory captures the live Keycloak instance (provided by keycloak-angular)
 * so the hub handshake authenticates via `?access_token=`, per contracts/signalr-hub.md.
 */
export const COMPETITION_HUB_CONNECTION_FACTORY = new InjectionToken<HubConnectionFactory>(
  'COMPETITION_HUB_CONNECTION_FACTORY',
  {
    providedIn: 'root',
    factory: () => {
      const keycloak = inject(Keycloak);
      const config = inject(APP_CONFIG);
      return () =>
        new HubConnectionBuilder()
          .withUrl(`${config.apiBaseUrl}/hubs/competition`, {
            accessTokenFactory: () => keycloak.token ?? '',
            // @microsoft/signalr defaults withCredentials to true, which requires the backend's
            // CORS policy to set AllowCredentials — it doesn't (auth here is bearer-token via
            // ?access_token=, never cookies), so the negotiate request and any long-polling/SSE
            // fallback would fail the browser's CORS check without this.
            withCredentials: false,
          })
          .withAutomaticReconnect()
          .build();
    },
  },
);

/**
 * CompetitionHub client: connection lifecycle + group membership tracking so a dropped
 * connection re-joins every group the caller had joined once `onreconnected` fires — "clients
 * re-join their groups on onreconnected" per contracts/signalr-hub.md. Re-fetching state after
 * reconnect (events are notifications, not the source of truth) is each feature's job, not this
 * service's.
 */
@Injectable({ providedIn: 'root' })
export class CompetitionHubService {
  private readonly connectionFactory = inject(COMPETITION_HUB_CONNECTION_FACTORY);
  private connection: HubConnection | null = null;
  private starting: Promise<void> | null = null;

  private readonly joinedCompetitions = new Set<string>();
  private readonly joinedTables = new Set<string>();

  readonly state = signal(HubConnectionState.Disconnected);

  /** Resolves once connected, also when another page's start is still on its way. */
  async start(): Promise<void> {
    if (this.starting) {
      return this.starting;
    }
    if (this.connection) {
      return;
    }

    this.starting = this.connect().finally(() => (this.starting = null));
    return this.starting;
  }

  private async connect(): Promise<void> {
    const connection = this.connectionFactory();
    connection.onreconnecting(() => this.state.set(HubConnectionState.Reconnecting));
    connection.onclose(() => {
      // Fires when withAutomaticReconnect() gives up (retries exhausted) or stop() was called —
      // either way the connection is dead. Clear it so a later start() rebuilds instead of
      // silently no-op'ing forever.
      this.connection = null;
      this.state.set(HubConnectionState.Disconnected);
    });
    connection.onreconnected(() => void this.completeReconnect(connection));

    this.connection = connection;
    try {
      await connection.start();
    } catch (error) {
      this.connection = null;
      throw error;
    }
    this.state.set(HubConnectionState.Connected);
  }

  async stop(): Promise<void> {
    await this.connection?.stop();
    this.connection = null;
    this.joinedCompetitions.clear();
    this.joinedTables.clear();
    this.state.set(HubConnectionState.Disconnected);
  }

  async joinCompetitionAsOrganizer(competitionId: string): Promise<void> {
    await this.requireConnection().invoke('JoinCompetitionAsOrganizer', competitionId);
    this.joinedCompetitions.add(competitionId);
  }

  async leaveCompetition(competitionId: string): Promise<void> {
    await this.requireConnection().invoke('LeaveCompetition', competitionId);
    this.joinedCompetitions.delete(competitionId);
  }

  async joinTable(tableId: string): Promise<void> {
    await this.requireConnection().invoke('JoinTable', tableId);
    this.joinedTables.add(tableId);
  }

  async leaveTable(tableId: string): Promise<void> {
    await this.requireConnection().invoke('LeaveTable', tableId);
    this.joinedTables.delete(tableId);
  }

  on<K extends keyof CompetitionHubServerEvents>(
    event: K,
  ): Observable<CompetitionHubServerEvents[K]> {
    return new Observable((subscriber) => {
      const connection = this.requireConnection();
      const handler = (payload: CompetitionHubServerEvents[K]) => subscriber.next(payload);
      connection.on(event, handler);
      return () => connection.off(event, handler);
    });
  }

  // Consumers re-fetch on Connected, so it is only reported once events reach this client again.
  private async completeReconnect(connection: HubConnection): Promise<void> {
    await this.rejoinTrackedGroups(connection);
    if (this.connection === connection && connection.state === HubConnectionState.Connected) {
      this.state.set(HubConnectionState.Connected);
    }
  }

  private async rejoinTrackedGroups(connection: HubConnection): Promise<void> {
    // allSettled, not all: one rejoin failing (e.g. a removed judge, lost ownership) must not
    // abort the rest, and the caller chain starts fire-and-forget in onreconnected — an
    // unhandled rejection here would otherwise escape it.
    await Promise.allSettled([
      ...[...this.joinedCompetitions].map((id) =>
        connection.invoke('JoinCompetitionAsOrganizer', id),
      ),
      ...[...this.joinedTables].map((id) => connection.invoke('JoinTable', id)),
    ]);
  }

  private requireConnection(): HubConnection {
    if (!this.connection) {
      throw new Error(
        'CompetitionHubService: call start() before joining groups or subscribing to events.',
      );
    }

    return this.connection;
  }
}
