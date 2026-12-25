import { TestBed } from '@angular/core/testing';
import Keycloak from 'keycloak-js';
import { of, throwError } from 'rxjs';

import { ApiClient } from '../api/api-client.service';
import { ActiveRoleService } from './active-role.service';
import { parseSignUpPath, returnUrlFor, SignUpPathService } from './signup-path.service';

const BREWER = { intent: 'brewer', competition: 'copa-dorada' } as const;

describe('parseSignUpPath', () => {
  it('accepts the three paths', () => {
    expect(parseSignUpPath('organizer', null)).toEqual({ intent: 'organizer', competition: null });
    expect(parseSignUpPath('judge', 'copa-1')).toEqual({ intent: 'judge', competition: 'copa-1' });
    expect(parseSignUpPath('brewer', 'copa-dorada')).toEqual(BREWER);
  });

  it.each([
    [null, null],
    ['admin', 'copa-dorada'],
    ['judge', null],
    ['brewer', ''],
    ['judge', '../organizer'],
  ])('refuses intent %s with competition %s', (intent, competition) => {
    expect(parseSignUpPath(intent, competition)).toBeNull();
  });
});

describe('SignUpPathService', () => {
  const origin = window.location.origin;
  let calls: string[];
  let post: jest.Mock;
  let keycloak: {
    login: jest.Mock;
    register: jest.Mock;
    updateToken: jest.Mock;
    tokenParsed?: { realm_access?: { roles: string[] } };
  };

  beforeEach(() => {
    sessionStorage.clear();
    calls = [];
    post = jest.fn(() => {
      calls.push('grant');
      return of(undefined);
    });
    keycloak = {
      login: jest.fn(),
      register: jest.fn(),
      updateToken: jest.fn(async () => {
        calls.push('refresh');
        keycloak.tokenParsed = { realm_access: { roles: ['BREWER', 'ORGANIZER', 'JUDGE'] } };
        return true;
      }),
    };
    TestBed.configureTestingModule({
      providers: [
        { provide: Keycloak, useValue: keycloak },
        { provide: ApiClient, useValue: { post } },
      ],
    });
  });

  afterEach(() => jest.restoreAllMocks());

  const service = () => TestBed.inject(SignUpPathService);

  it('registers on the organizer path and signs in on the others (FR-198)', () => {
    service().start({ intent: 'organizer', competition: null });
    expect(keycloak.register).toHaveBeenCalledWith({
      redirectUri: `${origin}/auth/return?intent=organizer`,
    });

    service().start(BREWER);
    expect(keycloak.login).toHaveBeenCalledWith({
      redirectUri: `${origin}/auth/return?intent=brewer&competition=copa-dorada`,
    });
    expect(returnUrlFor(BREWER)).toBe('/auth/return?intent=brewer&competition=copa-dorada');
  });

  it('knows which path this tab started, and only that one (FR-199)', () => {
    service().start(BREWER);

    expect(service().isStarted(BREWER)).toBe(true);
    expect(service().isStarted({ intent: 'judge', competition: 'copa-dorada' })).toBe(false);
    expect(service().isStarted({ intent: 'brewer', competition: 'otra' })).toBe(false);
  });

  it('does not record a path when only signing in', () => {
    service().signIn(BREWER);

    expect(keycloak.login).toHaveBeenCalled();
    expect(service().isStarted(BREWER)).toBe(false);
  });

  it('still redirects, and asks for confirmation later, without storage', () => {
    jest.spyOn(Storage.prototype, 'setItem').mockImplementation(() => {
      throw new Error('storage disabled');
    });
    jest.spyOn(Storage.prototype, 'getItem').mockImplementation(() => {
      throw new Error('storage disabled');
    });

    service().start(BREWER);

    expect(keycloak.login).toHaveBeenCalled();
    expect(service().isStarted(BREWER)).toBe(false);
  });

  it.each([
    [{ intent: 'organizer', competition: null }, 'ORGANIZER', '/organizer/dashboard'],
    [{ intent: 'judge', competition: 'copa-1' }, 'JUDGE', '/concursos/copa-1/juez'],
    [BREWER, 'BREWER', '/concursos/copa-dorada/cervezas'],
  ] as const)(
    'grants, refreshes the token and resolves the destination of %o (FR-200, FR-202)',
    async (path, role, destination) => {
      service().start(path);

      await expect(service().grant(path)).resolves.toBe(destination);

      expect(post).toHaveBeenCalledWith('/me/roles', { role });
      expect(keycloak.updateToken).toHaveBeenCalledWith(-1);
      expect(calls).toEqual(['grant', 'refresh']);
      expect(TestBed.inject(ActiveRoleService).getActiveRole()).toBe(role);
      expect(service().isStarted(path)).toBe(false);
    },
  );

  it.each([
    ['the grant fails', () => post.mockReturnValue(throwError(() => new Error('500')))],
    ['the refresh fails', () => keycloak.updateToken.mockRejectedValue(new Error('refresh'))],
    ['the token lacks the role', () => keycloak.updateToken.mockResolvedValue(true)],
  ])('rejects and keeps the path when %s (FR-201)', async (_case, arrange) => {
    arrange();
    service().start(BREWER);

    await expect(service().grant(BREWER)).rejects.toThrow();

    expect(service().isStarted(BREWER)).toBe(true);
    expect(TestBed.inject(ActiveRoleService).getActiveRole()).toBeNull();
  });
});
