import { Injectable, inject } from '@angular/core';
import type { Observable } from 'rxjs';

import { ApiClient } from './api-client.service';

// contracts/rest-api.md §Brewer payments (FR-302 to FR-306).

// RefundDue: charged, but its beers were not registered and the organizer returns the money (FR-318).
export type EntryPaymentStatus = 'Pending' | 'Paid' | 'Expired' | 'Cancelled' | 'RefundDue';

export interface EntryPayment {
  id: string;
  competitionName: string;
  competitionSlug: string;
  status: EntryPaymentStatus;
  beers: { id: string; beerName: string | null }[];
  pricePerBeerCents: number;
  totalCents: number;
  currency: 'EUR';
  payUntil: string;
  canContinue: boolean;
}

@Injectable({ providedIn: 'root' })
export class EntryPaymentsApiService {
  private readonly api = inject(ApiClient);

  get(id: string): Observable<EntryPayment> {
    return this.api.get<EntryPayment>(this.path(id));
  }

  /** The page of Stripe already open for this payment. */
  openCheckout(id: string): Observable<{ checkoutUrl: string }> {
    return this.api.post<{ checkoutUrl: string }>(`${this.path(id)}/checkout`, null);
  }

  /** Withdraws every beer of the payment. */
  cancel(id: string): Observable<void> {
    return this.api.post<void>(`${this.path(id)}/cancel`, null);
  }

  private path(id: string): string {
    return `/me/payments/${encodeURIComponent(id)}`;
  }
}
