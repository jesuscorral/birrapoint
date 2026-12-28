import { Injectable, inject } from '@angular/core';
import type { Observable } from 'rxjs';

import { ApiClient } from './api-client.service';

export type CompetitionState = 'Draft' | 'Active' | 'InEvaluation' | 'Finalized';

// Wire body for POST/PUT /competitions (contracts/rest-api.md §Competitions). Dates are DateOnly
// server-side, serialized as "YYYY-MM-DD".
export interface CompetitionPayload {
  name: string;
  venue: string;
  startDate: string;
  endDate: string;
  description?: string;
  logoUrl?: string;
  entryLimit?: number;
  registrationStart?: string;
  registrationEnd?: string;
  // Euro cents; leaving it out makes the competition free (FR-289).
  pricePerBeerCents?: number;
}

export interface CompetitionDetail {
  id: string;
  name: string;
  venue: string;
  startDate: string;
  endDate: string;
  description: string | null;
  logoUrl: string | null;
  entryLimit: number | null;
  registrationStart: string | null;
  registrationEnd: string | null;
  // Euro cents; null when free.
  pricePerBeerCents: number | null;
  state: CompetitionState;
  // Public identifier; null while Draft, permanent once published (FR-184).
  slug: string | null;
}

// Response shape for GET /competitions (contracts/rest-api.md §Competitions, US13) — the
// caller-owned summary subset, not the full wizard detail.
export interface CompetitionSummary {
  id: string;
  name: string;
  venue: string;
  startDate: string;
  endDate: string;
  state: CompetitionState;
  slug: string | null;
}

// GET/PUT /competitions/{id}/categories (contracts/rest-api.md §Competitions — wizard step 3).
export interface CompetitionCategory {
  id: string;
  name: string;
  displayOrder: number;
  styleCodes: string[];
}

export interface CompetitionCategoriesResponse {
  categories: CompetitionCategory[];
}

export interface CompetitionCategoryPayload {
  name: string;
  displayOrder: number;
  styleCodes: string[];
}

@Injectable({ providedIn: 'root' })
export class CompetitionsApiService {
  private readonly apiClient = inject(ApiClient);

  create(payload: CompetitionPayload): Observable<CompetitionDetail> {
    return this.apiClient.post<CompetitionDetail>('/competitions', payload);
  }

  update(id: string, payload: CompetitionPayload): Observable<CompetitionDetail> {
    return this.apiClient.put<CompetitionDetail>(`/competitions/${id}`, payload);
  }

  getById(id: string): Observable<CompetitionDetail> {
    return this.apiClient.get<CompetitionDetail>(`/competitions/${id}`);
  }

  list(): Observable<CompetitionSummary[]> {
    return this.apiClient.get<CompetitionSummary[]>('/competitions');
  }

  // FR-051/US13 Acceptance Scenario 5 — forward-only lifecycle advance (contracts/rest-api.md
  // POST /competitions/{id}/state). May 409 with urn:birrapoint:invalid-state-transition (raced
  // transition) or, for target "Finalized" only, urn:birrapoint:tables-still-open (extensions:
  // { openTableIds }) — both handled by the caller, not here.
  changeState(id: string, target: CompetitionState): Observable<{ state: CompetitionState }> {
    return this.apiClient.post<{ state: CompetitionState }>(`/competitions/${id}/state`, {
      target,
    });
  }

  getCategories(id: string): Observable<CompetitionCategoriesResponse> {
    return this.apiClient.get<CompetitionCategoriesResponse>(`/competitions/${id}/categories`);
  }

  setCategories(
    id: string,
    categories: CompetitionCategoryPayload[],
  ): Observable<CompetitionCategoriesResponse> {
    return this.apiClient.put<CompetitionCategoriesResponse>(`/competitions/${id}/categories`, {
      categories,
    });
  }
}
