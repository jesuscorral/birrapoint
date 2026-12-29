import type { ApiError } from '../../../core/api/api-error';
import { formatCents } from '../../../shared/competitions/price';
import { registrationMessage } from '../../../shared/competitions/public-competition-format';
import type { RegistrationState } from '../../../shared/competitions/public-competition-format';
import { BEER_FIELDS, BEER_SERVER_MESSAGES } from '../../../shared/entries/beer-form/beer.model';
import type { BeerField } from '../../../shared/entries/beer-form/beer.model';

export type BrewerField = 'fullName' | 'acceMemberNumber' | 'dateOfBirth' | 'phone';

export const BREWER_FIELD_LABELS: Record<BrewerField, string> = {
  fullName: 'Nombre y apellidos',
  acceMemberNumber: 'Número de socio ACCE',
  dateOfBirth: 'Fecha de nacimiento',
  phone: 'Teléfono',
};

// The API's messages are not written for the person filling in the form, so each field has its own.
const BREWER_MESSAGES: Record<BrewerField, string> = {
  fullName: 'Revisa tu nombre y apellidos.',
  acceMemberNumber: 'Revisa el número de socio ACCE.',
  dateOfBirth: 'Revisa la fecha de nacimiento.',
  phone: 'Revisa el teléfono.',
};

export const CONSENT_MESSAGE = 'Tienes que aceptar el texto de privacidad.';

export type FieldError =
  | { target: 'brewer'; field: BrewerField; message: string }
  | { target: 'beer'; index: number; field: BeerField; message: string }
  | { target: 'consent'; message: string };

function match<T extends string>(fields: readonly T[], name: string): T | undefined {
  return fields.find((field) => field.toLowerCase() === name.toLowerCase());
}

// Keys of the `errors` map of 400 validation, e.g. "brewer.phone" or "beers[1].styleCode".
// `unknown` is true when some key does not belong to any field of the form.
export function readFieldErrors(error: ApiError): { fields: FieldError[]; unknown: boolean } {
  const fields: FieldError[] = [];
  let unknown = false;
  for (const key of Object.keys(error.errors ?? {})) {
    const [, root = '', index, name = ''] =
      /^(?:\$\.)?(\w+)(?:\[(\d+)\])?(?:\.(\w+))?/.exec(key) ?? [];
    const section = root.toLowerCase();
    const brewerField = match(Object.keys(BREWER_MESSAGES) as BrewerField[], name);
    const beerField = match(BEER_FIELDS, name);
    if (section === 'consent') {
      fields.push({ target: 'consent', message: CONSENT_MESSAGE });
    } else if (section === 'brewer' && brewerField) {
      fields.push({ target: 'brewer', field: brewerField, message: BREWER_MESSAGES[brewerField] });
    } else if (section === 'beers' && index !== undefined && beerField) {
      fields.push({
        target: 'beer',
        index: Number(index),
        field: beerField,
        message: BEER_SERVER_MESSAGES[beerField],
      });
    } else {
      unknown = true;
    }
  }
  return { fields, unknown };
}

const plural = (count: number, one: string, many: string) => (count === 1 ? one : many);

function limitMessage(scope: unknown, available: number): string {
  if (scope === 'brewer') {
    return available > 0
      ? `No se ha registrado ninguna cerveza. Puedes añadir ${available} ${plural(available, 'cerveza', 'cervezas')} más en este concurso: quita las que sobren y vuelve a enviar.`
      : 'No se ha registrado ninguna cerveza. Ya has inscrito el máximo de cervezas por participante en este concurso.';
  }
  return available > 0
    ? `No se ha registrado ninguna cerveza: ${plural(available, 'queda', 'quedan')} ${available} ${plural(available, 'plaza', 'plazas')} en el concurso. Quita las que sobren y vuelve a enviar.`
    : 'No se ha registrado ninguna cerveza: no quedan plazas en el concurso.';
}

export const PAYMENTS_PAUSED =
  'La inscripción está en pausa: el concurso no puede recibir pagos ahora mismo. Vuelve a intentarlo más adelante.';

export function describeRefusal(error: ApiError): string {
  if (error.urn === 'urn:birrapoint:payments-unavailable') {
    return 'No se ha podido abrir la página de pago. No se ha registrado ninguna cerveza ni se ha hecho ningún cobro. Inténtalo de nuevo en unos minutos: lo que has escrito sigue aquí.';
  }
  if (error.status === 0 || error.status >= 500) {
    return 'No se ha podido enviar. Comprueba tu conexión e inténtalo de nuevo: lo que has escrito sigue aquí y las cervezas no se registrarán dos veces.';
  }
  switch (error.urn) {
    case 'urn:birrapoint:registration-closed': {
      const state = error.extensions['registrationState'] as RegistrationState | undefined;
      const reason = registrationMessage(state ?? 'Closed', null, null);
      return `No se ha registrado ninguna cerveza. ${reason}`;
    }
    case 'urn:birrapoint:entry-limit-reached':
      return limitMessage(error.extensions['scope'], Number(error.extensions['available'] ?? 0));
    case 'urn:birrapoint:email-not-verified':
      return 'No se ha registrado ninguna cerveza: ya hay una inscripción en este concurso hecha con otra cuenta que usa tu mismo correo. Entra con esa cuenta o contacta con la organización.';
    case 'urn:birrapoint:payments-paused':
      return `No se ha registrado ninguna cerveza. ${PAYMENTS_PAUSED}`;
    case 'urn:birrapoint:price-changed': {
      const price = error.extensions['pricePerBeerCents'];
      const now =
        typeof price === 'number'
          ? `ahora son ${formatCents(price)} por cerveza`
          : 'ahora la inscripción es gratis';
      return `No se ha registrado ninguna cerveza: el precio ha cambiado, ${now}. Revisa el importe y vuelve a enviar.`;
    }
    case 'urn:birrapoint:validation':
      return 'No se ha registrado ninguna cerveza. Revisa los datos marcados.';
    default:
      return 'No se ha podido registrar la inscripción. Inténtalo de nuevo en unos minutos.';
  }
}
