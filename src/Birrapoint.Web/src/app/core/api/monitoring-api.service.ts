import { Injectable, inject } from '@angular/core';
import type { Observable } from 'rxjs';

import type { EvaluationDescriptors } from '../offline/db';
import { ApiClient } from './api-client.service';

// A beer of a table, by blind code and style only (FR-389), with how many of its active judges have evaluated it.
export interface SampleProgress {
  beerEntryId: string;
  blindCode: string;
  styleCode: string;
  styleName: string;
  sequenceOrder: number | null;
  completed: number;
  expected: number;
  hasOpenDiscrepancy: boolean;
}

// GET /competitions/{id}/progress response shape (contracts/rest-api.md §Monitoring, US9, US89).
export interface TableProgressSummary {
  tableId: string;
  name: string;
  state: 'Open' | 'Closed';
  completed: number;
  expected: number;
  percent: number;
  samples: SampleProgress[];
}

export type EvaluationState = 'Confirmed' | 'PendingConsensus';

// GET /competitions/{id}/tables/{tableId}/progress (US90). A judge and beer missing from `evaluations` are pending.
export interface TableProgressDetail extends TableProgressSummary {
  orderFixed: boolean;
  judges: { judgeId: string; displayName: string; removed: boolean; completed: number }[];
  evaluations: { judgeId: string; beerEntryId: string; status: EvaluationState; total: number }[];
  discrepancies: {
    alertId: string;
    beerEntryId: string;
    blindCode: string;
    judges: { judgeId: string; displayName: string; total: number }[];
  }[];
}

/** What a judge wrote about a beer. */
export interface EvaluationRecord {
  scores: { aroma: number; appearance: number; flavor: number; mouthfeel: number; overall: number };
  comments: {
    aroma: string;
    appearance: string;
    flavor: string;
    mouthfeel: string;
    overall: string;
  };
  total: number;
  status: string;
  descriptors: EvaluationDescriptors | null;
  feedback: string | null;
}

export interface EvaluationAuditItem extends EvaluationRecord {
  judgeDisplayName: string;
}

// GET /competitions/{id}/tables/{tableId}/judges/{judgeId}/evaluations (US91). `evaluation` is null while pending.
export interface JudgeEvaluations {
  tableId: string;
  tableName: string;
  tableState: 'Open' | 'Closed';
  judge: { judgeId: string; displayName: string; removed: boolean };
  samples: (Pick<
    SampleProgress,
    'beerEntryId' | 'blindCode' | 'styleCode' | 'styleName' | 'sequenceOrder'
  > & { evaluation: (EvaluationRecord & { submittedAt: string }) | null })[];
}

// GET /competitions/{id}/entries/{entryId}/evaluations response shape — the read-only audit
// drill-down (FR-038). consolidatedMean is null until the owning table has closed.
export interface EntryEvaluationsResult {
  blindCode: string;
  evaluations: EvaluationAuditItem[];
  consolidatedMean: number | null;
}

@Injectable({ providedIn: 'root' })
export class MonitoringApiService {
  private readonly apiClient = inject(ApiClient);

  getProgress(competitionId: string): Observable<TableProgressSummary[]> {
    return this.apiClient.get<TableProgressSummary[]>(`/competitions/${competitionId}/progress`);
  }

  getTableProgress(competitionId: string, tableId: string): Observable<TableProgressDetail> {
    return this.apiClient.get<TableProgressDetail>(
      `/competitions/${competitionId}/tables/${tableId}/progress`,
    );
  }

  getJudgeEvaluations(
    competitionId: string,
    tableId: string,
    judgeId: string,
  ): Observable<JudgeEvaluations> {
    return this.apiClient.get<JudgeEvaluations>(
      `/competitions/${competitionId}/tables/${tableId}/judges/${judgeId}/evaluations`,
    );
  }

  getEntryEvaluations(competitionId: string, entryId: string): Observable<EntryEvaluationsResult> {
    return this.apiClient.get<EntryEvaluationsResult>(
      `/competitions/${competitionId}/entries/${entryId}/evaluations`,
    );
  }
}
