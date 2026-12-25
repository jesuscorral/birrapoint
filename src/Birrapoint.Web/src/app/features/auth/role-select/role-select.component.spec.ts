import { TestBed } from '@angular/core/testing';
import type { ComponentFixture } from '@angular/core/testing';
import { provideRouter, Router } from '@angular/router';

import Keycloak from 'keycloak-js';

import { ActiveRoleService } from '../../../core/auth/active-role.service';
import { RoleSelectComponent } from './role-select.component';

function buttonWithText(root: Element, text: string): HTMLButtonElement {
  const buttons = [...root.querySelectorAll('button')] as HTMLButtonElement[];
  const match = buttons.find((button) => button.textContent?.trim() === text);
  if (!match) {
    throw new Error(`No button with text "${text}" found`);
  }
  return match;
}

describe('RoleSelectComponent', () => {
  let navigateSpy: jest.SpyInstance;
  let activeRole: ActiveRoleService;

  function createComponent(roles = ['ORGANIZER', 'JUDGE']): ComponentFixture<RoleSelectComponent> {
    sessionStorage.clear();
    TestBed.configureTestingModule({
      providers: [
        provideRouter([]),
        { provide: Keycloak, useValue: { tokenParsed: { realm_access: { roles } } } },
      ],
    });
    const router = TestBed.inject(Router);
    navigateSpy = jest.spyOn(router, 'navigateByUrl').mockResolvedValue(true);
    activeRole = TestBed.inject(ActiveRoleService);
    const fixture = TestBed.createComponent(RoleSelectComponent);
    fixture.detectChanges();
    return fixture;
  }

  it.each([
    [
      ['ORGANIZER', 'JUDGE'],
      ['Organizador', 'Juez'],
    ],
    [
      ['BREWER', 'JUDGE'],
      ['Juez', 'Cervecero'],
    ],
    [
      ['ORGANIZER', 'JUDGE', 'BREWER'],
      ['Organizador', 'Juez', 'Cervecero'],
    ],
  ])('offers exactly the roles held by %p (FR-002)', (roles, labels) => {
    const element = createComponent(roles).nativeElement as HTMLElement;

    const offered = Array.from(element.querySelectorAll('button'), (b) => b.textContent?.trim());
    expect(offered).toEqual(labels);
  });

  it('choosing Cervecero goes to the brewer workspace', () => {
    const fixture = createComponent(['JUDGE', 'BREWER']);

    buttonWithText(fixture.nativeElement, 'Cervecero').click();

    expect(activeRole.getActiveRole()).toBe('BREWER');
    expect(navigateSpy).toHaveBeenCalledWith('/brewer/entries');
  });

  it('choosing Organizador stores ORGANIZER as the active role and navigates to /organizer/dashboard', () => {
    const fixture = createComponent();

    buttonWithText(fixture.nativeElement, 'Organizador').click();

    expect(activeRole.getActiveRole()).toBe('ORGANIZER');
    expect(navigateSpy).toHaveBeenCalledWith('/organizer/dashboard');
  });

  it('choosing Juez stores JUDGE as the active role and navigates to /judge/tables', () => {
    const fixture = createComponent();

    buttonWithText(fixture.nativeElement, 'Juez').click();

    expect(activeRole.getActiveRole()).toBe('JUDGE');
    expect(navigateSpy).toHaveBeenCalledWith('/judge/tables');
  });
});
