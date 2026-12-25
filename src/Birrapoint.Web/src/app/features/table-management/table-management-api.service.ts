import { Injectable, inject } from '@angular/core';
import type { Observable } from 'rxjs';

import { ApiClient } from '../../core/api/api-client.service';
import type { AllergyDeclaration } from '../../shared/judges/allergies';

export type TableState = 'Open' | 'Closed';

export interface TableJudge {
  id: string;
  email: string;
  displayName: string;
}

export interface TableSample {
  beerEntryId: string;
  blindCode: string;
  styleCode: string;
  styleName: string;
  // Real ABV% of this specific beer entry (distinct from abvLow/abvHigh, the BJCP style's
  // declared range — kept alongside it as a secondary/contextual field).
  abvPercent: number;
  abvLow: number | null;
  abvHigh: number | null;
  notValidForBos: boolean;
  // The organizer-defined competition category (wizard step 3) this entry was imported
  // under — null for entries created outside the import flow.
  competitionCategoryName: string | null;
  // The BJCP taxonomy's own category (e.g. "21"/"IPA") — an independent axis from
  // competitionCategoryName; null only when styleCode has no catalog row.
  bjcpCategoryNumber: string | null;
  bjcpCategoryName: string | null;
}

export interface TableProgress {
  submitted: number;
  total: number;
}

export interface TableStats {
  // Average of the table's entries' real ABV% (TableSample.abvPercent) — NOT the BJCP style
  // declared ABV-range midpoint.
  meanAbv: number | null;
  styleCount: number;
  styles: string[];
}

// GET /tables shape (contracts/rest-api.md §Tables).
export interface TableSummary {
  id: string;
  name: string;
  state: TableState;
  judges: TableJudge[];
  samples: TableSample[];
  progress: TableProgress;
  stats: TableStats;
}

// POST/PUT response: the table plus entries newly flagged Not Valid for BOS by this call (FR-018).
export interface TableMutationResult extends TableSummary {
  bosFlaggedEntryIds: string[];
}

export interface JudgeListItem {
  id: string;
  email: string;
  displayName: string;
  // Null when nothing was declared, which does not mean that there are no allergies (FR-258).
  allergies: AllergyDeclaration | null;
}

// Full-desired-state body for POST/PUT — replaces the table's entire judge/entry set each call.
export interface TableAssignmentRequest {
  name: string;
  judgeIds: string[];
  beerEntryIds: string[];
}

@Injectable({ providedIn: 'root' })
export class TableManagementApiService {
  private readonly apiClient = inject(ApiClient);

  getTables(competitionId: string): Observable<TableSummary[]> {
    return this.apiClient.get<TableSummary[]>(`/competitions/${competitionId}/tables`);
  }

  getJudges(competitionId: string): Observable<JudgeListItem[]> {
    return this.apiClient.get<JudgeListItem[]>(`/competitions/${competitionId}/judges`);
  }

  createTable(
    competitionId: string,
    request: TableAssignmentRequest,
  ): Observable<TableMutationResult> {
    return this.apiClient.post<TableMutationResult>(
      `/competitions/${competitionId}/tables`,
      request,
    );
  }

  updateTable(
    competitionId: string,
    tableId: string,
    request: TableAssignmentRequest,
  ): Observable<TableMutationResult> {
    return this.apiClient.put<TableMutationResult>(
      `/competitions/${competitionId}/tables/${tableId}`,
      request,
    );
  }
}
