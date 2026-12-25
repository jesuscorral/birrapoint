import type { BeerCategory, BeerLimits } from './beer.model';

// Test data shared by the specs of the beer form and of the pages that use it.
export const CATEGORIES: BeerCategory[] = [
  {
    id: 'cat-pale',
    name: 'Pale Ales',
    styles: [
      { code: '18A', name: 'Blonde Ale' },
      { code: '18B', name: 'American Pale Ale' },
    ],
  },
  { id: 'cat-ipa', name: 'IPAs', styles: [{ code: '21A', name: 'American IPA' }] },
];

export const LIMITS: BeerLimits = {
  fullName: 200,
  acceMemberNumber: 50,
  phone: 30,
  beerName: 200,
  malts: 1000,
  hops: 1000,
  yeast: 1000,
  otherIngredients: 1000,
  entryInstructions: 1000,
  collaboratorEmail: 320,
  collaboratorsPerBeer: 5,
  abvMin: 0,
  abvMax: 99.99,
};
