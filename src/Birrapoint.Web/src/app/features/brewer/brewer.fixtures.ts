import type { MyCompetition, MyEntry } from '../../core/api/brewer-entries-api.service';

// Test data shared by the specs of the brewer's pages.
export function entry(overrides: Partial<MyEntry> = {}): MyEntry {
  return {
    id: 'e1',
    beerName: 'La Primera',
    categoryName: 'Pale Ales',
    styleCode: '18A',
    styleName: 'Blonde Ale',
    status: 'Registered',
    lockedReason: null,
    version: 3,
    abvPercent: 5.4,
    brewDate: '2026-05-01',
    bottlingDate: null,
    malts: 'Pilsen',
    hops: null,
    yeast: null,
    otherIngredients: null,
    entryInstructions: null,
    collaboratorEmails: ['luis@example.test'],
    submittedAt: '2026-06-01T10:00:00Z',
    ...overrides,
  };
}

export function competition(overrides: Partial<MyCompetition> = {}): MyCompetition {
  return {
    competitionId: 'c1',
    competitionName: 'Copa Dorada',
    competitionSlug: 'copa-dorada',
    canAdd: true,
    entries: [entry()],
    ...overrides,
  };
}
