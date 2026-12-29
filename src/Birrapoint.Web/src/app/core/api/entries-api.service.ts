import { Injectable, inject } from '@angular/core';
import { map } from 'rxjs';
import type { Observable } from 'rxjs';

import { ApiClient } from './api-client.service';
import type { EntryStatus } from './brewer-entries-api.service';
import type { EntryPaymentStatus } from './entry-payments-api.service';

// GET /entries shape (contracts/rest-api.md §Entries) — tastingTableId/tastingTableName are null
// when unassigned.
export interface EntryListItem {
  id: string;
  blindCode: string;
  styleCode: string;
  styleName: string;
  // Real ABV% of this specific beer entry (distinct from abvLow/abvHigh, the BJCP style's
  // declared range).
  abvPercent: number;
  abvLow: number | null;
  abvHigh: number | null;
  beerName: string;
  notValidForBos: boolean;
  tastingTableId: string | null;
  tastingTableName: string | null;
  // The organizer-defined competition category (wizard step 3) the beer was
  // registered in — null once a withdrawn beer's category is removed.
  competitionCategoryName: string | null;
  // The BJCP taxonomy's own category (e.g. "21"/"IPA") — an independent axis from
  // competitionCategoryName; null only when styleCode has no catalog row.
  bjcpCategoryNumber: string | null;
  bjcpCategoryName: string | null;
}

// GET /registrations shape: every entry whatever its status, for its organizer (FR-338).
export interface Registration {
  id: string;
  blindCode: string;
  brewerName: string;
  brewerEmail: string;
  beerName: string | null;
  categoryName: string | null;
  styleCode: string;
  styleName: string;
  status: EntryStatus;
  paymentStatus: 'Free' | EntryPaymentStatus;
}

// Promoted out of table-management-api.service (same reasoning as CompetitionsApiService/
// CatalogApiService): consumed by table-management and, now, the monitoring dashboard.
@Injectable({ providedIn: 'root' })
export class EntriesApiService {
  private readonly apiClient = inject(ApiClient);

  getEntries(competitionId: string): Observable<EntryListItem[]> {
    return this.apiClient.get<EntryListItem[]>(`/competitions/${competitionId}/entries`);
  }

  getRegistrations(competitionId: string): Observable<Registration[]> {
    return this.apiClient.get<Registration[]>(`/competitions/${competitionId}/registrations`);
  }

  exportRegistrations(competitionId: string): Observable<Blob> {
    return this.apiClient
      .getBlob(`/competitions/${competitionId}/registrations/export`)
      .pipe(map((response) => response.body!));
  }
}
