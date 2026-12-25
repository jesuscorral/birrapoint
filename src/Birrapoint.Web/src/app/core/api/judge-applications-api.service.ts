import { Injectable, inject } from '@angular/core';
import type { Observable } from 'rxjs';

import { ApiClient } from './api-client.service';

import type { RegistrationState } from '../../shared/competitions/public-competition-format';

// contracts/rest-api.md §Judge applications (FR-215 to FR-223).

export type JudgeApplicationStatus = 'Pending' | 'Accepted' | 'Rejected' | 'Withdrawn';
export type JudgeDecision = 'Accepted' | 'Rejected';

export interface JudgeProfileData {
  bjcpRank: string | null;
  bjcpId: string | null;
  preferredCategory: string | null;
  preferences: string | null;
}

export interface OwnJudgeApplication {
  id: string;
  status: JudgeApplicationStatus;
  // The competition no longer takes decisions.
  selectionClosed: boolean;
  submittedAt: string;
  decidedAt?: string | null;
}

export interface JudgeApplicationForm {
  competitionName: string;
  registrationState: RegistrationState;
  canApply: boolean;
  profile: JudgeProfileData;
  application?: OwnJudgeApplication | null;
}

export interface MyJudgeApplication extends OwnJudgeApplication {
  competitionName: string;
  competitionSlug: string;
}

export interface JudgeApplicationReview extends JudgeProfileData {
  id: string;
  displayName: string;
  email: string;
  status: JudgeApplicationStatus;
  submittedAt: string;
  decidedAt: string | null;
}

@Injectable({ providedIn: 'root' })
export class JudgeApplicationsApiService {
  private readonly apiClient = inject(ApiClient);

  getForm(slug: string): Observable<JudgeApplicationForm> {
    return this.apiClient.get<JudgeApplicationForm>(
      `/competitions/by-slug/${encodeURIComponent(slug)}/judge-application`,
    );
  }

  submit(
    slug: string,
    profile: JudgeProfileData,
  ): Observable<{ id: string; status: JudgeApplicationStatus }> {
    return this.apiClient.post(
      `/competitions/by-slug/${encodeURIComponent(slug)}/judge-applications`,
      profile,
    );
  }

  listMine(): Observable<MyJudgeApplication[]> {
    return this.apiClient.get<MyJudgeApplication[]>('/me/judge-applications');
  }

  withdraw(applicationId: string): Observable<void> {
    return this.apiClient.post<void>(`/me/judge-applications/${applicationId}/withdraw`, {});
  }

  list(competitionId: string): Observable<JudgeApplicationReview[]> {
    return this.apiClient.get<JudgeApplicationReview[]>(
      `/competitions/${competitionId}/judge-applications`,
    );
  }

  decide(competitionId: string, applicationId: string, decision: JudgeDecision): Observable<void> {
    return this.apiClient.post<void>(
      `/competitions/${competitionId}/judge-applications/${applicationId}/decision`,
      { decision },
    );
  }
}
