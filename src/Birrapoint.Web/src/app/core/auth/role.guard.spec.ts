import { TestBed } from '@angular/core/testing';
import { convertToParamMap, Router } from '@angular/router';
import type { ActivatedRouteSnapshot, RouterStateSnapshot } from '@angular/router';
import type { AuthGuardData } from 'keycloak-angular';

import { ActiveRoleService } from './active-role.service';
import {
  isBrewerAllowed,
  isJudgeAllowed,
  isRegistrationAllowed,
  isOrganizerAllowed,
  isRoleSelectAllowed,
  isSettingsAllowed,
} from './role.guard';

function authData(realmRoles: string[]): AuthGuardData {
  return {
    authenticated: true,
    grantedRoles: { realmRoles, resourceRoles: {} },
    keycloak: {} as AuthGuardData['keycloak'],
  };
}

describe('role guards', () => {
  let router: Router;

  beforeEach(() => {
    sessionStorage.clear();
    TestBed.configureTestingModule({});
    router = TestBed.inject(Router);
  });

  it('isOrganizerAllowed allows a caller with the ORGANIZER realm role', async () => {
    const result = await TestBed.runInInjectionContext(() =>
      isOrganizerAllowed(
        {} as ActivatedRouteSnapshot,
        {} as RouterStateSnapshot,
        authData(['ORGANIZER']),
      ),
    );

    expect(result).toBe(true);
  });

  it('isOrganizerAllowed redirects a JUDGE-only caller to their own landing', async () => {
    const result = await TestBed.runInInjectionContext(() =>
      isOrganizerAllowed(
        {} as ActivatedRouteSnapshot,
        {} as RouterStateSnapshot,
        authData(['JUDGE']),
      ),
    );

    expect(result).toEqual(router.parseUrl('/judge/tables'));
  });

  it('isOrganizerAllowed redirects a caller with neither role to root', async () => {
    const result = await TestBed.runInInjectionContext(() =>
      isOrganizerAllowed({} as ActivatedRouteSnapshot, {} as RouterStateSnapshot, authData([])),
    );

    expect(result).toEqual(router.parseUrl('/'));
  });

  it('isJudgeAllowed allows a caller with the JUDGE realm role', async () => {
    const result = await TestBed.runInInjectionContext(() =>
      isJudgeAllowed({} as ActivatedRouteSnapshot, {} as RouterStateSnapshot, authData(['JUDGE'])),
    );

    expect(result).toBe(true);
  });

  it('isJudgeAllowed redirects an ORGANIZER-only caller to their own landing', async () => {
    const result = await TestBed.runInInjectionContext(() =>
      isJudgeAllowed(
        {} as ActivatedRouteSnapshot,
        {} as RouterStateSnapshot,
        authData(['ORGANIZER']),
      ),
    );

    expect(result).toEqual(router.parseUrl('/organizer/dashboard'));
  });

  it('isJudgeAllowed redirects a caller with neither role to root', async () => {
    const result = await TestBed.runInInjectionContext(() =>
      isJudgeAllowed({} as ActivatedRouteSnapshot, {} as RouterStateSnapshot, authData([])),
    );

    expect(result).toEqual(router.parseUrl('/'));
  });

  describe('dual-role caller (ORGANIZER + JUDGE)', () => {
    it('isOrganizerAllowed sends them to /select-role when no active role was chosen yet', async () => {
      const result = await TestBed.runInInjectionContext(() =>
        isOrganizerAllowed(
          {} as ActivatedRouteSnapshot,
          {} as RouterStateSnapshot,
          authData(['ORGANIZER', 'JUDGE']),
        ),
      );

      expect(result).toEqual(router.parseUrl('/select-role'));
    });

    it('isOrganizerAllowed allows them once they chose ORGANIZER', async () => {
      TestBed.inject(ActiveRoleService).setActiveRole('ORGANIZER');

      const result = await TestBed.runInInjectionContext(() =>
        isOrganizerAllowed(
          {} as ActivatedRouteSnapshot,
          {} as RouterStateSnapshot,
          authData(['ORGANIZER', 'JUDGE']),
        ),
      );

      expect(result).toBe(true);
    });

    it('isOrganizerAllowed bounces them to /judge/tables when they chose JUDGE', async () => {
      TestBed.inject(ActiveRoleService).setActiveRole('JUDGE');

      const result = await TestBed.runInInjectionContext(() =>
        isOrganizerAllowed(
          {} as ActivatedRouteSnapshot,
          {} as RouterStateSnapshot,
          authData(['ORGANIZER', 'JUDGE']),
        ),
      );

      expect(result).toEqual(router.parseUrl('/judge/tables'));
    });

    it('isJudgeAllowed bounces them to /organizer/dashboard when they chose ORGANIZER', async () => {
      TestBed.inject(ActiveRoleService).setActiveRole('ORGANIZER');

      const result = await TestBed.runInInjectionContext(() =>
        isJudgeAllowed(
          {} as ActivatedRouteSnapshot,
          {} as RouterStateSnapshot,
          authData(['ORGANIZER', 'JUDGE']),
        ),
      );

      expect(result).toEqual(router.parseUrl('/organizer/dashboard'));
    });

    it('isJudgeAllowed allows them once they chose JUDGE', async () => {
      TestBed.inject(ActiveRoleService).setActiveRole('JUDGE');

      const result = await TestBed.runInInjectionContext(() =>
        isJudgeAllowed(
          {} as ActivatedRouteSnapshot,
          {} as RouterStateSnapshot,
          authData(['ORGANIZER', 'JUDGE']),
        ),
      );

      expect(result).toBe(true);
    });
  });

  describe('isRoleSelectAllowed (/select-role)', () => {
    it('allows a genuinely dual-role caller', async () => {
      const result = await TestBed.runInInjectionContext(() =>
        isRoleSelectAllowed(
          {} as ActivatedRouteSnapshot,
          {} as RouterStateSnapshot,
          authData(['ORGANIZER', 'JUDGE']),
        ),
      );

      expect(result).toBe(true);
    });

    it('bounces an ORGANIZER-only caller to their own landing (e.g. a stale bookmark)', async () => {
      const result = await TestBed.runInInjectionContext(() =>
        isRoleSelectAllowed(
          {} as ActivatedRouteSnapshot,
          {} as RouterStateSnapshot,
          authData(['ORGANIZER']),
        ),
      );

      expect(result).toEqual(router.parseUrl('/organizer/dashboard'));
    });

    it('bounces a JUDGE-only caller to their own landing', async () => {
      const result = await TestBed.runInInjectionContext(() =>
        isRoleSelectAllowed(
          {} as ActivatedRouteSnapshot,
          {} as RouterStateSnapshot,
          authData(['JUDGE']),
        ),
      );

      expect(result).toEqual(router.parseUrl('/judge/tables'));
    });

    it('bounces an anonymous/no-role caller to the public landing (e.g. browser Back after logout)', async () => {
      const result = await TestBed.runInInjectionContext(() =>
        isRoleSelectAllowed({} as ActivatedRouteSnapshot, {} as RouterStateSnapshot, authData([])),
      );

      expect(result).toEqual(router.parseUrl('/'));
    });
  });

  describe('isSettingsAllowed (/settings)', () => {
    it('allows an ORGANIZER-only caller', async () => {
      const result = await TestBed.runInInjectionContext(() =>
        isSettingsAllowed(
          {} as ActivatedRouteSnapshot,
          {} as RouterStateSnapshot,
          authData(['ORGANIZER']),
        ),
      );

      expect(result).toBe(true);
    });

    it('allows a JUDGE-only caller', async () => {
      const result = await TestBed.runInInjectionContext(() =>
        isSettingsAllowed(
          {} as ActivatedRouteSnapshot,
          {} as RouterStateSnapshot,
          authData(['JUDGE']),
        ),
      );

      expect(result).toBe(true);
    });

    it('allows a dual-role caller regardless of which role is active', async () => {
      const result = await TestBed.runInInjectionContext(() =>
        isSettingsAllowed(
          {} as ActivatedRouteSnapshot,
          {} as RouterStateSnapshot,
          authData(['ORGANIZER', 'JUDGE']),
        ),
      );

      expect(result).toBe(true);
    });

    it('bounces an anonymous/no-role caller to the public landing', async () => {
      const result = await TestBed.runInInjectionContext(() =>
        isSettingsAllowed({} as ActivatedRouteSnapshot, {} as RouterStateSnapshot, authData([])),
      );

      expect(result).toEqual(router.parseUrl('/'));
    });
  });
});

