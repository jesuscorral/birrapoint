import { TestBed } from '@angular/core/testing';

import { BeerFormComponent } from './beer-form.component';
import { emptyBeer } from './beer.model';
import type { BeerDraft } from './beer.model';
import { CATEGORIES, LIMITS } from './beer.fixtures';

describe('BeerFormComponent', () => {
  function create(beer: Partial<BeerDraft> = {}, errors: Record<string, string> = {}) {
    const fixture = TestBed.createComponent(BeerFormComponent);
    fixture.componentRef.setInput('beer', { ...emptyBeer(), ...beer });
    fixture.componentRef.setInput('categories', CATEGORIES);
    fixture.componentRef.setInput('limits', LIMITS);
    fixture.componentRef.setInput('errors', errors);
    fixture.componentRef.setInput('idPrefix', 'beer-1');
    fixture.componentInstance.beer.subscribe((value) => {
      fixture.componentRef.setInput('beer', value);
    });
    fixture.detectChanges();
    return fixture;
  }

  const select = (root: HTMLElement, id: string) =>
    root.querySelector<HTMLSelectElement>(`#beer-1-${id}`)!;
  const optionValues = (element: HTMLSelectElement) =>
    [...element.options].map((option) => option.value).filter((value) => value !== '');

  function choose(element: HTMLSelectElement, value: string) {
    element.value = value;
    element.dispatchEvent(new Event('change'));
  }

  it('offers only the styles of the chosen category (FR-237)', () => {
    const fixture = create();
    const root = fixture.nativeElement as HTMLElement;
    expect(optionValues(select(root, 'styleCode'))).toEqual([]);

    choose(select(root, 'categoryId'), 'cat-pale');
    fixture.detectChanges();

    expect(optionValues(select(root, 'styleCode'))).toEqual(['18A', '18B']);
  });

  it('clears a style that does not belong to the new category', () => {
    const fixture = create({ categoryId: 'cat-pale', styleCode: '18B' });
    const root = fixture.nativeElement as HTMLElement;
    expect(select(root, 'styleCode').value).toBe('18B');

    choose(select(root, 'categoryId'), 'cat-ipa');
    fixture.detectChanges();

    expect(fixture.componentInstance.beer().styleCode).toBe('');
    expect(select(root, 'styleCode').value).toBe('');
  });

  it('takes the maximum lengths from the limits', () => {
    const root = create().nativeElement as HTMLElement;

    expect(root.querySelector('#beer-1-beerName')?.getAttribute('maxlength')).toBe('200');
    expect(root.querySelector('#beer-1-malts')?.getAttribute('maxlength')).toBe('1000');
  });

  it('warns that judges read the entry instructions, also next to an error', () => {
    const root = create({}, { entryInstructions: 'Revisa las instrucciones.' })
      .nativeElement as HTMLElement;

    const field = root.querySelector('#beer-1-entryInstructions')!;
    const described = field.getAttribute('aria-describedby')!.split(' ');
    const texts = described.map((id) => root.querySelector(`#${id}`)?.textContent ?? '');

    expect(texts.join(' ')).toContain('Los jueces leerán este texto');
    expect(texts.join(' ')).toContain('Revisa las instrucciones.');
  });

  it('links each error to its field and opens the optional part that has one', () => {
    const root = create(
      {},
      { styleCode: 'Elige un estilo.', collaboratorEmails: 'Revisa los correos.' },
    ).nativeElement as HTMLElement;

    const style = select(root, 'styleCode');
    expect(style.getAttribute('aria-invalid')).toBe('true');
    const described = style.getAttribute('aria-describedby')!;
    expect(root.querySelector(`#${described}`)?.textContent).toContain('Elige un estilo.');

    const emails = root.querySelector('#beer-1-collaboratorEmails')!;
    const emailsError = emails.getAttribute('aria-describedby')!;
    expect(root.querySelector(`#${emailsError}`)?.textContent).toContain('Revisa los correos.');
    expect(root.querySelector('details')?.open).toBe(true);
  });
});
