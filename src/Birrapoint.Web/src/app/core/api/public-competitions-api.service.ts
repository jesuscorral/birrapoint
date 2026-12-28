import { Injectable, inject } from '@angular/core';
import type { Observable } from 'rxjs';

import { ApiClient } from './api-client.service';

import type { RegistrationState } from '../../shared/competitions/public-competition-format';

// Anonymous reads (contracts/rest-api.md §Public competitions, FR-187, FR-188).

export type { RegistrationState };

export interface PublicCompetitionSummary {
  slug: string;
  name: string;
  venue: string;
  startDate: string;
  endDate: string;
  logoUrl: string | null;
  registrationStart: string | null;
  registrationEnd: string | null;
  registrationState: RegistrationState;
}

export interface PublicCompetitionDetail extends PublicCompetitionSummary {
  description: string | null;
  categories: { name: string; styles: { code: string; name: string }[] }[];
  entryLimit: number | null;
  // Euro cents; null when free (FR-292).
  pricePerBeerCents: number | null;
}

@Injectable({ providedIn: 'root' })
export class PublicCompetitionsApiService {
  private readonly apiClient = inject(ApiClient);

  list(): Observable<PublicCompetitionSummary[]> {
    return this.apiClient.get<PublicCompetitionSummary[]>('/public/competitions');
  }

  getBySlug(slug: string): Observable<PublicCompetitionDetail> {
    return this.apiClient.get<PublicCompetitionDetail>(
      `/public/competitions/${encodeURIComponent(slug)}`,
    );
  }
}
