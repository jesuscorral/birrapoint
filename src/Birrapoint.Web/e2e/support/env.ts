// Single place for the origins the suite talks to (FR-150). Defaults are the local Aspire stack;
// override with the same-named environment variables to point at another stack.
// scripts/e2e-stack.mjs keeps a copy of the defaults (plain Node, cannot import TypeScript) and a
// script test asserts both stay equal.

export const BASE_URL = process.env['BASE_URL'] ?? 'http://localhost:4200';
export const API_BASE_URL = process.env['API_BASE_URL'] ?? 'http://localhost:5121';
export const KEYCLOAK_ORIGIN = process.env['KEYCLOAK_ORIGIN'] ?? 'http://localhost:8081';
export const MAILPIT_ORIGIN = process.env['MAILPIT_ORIGIN'] ?? 'http://localhost:8025';
