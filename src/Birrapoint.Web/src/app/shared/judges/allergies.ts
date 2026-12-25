// Judge allergies and intolerances (FR-251 to FR-258). Health data: it lives only in memory, is
// never cached or logged, and only the judge and the competition's organizer receive it (FR-259).

// The 14 allergens of Regulation (EU) 1169/2011, Annex II, in its order.
export const ALLERGEN_LABEL = {
  Gluten: 'Cereales que contienen gluten',
  Crustaceans: 'Crustáceos',
  Eggs: 'Huevos',
  Fish: 'Pescado',
  Peanuts: 'Cacahuetes',
  Soybeans: 'Soja',
  Milk: 'Leche (incluida la lactosa)',
  Nuts: 'Frutos de cáscara',
  Celery: 'Apio',
  Mustard: 'Mostaza',
  Sesame: 'Granos de sésamo',
  Sulphites: 'Dióxido de azufre y sulfitos',
  Lupin: 'Altramuces',
  Molluscs: 'Moluscos',
} as const;

export type Allergen = keyof typeof ALLERGEN_LABEL;

export const ALLERGENS = Object.keys(ALLERGEN_LABEL) as Allergen[];

export const OTHER_ALLERGIES_MAX = 200;

export interface AllergyDeclaration {
  allergens: Allergen[];
  other: string | null;
}

export interface AllergyInput extends AllergyDeclaration {
  consent: { accepted: boolean; version: string };
}

export interface AllergyDraft {
  allergens: Allergen[];
  other: string;
  consent: boolean;
}

export type AllergyErrors = Partial<Record<'allergens' | 'other' | 'consent', string>>;

// The consent is never taken from a previous answer (FR-253).
export function emptyAllergyDraft(declared?: AllergyDeclaration | null): AllergyDraft {
  return {
    allergens: [...(declared?.allergens ?? [])],
    other: declared?.other ?? '',
    consent: false,
  };
}

export function isDeclared(draft: AllergyDraft): boolean {
  return draft.allergens.length > 0 || draft.other.trim() !== '';
}

export function toDeclaration(draft: AllergyDraft): AllergyDeclaration | null {
  return isDeclared(draft)
    ? { allergens: draft.allergens, other: draft.other.trim() || null }
    : null;
}

export function toAllergyInput(draft: AllergyDraft, version: string): AllergyInput | null {
  const declared = toDeclaration(draft);
  return declared && { ...declared, consent: { accepted: draft.consent, version } };
}

export function describeAllergies(declared: AllergyDeclaration): string {
  const items: string[] = declared.allergens.map((allergen) => ALLERGEN_LABEL[allergen]);
  if (declared.other) {
    items.push(`Otros: ${declared.other}`);
  }
  return items.join(', ');
}
