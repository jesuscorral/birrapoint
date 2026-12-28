import { formatCents, parsePrice } from './price';

// Intl puts a no-break space before the currency sign.
const plain = (text: string) => text.replace(/\s/g, ' ');

describe('price', () => {
  it('writes cents as euros', () => {
    expect(plain(formatCents(850))).toBe('8,50 €');
    expect(plain(formatCents(1700))).toBe('17,00 €');
  });

  it.each([
    ['', null],
    ['0', null],
    ['0,00', null],
    ['8,5', 850],
    ['8.50', 850],
    [' 0,50 ', 50],
    ['500', 50_000],
    // 100 times 1.15 is 114.99999999999999.
    ['1,15', 115],
  ])('reads %p as %p cents (FR-289)', (text, cents) => {
    expect(parsePrice(text)).toBe(cents);
  });

  it.each(['0,49', '500,01', '8,505', 'ocho', '-3', '1.000,00'])('refuses %p', (text) => {
    expect(parsePrice(text)).toBe('invalid');
  });
});
