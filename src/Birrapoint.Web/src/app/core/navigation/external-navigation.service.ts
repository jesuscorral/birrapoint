import { Injectable } from '@angular/core';

/** Leaves the application in the same tab. A service so that tests can see where it goes. */
@Injectable({ providedIn: 'root' })
export class ExternalNavigation {
  go(url: string): void {
    window.location.assign(url);
  }
}
