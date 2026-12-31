import { ApiError } from './api-error';
import type { BirraPointErrorUrn } from './problem-details.model';

export const GENERIC_MESSAGE =
  'No hemos podido completar la acción. Recarga la página e inténtalo de nuevo.';
const NO_CONNECTION = 'No hemos podido conectar. Comprueba tu conexión e inténtalo de nuevo.';
const SERVER_FAILURE = 'Algo ha fallado en el servidor. Inténtalo de nuevo más tarde.';
const TOO_MANY_REQUESTS = 'Demasiados intentos seguidos. Espera un minuto e inténtalo de nuevo.';

// The texts of the API are in English and for developers, so what a person reads is chosen by the
// type of the error (FR-373). A screen that knows more can show a message of its own (FR-376).
const MESSAGES: Record<BirraPointErrorUrn, string> = {
  'urn:birrapoint:validation': 'Hay datos que no son válidos. Revísalos e inténtalo de nuevo.',
  'urn:birrapoint:invalid-state-transition':
    'El estado de la competición no permite hacer esto. Recarga la página para ver el actual.',
  'urn:birrapoint:conflict-of-interest':
    'Hay un conflicto de interés: un juez no puede estar en una mesa con una cerveza suya.',
  'urn:birrapoint:order-already-fixed': 'El orden de cata de esta mesa ya está fijado.',
  'urn:birrapoint:order-not-fixed': 'El orden de cata de esta mesa todavía no está fijado.',
  'urn:birrapoint:out-of-sequence':
    'Esta muestra no es la siguiente en el orden de cata. Vuelve a la mesa y sigue el orden.',
  'urn:birrapoint:evaluation-locked': 'Esta evaluación ya se ha enviado y no se puede cambiar.',
  'urn:birrapoint:table-closed': 'La mesa ya está cerrada y no admite cambios.',
  'urn:birrapoint:evaluations-incomplete':
    'Todavía quedan muestras por evaluar. La mesa no se puede cerrar.',
  'urn:birrapoint:discrepancy-open':
    'Todavía hay discrepancias sin resolver. La mesa no se puede cerrar.',
  'urn:birrapoint:tables-still-open': 'Quedan mesas sin cerrar. Ciérralas antes de finalizar.',
  'urn:birrapoint:publication-incomplete':
    'Faltan datos para publicar la competición. Complétalos e inténtalo de nuevo.',
  'urn:birrapoint:registration-closed': 'La inscripción de este concurso no está abierta.',
  'urn:birrapoint:already-applied': 'Ya has enviado una solicitud para este concurso.',
  'urn:birrapoint:selection-frozen':
    'La evaluación ya ha empezado y las solicitudes de juez no se pueden cambiar.',
  'urn:birrapoint:judge-seated':
    'Esta persona está asignada a una mesa. Quítala de la mesa antes de rechazarla.',
  'urn:birrapoint:entry-limit-reached': 'No quedan plazas para tantas cervezas en este concurso.',
  'urn:birrapoint:email-not-verified':
    'Verifica tu dirección de correo, vuelve a entrar e inténtalo de nuevo.',
  'urn:birrapoint:category-in-use':
    'Hay cervezas inscritas en esa categoría o en ese estilo, así que no se puede quitar.',
  'urn:birrapoint:entry-locked': 'Esta cerveza ya no se puede cambiar.',
  'urn:birrapoint:concurrent-edit':
    'Los datos han cambiado mientras los editabas. Recarga la página e inténtalo de nuevo.',
  'urn:birrapoint:payments-unavailable':
    'No hemos podido conectar con Stripe. Inténtalo de nuevo en unos minutos.',
  'urn:birrapoint:payment-account-required':
    'Para poner un precio necesitas una cuenta de Stripe que pueda cobrar.',
  'urn:birrapoint:price-locked':
    'El precio no se puede cambiar: ya hay cervezas inscritas o pendientes de pago.',
  'urn:birrapoint:price-changed':
    'El precio de la inscripción ha cambiado. Revisa el importe y vuelve a enviar.',
  'urn:birrapoint:payments-paused':
    'El concurso no puede recibir pagos ahora mismo. Inténtalo de nuevo más adelante.',
  'urn:birrapoint:payment-expired': 'El plazo para hacer este pago ha terminado.',
  'urn:birrapoint:payment-not-pending': 'Este pago ya está hecho o cancelado.',
  'urn:birrapoint:erasure-blocked':
    'No puedes borrar tus datos mientras participas en una competición en evaluación o con los resultados sin enviar.',
  'urn:birrapoint:account-erased': 'Esta cuenta se ha borrado y ya no se puede usar.',
  'urn:birrapoint:rate-limited': TOO_MANY_REQUESTS,
};

/** What a person reads when a request fails, whatever text the API sent (FR-373, FR-374). */
export function errorMessage(error: unknown): string {
  // A failure of the application itself must not blame the connection.
  if (!(error instanceof ApiError)) {
    return GENERIC_MESSAGE;
  }
  if (error.urn) {
    return MESSAGES[error.urn];
  }
  if (error.status === 0) {
    return NO_CONNECTION;
  }
  if (error.status === 429) {
    return TOO_MANY_REQUESTS;
  }
  return error.status >= 500 ? SERVER_FAILURE : GENERIC_MESSAGE;
}

/**
 * The messages of a screen for the fields that the API rejected (FR-378). `other` is true when a
 * rejected field has no message in `messages`, so the screen has to say it somewhere else.
 */
export function fieldMessages<Field extends string>(
  error: unknown,
  messages: Record<Field, string>,
): { fields: Partial<Record<Field, string>>; other: boolean } {
  const fields: Partial<Record<Field, string>> = {};
  let other = false;
  const rejected = error instanceof ApiError ? Object.keys(error.errors ?? {}) : [];
  for (const key of rejected) {
    // "categories[1].name" belongs to "categories".
    const root = (/^\w+/.exec(key)?.[0] ?? '').toLowerCase();
    const field = (Object.keys(messages) as Field[]).find((name) => name.toLowerCase() === root);
    if (field) {
      fields[field] = messages[field];
    } else {
      other = true;
    }
  }
  return { fields, other };
}
