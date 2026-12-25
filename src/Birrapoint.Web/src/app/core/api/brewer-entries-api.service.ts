import { Injectable, inject } from '@angular/core';
import { map } from 'rxjs';
import type { Observable } from 'rxjs';

import { ApiClient } from './api-client.service';

import type { RegistrationState } from '../../shared/competitions/public-competition-format';
import type {
  BeerCategory,
  BeerLimits,
  BeerPayload,
} from '../../shared/entries/beer-form/beer.model';

// contracts/rest-api.md §Brewer registration (FR-235 to FR-247).

export interface BrewerDetails {
  fullName: string;
  acceMemberNumber?: string;
  dateOfBirth?: string;
  phone?: string;
}

export interface EntryForm {
  competitionName: string;
  registrationState: RegistrationState;
  categories: BeerCategory[];
  // null when the competition has no entry limit.
  placesLeft: number | null;
  beersLeft: number;
  limits: BeerLimits;
  consentVersion: string;
  // null for an account without an email.
  email: string | null;
  brewer: Partial<{ [K in keyof BrewerDetails]: string | null }>;
}

export interface RegisterEntriesRequest {
  submissionId: string;
  brewer: BrewerDetails;
  beers: BeerPayload[];
  consent: { accepted: true; version: string };
}

export interface RegisterEntriesResponse {
  entries: { id: string; beerName: string; status: 'Registered' }[];
}

export interface Registration extends RegisterEntriesResponse {
  // 200: an earlier send with the same submission id was stored, so nothing new was (FR-243).
  alreadyRegistered: boolean;
}

@Injectable({ providedIn: 'root' })
export class BrewerEntriesApiService {
  private readonly apiClient = inject(ApiClient);

  getForm(slug: string): Observable<EntryForm> {
    return this.apiClient.get<EntryForm>(`${this.path(slug)}/entry-form`);
  }

  register(slug: string, request: RegisterEntriesRequest): Observable<Registration> {
    return this.apiClient
      .postForResponse<RegisterEntriesResponse>(`${this.path(slug)}/entries`, request)
      .pipe(map(({ status, body }) => ({ ...body!, alreadyRegistered: status === 200 })));
  }

  private path(slug: string): string {
    return `/competitions/by-slug/${encodeURIComponent(slug)}`;
  }
}
