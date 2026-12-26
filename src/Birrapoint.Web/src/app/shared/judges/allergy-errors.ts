import { OTHER_ALLERGIES_MAX } from './allergies';
import type { AllergyErrors } from './allergies';
import { CONSENT_OUTDATED_MESSAGE, CONSENT_REQUIRED_MESSAGE } from './allergy-consent-text';

// Turns the API's validation keys (allergies.*) into what to show next to each control.
export function allergyErrorsFrom(keys: readonly string[]): AllergyErrors {
  const lower = new Set(keys.map((key) => key.toLowerCase()));
  const errors: AllergyErrors = {};
  if (lower.has('allergies.allergens')) {
    errors.allergens = 'Revisa los alérgenos marcados.';
  }
  if (lower.has('allergies.other')) {
    errors.other = `Máximo ${OTHER_ALLERGIES_MAX} caracteres.`;
  }
  if (lower.has('allergies.consent.version')) {
    errors.consent = CONSENT_OUTDATED_MESSAGE;
  } else if (lower.has('allergies.consent.accepted')) {
    errors.consent = CONSENT_REQUIRED_MESSAGE;
  }
  return errors;
}

// Where to move the focus to for the first of those errors.
export function allergyErrorTarget(errors: AllergyErrors, idPrefix: string): string | null {
  if (errors.allergens) {
    return `#${idPrefix}-Gluten`;
  }
  if (errors.other) {
    return `#${idPrefix}-other`;
  }
  return errors.consent ? `#${idPrefix}-consent` : null;
}
