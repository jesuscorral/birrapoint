import { Injectable } from '@angular/core';

// Carries "this beer was just saved" from the edit page to the list, once.
@Injectable({ providedIn: 'root' })
export class SavedEntryNotice {
  private entryId: string | null = null;

  saved(entryId: string): void {
    this.entryId = entryId;
  }

  take(): string | null {
    const id = this.entryId;
    this.entryId = null;
    return id;
  }
}
