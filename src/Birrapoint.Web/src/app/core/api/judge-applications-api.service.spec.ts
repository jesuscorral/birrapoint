import { TestBed } from '@angular/core/testing';
import { of } from 'rxjs';

import { ApiClient } from './api-client.service';
import { JudgeApplicationsApiService } from './judge-applications-api.service';

describe('JudgeApplicationsApiService', () => {
  const client = { get: jest.fn(), post: jest.fn(), put: jest.fn() };

  beforeEach(() => {
    client.get.mockReset().mockReturnValue(of(null));
    client.post.mockReset().mockReturnValue(of(null));
    TestBed.configureTestingModule({ providers: [{ provide: ApiClient, useValue: client }] });
  });

  it('calls the judge endpoints of the contract (FR-215, FR-218, FR-219)', () => {
    const api = TestBed.inject(JudgeApplicationsApiService);
    const profile = {
      bjcpRank: 'Certificado',
      bjcpId: null,
      preferredCategory: null,
      preferences: null,
      allergies: null,
    };

    api.getForm('copa dorada');
    api.submit('copa', profile);
    api.listMine();
    api.withdraw('a1');

    expect(client.get).toHaveBeenCalledWith(
      '/competitions/by-slug/copa%20dorada/judge-application',
    );
    expect(client.post).toHaveBeenCalledWith(
      '/competitions/by-slug/copa/judge-applications',
      profile,
    );
    expect(client.get).toHaveBeenCalledWith('/me/judge-applications');
    expect(client.post).toHaveBeenCalledWith('/me/judge-applications/a1/withdraw', {});
  });

  it('calls the organizer endpoints of the contract (FR-220)', () => {
    const api = TestBed.inject(JudgeApplicationsApiService);

    api.list('c1');
    api.decide('c1', 'a1', 'Rejected');

    expect(client.get).toHaveBeenCalledWith('/competitions/c1/judge-applications');
    expect(client.post).toHaveBeenCalledWith('/competitions/c1/judge-applications/a1/decision', {
      decision: 'Rejected',
    });
  });

  it('replaces the declaration of an application (FR-255)', () => {
    client.put.mockReturnValue(of(undefined));

    TestBed.inject(JudgeApplicationsApiService).setAllergies('a1', null);

    expect(client.put).toHaveBeenCalledWith('/me/judge-applications/a1/allergies', {
      allergies: null,
    });
  });
});
