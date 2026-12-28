// Prices travel in euro cents (FR-289). The limits mirror the server's.
const MIN_CENTS = 50;
const MAX_CENTS = 50_000;

const EUROS = new Intl.NumberFormat('es-ES', { style: 'currency', currency: 'EUR' });

export function formatCents(cents: number): string {
  return EUROS.format(cents / 100);
}

/** The text of a form field, with a comma for the cents. */
export function toPriceText(cents: number | null): string {
  return cents === null ? '' : (cents / 100).toFixed(2).replace('.', ',');
}

/** What was typed as cents; null when it is free. */
export function parsePrice(text: string): number | null | 'invalid' {
  const typed = text.trim();
  if (!typed) {
    return null;
  }
  const [, euros, decimals = ''] = /^(\d{1,4})(?:[.,](\d{1,2}))?$/.exec(typed) ?? [];
  if (euros === undefined) {
    return 'invalid';
  }
  const cents = Number(euros) * 100 + Number(decimals.padEnd(2, '0'));
  if (cents === 0) {
    return null;
  }
  return cents >= MIN_CENTS && cents <= MAX_CENTS ? cents : 'invalid';
}
