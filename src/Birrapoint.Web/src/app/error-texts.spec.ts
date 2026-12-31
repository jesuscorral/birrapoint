import { readdirSync, readFileSync } from 'node:fs';
import { join, relative } from 'node:path';

import { BIRRAPOINT_ERROR_URNS } from './core/api/problem-details.model';

// FR-381: every type of the catalog has a message, and no screen shows the text of the API.

const APP = __dirname;
const CATALOG = join(APP, '../../../../specs/001-birrapoint-mvp/contracts/rest-api.md');

/** Only Stripe gets it, never a person. */
const NEVER_SEEN = ['invalid-webhook-signature'];

/** Files that read the text of an API error, and why. */
const ALLOWED = new Map([
  ['core/api/api-error.ts', 'reads the answer of the API'],
  ['core/offline/sync.service.ts', 'stores it with the pending evaluation and does not show it'],
]);

const API_TEXT = new RegExp(
  [
    // error.detail, apiError?.title, this.apiError()?.detail
    /\b\w*(?:error|failure|refusal)(?:\(\))?\)?\s*\??\.\s*(?:detail|title|message)\b/,
    // error as ApiError).title
    /\bas ApiError\)\s*\??\.\s*(?:detail|title|message)\b/,
    // error.errors?.[field]?.[0] and Object.values(error.errors)
    /\.errors\s*(?:\?\.)?\[[^\]]+\]\s*(?:\?\.)?\[/,
    /Object\.(?:values|entries)\(\s*\w+\??\.errors\b/,
  ]
    .map(({ source }) => source)
    .join('|'),
  'gi',
);

const files = readdirSync(APP, { recursive: true, encoding: 'utf8' })
  .filter((file) => file.endsWith('.ts') && !file.endsWith('.spec.ts'))
  .map((file) => ({
    path: relative(APP, join(APP, file)).replaceAll('\\', '/'),
    source: readFileSync(join(APP, file), 'utf8').replace(/\/\*[\s\S]*?\*\/|^\s*\/\/.*$/gm, ''),
  }));

describe('Texts of errors', () => {
  it('the application knows every type of the catalog that a person can see', () => {
    const section = readFileSync(CATALOG, 'utf8').split('## Error catalog')[1] ?? '';
    const types = [...section.matchAll(/^\| `([a-z-]+)` \| \d{3} \|/gm)].map(([, type]) => type);

    expect(types.length).toBeGreaterThan(25);
    expect(BIRRAPOINT_ERROR_URNS.map((urn) => urn.replace('urn:birrapoint:', '')).sort()).toEqual(
      types.filter((type) => !NEVER_SEEN.includes(type!)).sort(),
    );
  });

  it('the page declares Spanish (FR-380)', () => {
    expect(readFileSync(join(APP, '../index.html'), 'utf8')).toContain('<html lang="es">');
  });

  it('recognises what it looks for', () => {
    expect('return error.detail ?? apiError()?.title;'.match(API_TEXT)).toHaveLength(2);
    expect('(error as ApiError).title'.match(API_TEXT)).toHaveLength(1);
    expect('this.apiError()?.errors?.[field]?.[0]'.match(API_TEXT)).toHaveLength(1);
    expect('Object.values(error.errors)[0]'.match(API_TEXT)).toHaveLength(1);
    expect("form.errors?.['endBeforeStart']".match(API_TEXT)).toBeNull();
    expect('Object.keys(error.errors ?? {})'.match(API_TEXT)).toBeNull();
    expect('this.title.setTitle(name)'.match(API_TEXT)).toBeNull();
  });

  it('no screen shows the title, the detail or the field messages of the API', () => {
    const found = files
      .filter(({ path }) => !ALLOWED.has(path))
      .flatMap(({ path, source }) =>
        (source.match(API_TEXT) ?? []).map((text) => `${path}: ${text}`),
      );
    expect(found).toEqual([]);
  });
});
