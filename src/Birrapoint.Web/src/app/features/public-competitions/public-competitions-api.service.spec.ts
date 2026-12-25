import { TestBed } from '@angular/core/testing';
import { of } from 'rxjs';

import { ApiClient } from '../../core/api/api-client.service';
import { PublicCompetitionsApiService } from './public-competitions-api.service';

describe('PublicCompetitionsApiService', () => {
  it('reads the listing and one competition by slug from the public routes', () => {
    const get = jest.fn().mockReturnValue(of([]));
    TestBed.configureTestingModule({ providers: [{ provide: ApiClient, useValue: { get } }] });
    const service = TestBed.inject(PublicCompetitionsApiService);

    service.list();
    service.getBySlug('copa de otoño');

    expect(get).toHaveBeenNthCalledWith(1, '/public/competitions');
    expect(get).toHaveBeenNthCalledWith(2, '/public/competitions/copa%20de%20oto%C3%B1o');
  });
});
