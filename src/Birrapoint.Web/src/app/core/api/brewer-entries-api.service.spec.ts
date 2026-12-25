import { TestBed } from '@angular/core/testing';
import { of } from 'rxjs';

import { ApiClient } from './api-client.service';
import { BrewerEntriesApiService } from './brewer-entries-api.service';
import type { RegisterEntriesRequest } from './brewer-entries-api.service';

describe('BrewerEntriesApiService', () => {
  it('reads the form and registers the beers of a competition by its slug', () => {
    const client = { get: jest.fn(() => of({})), postForResponse: jest.fn(() => of({})) };
    TestBed.configureTestingModule({ providers: [{ provide: ApiClient, useValue: client }] });
    const service = TestBed.inject(BrewerEntriesApiService);
    const request = { submissionId: 'x' } as RegisterEntriesRequest;

    service.getForm('copa dorada');
    service.register('copa dorada', request);

    expect(client.get).toHaveBeenCalledWith('/competitions/by-slug/copa%20dorada/entry-form');
    expect(client.postForResponse).toHaveBeenCalledWith(
      '/competitions/by-slug/copa%20dorada/entries',
      request,
    );
  });

  it.each([
    [201, false],
    [200, true],
  ])('tells from a %i whether the beers were already registered', (status, alreadyRegistered) => {
    const postForResponse = jest.fn(() => of({ status, body: { entries: [] } }));
    TestBed.configureTestingModule({
      providers: [{ provide: ApiClient, useValue: { postForResponse } }],
    });

    let answer: unknown;
    TestBed.inject(BrewerEntriesApiService)
      .register('copa', {} as RegisterEntriesRequest)
      .subscribe((value) => (answer = value));

    expect(answer).toEqual({ entries: [], alreadyRegistered });
  });
});
