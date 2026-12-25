import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import Keycloak from 'keycloak-js';

import { BrewerEntriesComponent } from './brewer-entries.component';

describe('BrewerEntriesComponent', () => {
  it('shows an empty state that links to the published competitions', () => {
    TestBed.configureTestingModule({
      providers: [
        provideRouter([]),
        { provide: Keycloak, useValue: { tokenParsed: { realm_access: { roles: ['BREWER'] } } } },
      ],
    });
    const fixture = TestBed.createComponent(BrewerEntriesComponent);
    fixture.detectChanges();
    const element = fixture.nativeElement as HTMLElement;

    expect(element.querySelector('h1')?.textContent?.trim()).toBe('Mis cervezas');
    expect(element.querySelector('main a[href="/concursos"]')).not.toBeNull();
  });
});
