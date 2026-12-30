import { readdirSync, readFileSync } from 'node:fs';
import { join, relative } from 'node:path';

// FR-372: colours come from the tokens of styles.css and every button has a style.

const APP = __dirname;

/** Files with fixed colours that are not tokens, and why. */
const FIXED_COLOURS_ALLOWED = new Map([
  ['features/auth/welcome/welcome.component.ts', 'the drawing of the welcome page'],
]);

const FIXED_COLOUR = /(?<!&)#[0-9a-f]{3,8}\b(?=[^\n]*;)|\b(?:rgba?|hsla?)\(/gi;

const components = readdirSync(APP, { recursive: true, encoding: 'utf8' })
  .filter((file) => file.endsWith('.ts') && !file.endsWith('.spec.ts'))
  .map((file) => ({
    path: relative(APP, join(APP, file)).replaceAll('\\', '/'),
    source: readFileSync(join(APP, file), 'utf8').replace(
      /\/\*[\s\S]*?\*\/|<!--[\s\S]*?-->|^\s*\/\/.*$/gm,
      '',
    ),
  }))
  .filter(({ source }) => /styles:|template:/.test(source));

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
    expect('color: var(--color-bp-text); &#9888;'.match(FIXED_COLOUR)).toBeNull();
    expect(unstyledButtons('template: `<button type="button" (click)="a()">`')).toHaveLength(1);
    expect(unstyledButtons('template: `<button class="x">`')).toEqual([]);
  });

  it('no component has a fixed colour', () => {
    const found = components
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
