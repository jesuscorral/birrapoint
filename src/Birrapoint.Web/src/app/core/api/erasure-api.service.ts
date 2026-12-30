import { Injectable, inject } from '@angular/core';
import type { Observable } from 'rxjs';

import { ApiClient } from './api-client.service';

// contracts/rest-api.md §Accounts (FR-346 to FR-356).

export interface BlockingCompetition {
  id: string;
  name: string;
  reason: 'InEvaluation' | 'SendingResults';
}

export interface ErasureWithdrawal {
  id: string;
  name: string;
  judge: boolean;
  beers: number;
}

export interface ErasurePreview {
  // The account is also an organizer's: only its judge and brewer roles go.
  keepsAccount: boolean;
  blockedBy: BlockingCompetition[];
  withdrawals: ErasureWithdrawal[];
  paidBeers: number;
}

@Injectable({ providedIn: 'root' })
export class ErasureApiService {
  private readonly api = inject(ApiClient);

  preview(): Observable<ErasurePreview> {
    return this.api.get<ErasurePreview>('/me/erasure');
  }

  erase(confirmation: string): Observable<void> {
    return this.api.post<void>('/me/erasure', { confirmation });
  }
}
