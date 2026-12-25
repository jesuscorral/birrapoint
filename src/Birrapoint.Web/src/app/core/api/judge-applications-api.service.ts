import { Injectable, inject } from '@angular/core';
import type { Observable } from 'rxjs';

import { ApiClient } from './api-client.service';

import type { AllergyDeclaration, AllergyInput } from '../../shared/judges/allergies';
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

export interface JudgeAccountProfile extends JudgeProfileData {
  // Null when nothing was declared, which does not mean that there are no allergies (FR-258).
  allergies: AllergyDeclaration | null;
}

export interface JudgeApplicationSubmission extends JudgeProfileData {
  allergies: AllergyInput | null;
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
  profile: JudgeAccountProfile;
  allergiesConsentVersion: string;
  application?: OwnJudgeApplication | null;
}

export interface MyJudgeApplication extends OwnJudgeApplication {
  competitionName: string;
  competitionSlug: string;
  allergies: AllergyDeclaration | null;
  allergiesEditable: boolean;
}

export interface JudgeApplicationReview extends JudgeAccountProfile {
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
    application: JudgeApplicationSubmission,
  ): Observable<{ id: string; status: JudgeApplicationStatus }> {
    return this.apiClient.post(
      `/competitions/by-slug/${encodeURIComponent(slug)}/judge-applications`,
      application,
    );
  }

  listMine(): Observable<MyJudgeApplication[]> {
    return this.apiClient.get<MyJudgeApplication[]>('/me/judge-applications');
  }

  withdraw(applicationId: string): Observable<void> {
    return this.apiClient.post<void>(`/me/judge-applications/${applicationId}/withdraw`, {});
  }

  // Replaces the whole declaration; null clears it (FR-255).
  setAllergies(applicationId: string, allergies: AllergyInput | null): Observable<void> {
    return this.apiClient.put<void>(`/me/judge-applications/${applicationId}/allergies`, {
      allergies,
    });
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
