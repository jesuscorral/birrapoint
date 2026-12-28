import { Injectable, inject } from '@angular/core';
import type { Observable } from 'rxjs';

import { ApiClient } from './api-client.service';

// contracts/rest-api.md §Payment account (FR-276 to FR-282).

export interface PaymentAccountStatus {
  connected: boolean;
  detailsSubmitted: boolean;
  chargesEnabled: boolean;
}

export interface RefreshedPaymentAccountStatus extends PaymentAccountStatus {
  // False when Stripe did not answer: this is the last known status.
  refreshed: boolean;
}

@Injectable({ providedIn: 'root' })
export class PaymentAccountApiService {
  private readonly api = inject(ApiClient);

  get(): Observable<PaymentAccountStatus> {
    return this.api.get<PaymentAccountStatus>('/me/organizer/stripe');
  }

  /** Answers with a single-use page of Stripe. */
  connect(): Observable<{ url: string }> {
    return this.api.post<{ url: string }>('/me/organizer/stripe/onboarding', null);
  }

  refresh(): Observable<RefreshedPaymentAccountStatus> {
    return this.api.post<RefreshedPaymentAccountStatus>('/me/organizer/stripe/refresh', null);
  }
}