describe('brewer role (FR-203)', () => {
  const route = { paramMap: convertToParamMap({ slug: 'copa-dorada' }) } as ActivatedRouteSnapshot;
  const state = {} as RouterStateSnapshot;
  let router: Router;

  beforeEach(() => {
    sessionStorage.clear();
    TestBed.configureTestingModule({});
    router = TestBed.inject(Router);
  });

  const run = <T>(guard: () => T) => TestBed.runInInjectionContext(guard);

  it('lets a brewer in and sends anyone else to their own workspace', async () => {
    await expect(run(() => isBrewerAllowed(route, state, authData(['BREWER'])))).resolves.toBe(
      true,
    );
    await expect(run(() => isBrewerAllowed(route, state, authData(['JUDGE'])))).resolves.toEqual(
      router.parseUrl('/judge/tables'),
    );
  });

  it('keeps a brewer out of the organizer and judge workspaces', async () => {
    const own = router.parseUrl('/brewer/entries');
    await expect(
      run(() => isOrganizerAllowed(route, state, authData(['BREWER']))),
    ).resolves.toEqual(own);
    await expect(run(() => isJudgeAllowed(route, state, authData(['BREWER'])))).resolves.toEqual(
      own,
    );
  });

  it('opens the role choice and the settings to a brewer with another role', async () => {
    const data = authData(['JUDGE', 'BREWER']);
    await expect(run(() => isRoleSelectAllowed(route, state, data))).resolves.toBe(true);
    await expect(run(() => isSettingsAllowed(route, state, authData(['BREWER'])))).resolves.toBe(
      true,
    );
  });

  it('opens a registration page only with its role, else the competition page', async () => {
    const guard = isRegistrationAllowed('BREWER');

    await expect(run(() => guard(route, state, authData(['JUDGE', 'BREWER'])))).resolves.toBe(true);
    await expect(run(() => guard(route, state, authData(['JUDGE'])))).resolves.toEqual(
      router.parseUrl('/concursos/copa-dorada'),
    );
  });
});
