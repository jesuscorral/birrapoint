import type { ApiError } from './api-error';

// The `missing` values of 409 publication-incomplete (contracts/rest-api.md, FR-183).
const MISSING_LABEL: Record<string, string> = {
  registrationStart: 'la fecha de inicio de inscripciones',
  registrationEnd: 'la fecha de fin de inscripciones',
  categories: 'al menos una categoría con algún estilo',
};

export function describeMissingForPublication(error: ApiError): string {
  const missing = error.extensions['missing'];
  return Array.isArray(missing)
    ? missing.map((item) => MISSING_LABEL[String(item)] ?? String(item)).join(', ')
    : '';
}
