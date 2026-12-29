import { Injectable, inject } from '@angular/core';
import { map } from 'rxjs';
import type { Observable } from 'rxjs';

import { ApiClient } from './api-client.service';
import type { EntryPaymentStatus } from './entry-payments-api.service';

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
  // Euro cents; null when free (FR-292).
  pricePerBeerCents: number | null;
  // The organizer's account cannot charge now (FR-298).
  paymentsPaused: boolean;
  brewer: Partial<{ [K in keyof BrewerDetails]: string | null }>;
}

export interface RegisterEntriesRequest {
  submissionId: string;
  brewer: BrewerDetails;
  beers: BeerPayload[];
  consent: { accepted: true; version: string };
  // The price the brewer saw, never the amount charged (FR-294).
  pricePerBeerCents?: number;
}

export type EntryStatus = 'Registered' | 'Withdrawn' | 'PendingPayment' | 'Expired';

export interface RegisterEntriesResponse {
  entries: { id: string; beerName: string; status: EntryStatus }[];
  // null when free. Without `checkoutUrl` it can no longer be paid.
  payment?: { id: string; checkoutUrl: string | null } | null;
}

export interface Registration extends RegisterEntriesResponse {
  // 200: an earlier send with the same submission id was stored, so nothing new was (FR-243).
  alreadyRegistered: boolean;
}

export type LockedReason = 'registration-closed' | 'at-table' | 'withdrawn' | 'expired';

// A beer of the signed-in brewer (FR-262, FR-263). It carries no blind code, table or mark (FR-265).
export interface MyEntry {
  id: string;
  // null only in a beer that came from the retired import.
  beerName: string | null;
  categoryName?: string | null;
  styleCode: string;
  styleName: string;
  status: EntryStatus;
  // Only while it waits for payment, once paid, or when the money has to be returned (FR-320).
  payment?: {
    id: string;
    status: EntryPaymentStatus;
    payUntil: string;
    canContinue: boolean;
  } | null;
  // null while it can be changed.
  lockedReason: LockedReason | null;
  version: number;
  abvPercent: number;
  brewDate?: string | null;
  bottlingDate?: string | null;
  malts?: string | null;
  hops?: string | null;
  yeast?: string | null;
  otherIngredients?: string | null;
  entryInstructions?: string | null;
  collaboratorEmails: string[];
  submittedAt: string;
}

export interface MyCompetition {
  competitionId: string;
  competitionName: string;
  competitionSlug: string;
  canAdd: boolean;
  entries: MyEntry[];
}

export interface MyEntryDetail {
  competitionName: string;
  competitionSlug: string;
  entry: MyEntry;
  categoryId?: string | null;
  categories: BeerCategory[];
  limits: BeerLimits;
}

export type EntryUpdate = BeerPayload & { version: number };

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

  listMine(): Observable<MyCompetition[]> {
    return this.apiClient.get<MyCompetition[]>('/me/entries');
  }

  getMine(id: string): Observable<MyEntryDetail> {
    return this.apiClient.get<MyEntryDetail>(this.entryPath(id));
  }

  update(id: string, change: EntryUpdate): Observable<MyEntry> {
    return this.apiClient.put<MyEntry>(this.entryPath(id), change);
  }

  withdraw(id: string): Observable<void> {
    return this.apiClient.post<void>(`${this.entryPath(id)}/withdraw`, {});
  }

  private entryPath(id: string): string {
    return `/me/entries/${encodeURIComponent(id)}`;
  }

  private path(slug: string): string {
    return `/competitions/by-slug/${encodeURIComponent(slug)}`;
  }
}
