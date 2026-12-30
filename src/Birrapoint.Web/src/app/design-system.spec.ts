import { readdirSync, readFileSync } from 'node:fs';
import { join, relative } from 'node:path';

// FR-372: colours come from the tokens of styles.css and every button has a style.

const APP = __dirname;

/** Files with fixed colours that are not tokens, and why. */
const FIXED_COLOURS_ALLOWED = new Map([
  ['features/auth/welcome/welcome.component.ts', 'the drawing of the welcome page'],
  ['features/auth/keycloak-handoff/keycloak-handoff.component.ts', 'the drawing of the logo'],
  ['shared/components/bp-topbar/bp-topbar.component.ts', 'the drawing of the logo'],
  ['features/table-management/category-color.ts', 'the palette of the categories'],
]);

const FIXED_COLOUR = new RegExp(
  [
    /(?<!&)#(?:[0-9a-f]{8}|[0-9a-f]{6}|[0-9a-f]{3,4})\b/,
    /\b(?:rgba?|hsla?)\(/,
    // Named colours, only as the value of a property that takes one.
    /\b(?:color|background|border|fill|stroke|outline|shadow)[\w-]*\s*[:=][^;:=]*?\b(?:white|black|gr[ae]y|silver|red|green|blue|orange|yellow|brown|gold)\b(?!-)/,
  ]
    .map(({ source }) => source)
    .join('|'),
  'gi',
);

const files = readdirSync(APP, { recursive: true, encoding: 'utf8' })
  .filter((file) => file.endsWith('.ts') && !file.endsWith('.spec.ts'))
  .map((file) => ({
    path: relative(APP, join(APP, file)).replaceAll('\\', '/'),
    source: readFileSync(join(APP, file), 'utf8').replace(
      /\/\*[\s\S]*?\*\/|<!--[\s\S]*?-->|^\s*\/\/.*$/gm,
      '',
    ),
  }));

const components = files.filter(({ source }) => /styles:|template:/.test(source));

/** The buttons of a template that have neither a class nor a rule of the component's styles. */
function unstyledButtons(source: string): string[] {
  const styles = source.slice(source.lastIndexOf('styles:'));
  if (source.includes('styles:') && /(^|[\s,>])button\s*[,{]/m.test(styles)) {
    return [];
  }
  return (source.match(/<button\b[^>]*>/g) ?? []).filter((tag) => !/\bclass\b/.test(tag));
}

describe('Design system', () => {
  it('reads the components', () => {
    expect(components.length).toBeGreaterThan(40);
  });

  it('recognises what it looks for', () => {
    expect('color: #fff;'.match(FIXED_COLOUR)).toHaveLength(1);
    expect('background: rgb(0 0 0 / 50%);'.match(FIXED_COLOUR)).toHaveLength(1);
    expect('linear-gradient(\n  #fff,\n  #000000\n)'.match(FIXED_COLOUR)).toHaveLength(2);
    expect('class="bg-[#ff0000]"'.match(FIXED_COLOUR)).toHaveLength(1);
    expect('color: white;'.match(FIXED_COLOUR)).toHaveLength(1);
    expect('border: 1px solid black;'.match(FIXED_COLOUR)).toHaveLength(1);
    expect('color: var(--color-bp-text); &#9888;'.match(FIXED_COLOUR)).toBeNull();
    expect('background: none; white-space: nowrap;'.match(FIXED_COLOUR)).toBeNull();
    expect(unstyledButtons('template: `<button type="button" (click)="a()">`')).toHaveLength(1);
    expect(unstyledButtons('template: `<button class="x">`')).toEqual([]);
  });

  it('no file has a fixed colour', () => {
    const found = files
      .filter(({ path }) => !FIXED_COLOURS_ALLOWED.has(path))
      .flatMap(({ path, source }) =>
        (source.match(FIXED_COLOUR) ?? []).map((colour) => `${path}: ${colour}`),
      );
    expect(found).toEqual([]);
  });

  it('no component has a button without style', () => {
    const found = components.flatMap(({ path, source }) =>
      unstyledButtons(source).map((tag) => `${path}: ${tag.replace(/\s+/g, ' ')}`),
    );
    expect(found).toEqual([]);
  });
});
