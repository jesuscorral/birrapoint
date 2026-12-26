// The data of one beer as the form holds it, and its checks before sending (FR-237, FR-238).

export interface BeerCategory {
  id: string;
  name: string;
  styles: { code: string; name: string }[];
}

// Maximum lengths and alcohol range; they come from the server, never from constants here.
export interface BeerLimits {
  fullName: number;
  acceMemberNumber: number;
  phone: number;
  beerName: number;
  malts: number;
  hops: number;
  yeast: number;
  otherIngredients: number;
  entryInstructions: number;
  collaboratorEmail: number;
  collaboratorsPerBeer: number;
  abvMin: number;
  abvMax: number;
}

export interface BeerDraft {
  beerName: string;
  categoryId: string;
  styleCode: string;
  abvPercent: string;
  brewDate: string;
  bottlingDate: string;
  malts: string;
  hops: string;
  yeast: string;
  otherIngredients: string;
  entryInstructions: string;
  collaboratorEmails: string;
}

export type BeerField = keyof BeerDraft;
export type BeerErrors = Partial<Record<BeerField, string>>;

export interface BeerPayload {
  beerName: string;
  categoryId: string;
  styleCode: string;
  abvPercent: number;
  brewDate?: string;
  bottlingDate?: string;
  malts?: string;
  hops?: string;
  yeast?: string;
  otherIngredients?: string;
  entryInstructions?: string;
  collaboratorEmails?: string[];
}

export const BEER_FIELD_LABELS: Record<BeerField, string> = {
  beerName: 'Nombre de la cerveza',
  categoryId: 'Categoría',
  styleCode: 'Estilo',
  abvPercent: 'Alcohol (% vol.)',
  brewDate: 'Fecha de elaboración',
  bottlingDate: 'Fecha de embotellado',
  malts: 'Maltas',
  hops: 'Lúpulos',
  yeast: 'Levadura',
  otherIngredients: 'Otros ingredientes',
  entryInstructions: 'Instrucciones de entrada',
  collaboratorEmails: 'Correos de colaboradores',
};

// The API's messages are not written for the person filling in the form, so each field has its own.
export const BEER_SERVER_MESSAGES: Record<BeerField, string> = {
  beerName: 'Revisa el nombre de la cerveza.',
  categoryId: 'Elige una categoría del concurso.',
  styleCode: 'Elige un estilo de la categoría.',
  abvPercent: 'Revisa el alcohol.',
  brewDate: 'Revisa la fecha de elaboración.',
  bottlingDate: 'Revisa la fecha de embotellado.',
  malts: 'Revisa las maltas.',
  hops: 'Revisa los lúpulos.',
  yeast: 'Revisa la levadura.',
  otherIngredients: 'Revisa los otros ingredientes.',
  entryInstructions: 'Revisa las instrucciones de entrada.',
  collaboratorEmails: 'Revisa las direcciones de correo de los colaboradores.',
};

export const BEER_FIELDS = Object.keys(BEER_FIELD_LABELS) as BeerField[];

export function emptyBeer(): BeerDraft {
  return Object.fromEntries(BEER_FIELDS.map((field) => [field, ''])) as unknown as BeerDraft;
}

function splitEmails(value: string): string[] {
  return value.split(/[\s,;]+/).filter((email) => email !== '');
}

const decimal = (value: number): string => String(value).replace('.', ',');

export function validateBeer(
  beer: BeerDraft,
  categories: BeerCategory[],
  limits: BeerLimits,
  ownEmail = '',
): BeerErrors {
  const errors: BeerErrors = {};
  if (!beer.beerName.trim()) {
    errors.beerName = 'Escribe el nombre de la cerveza.';
  }
  const category = categories.find((item) => item.id === beer.categoryId);
  if (!category) {
    errors.categoryId = 'Elige una categoría.';
  }
  if (!category?.styles.some((style) => style.code === beer.styleCode)) {
    errors.styleCode = 'Elige un estilo de la categoría.';
  }
  const abv = beer.abvPercent.trim().replace(',', '.');
  const value = Number(abv);
  if (!/^\d+(\.\d{1,2})?$/.test(abv) || value < limits.abvMin || value > limits.abvMax) {
    errors.abvPercent = `Indica el alcohol con un número entre ${decimal(limits.abvMin)} y ${decimal(limits.abvMax)}, con dos decimales como máximo.`;
  }
  // The same day in the browser's time zone, as "YYYY-MM-DD".
  if (beer.brewDate > new Date().toLocaleDateString('sv-SE')) {
    errors.brewDate = 'La fecha de elaboración no puede ser posterior a hoy.';
  }
  if (beer.brewDate && beer.bottlingDate && beer.bottlingDate < beer.brewDate) {
    errors.bottlingDate = 'La fecha de embotellado no puede ser anterior a la de elaboración.';
  }
  const emails = splitEmails(beer.collaboratorEmails);
  // The server ignores repeated addresses and the brewer's own one.
  const others = new Set(emails.map((email) => email.toLowerCase()));
  others.delete(ownEmail.toLowerCase());
  if (
    emails.some(
      (email) =>
        email.length > limits.collaboratorEmail || !/^[^@\s]+@[^@\s]+\.[^@\s]+$/.test(email),
    )
  ) {
    errors.collaboratorEmails = 'Revisa las direcciones de correo de los colaboradores.';
  } else if (others.size > limits.collaboratorsPerBeer) {
    errors.collaboratorEmails = `Indica como máximo ${limits.collaboratorsPerBeer} colaboradores por cerveza.`;
  }
  return errors;
}

// Optional fields left blank are not sent.
export function toBeerPayload(beer: BeerDraft): BeerPayload {
  const optional = (value: string) => value.trim() || undefined;
  const emails = splitEmails(beer.collaboratorEmails);
  return JSON.parse(
    JSON.stringify({
      beerName: beer.beerName.trim(),
      categoryId: beer.categoryId,
      styleCode: beer.styleCode,
      abvPercent: Number(beer.abvPercent.trim().replace(',', '.')),
      brewDate: optional(beer.brewDate),
      bottlingDate: optional(beer.bottlingDate),
      malts: optional(beer.malts),
      hops: optional(beer.hops),
      yeast: optional(beer.yeast),
      otherIngredients: optional(beer.otherIngredients),
      entryInstructions: optional(beer.entryInstructions),
      collaboratorEmails: emails.length ? emails : undefined,
    }),
  ) as BeerPayload;
}
