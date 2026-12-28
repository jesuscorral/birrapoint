import { ApiError } from '../../core/api/api-error';
import type { EntryPayment } from '../../core/api/entry-payments-api.service';
import { beerTitle } from './brewer-format';

const PAID_MEANWHILE = 'El pago ya se ha hecho y se está confirmando.';

function paidMeanwhile(error: unknown): boolean {
  return (
    error instanceof ApiError &&
    error.urn === 'urn:birrapoint:payment-not-pending' &&
    error.extensions['status'] === 'Paid'
  );
}

export function continueErrorMessage(error: unknown): string {
  if (paidMeanwhile(error)) {
    return PAID_MEANWHILE;
  }
  if (error instanceof ApiError && error.urn === 'urn:birrapoint:payment-expired') {
    return 'El plazo para pagar ha terminado.';
  }
  if (error instanceof ApiError && error.urn === 'urn:birrapoint:payment-not-pending') {
    return 'Este pago ya no está pendiente.';
  }
  return 'No se ha podido abrir la página de pago. Inténtalo de nuevo.';
}

export function withdrawPaymentErrorMessage(error: unknown): string {
  return paidMeanwhile(error)
    ? `No se han retirado las cervezas. ${PAID_MEANWHILE}`
    : 'No se han retirado las cervezas. Inténtalo de nuevo en unos minutos.';
}

/** Withdrawing one beer of an unpaid payment withdraws them all, so all are named first (FR-303). */
export function withdrawPaymentQuestion(
  beers: EntryPayment['beers'],
  competitionName: string,
): string {
  const names = beers.map((beer) => `«${beerTitle(beer)}»`).join(', ');
  const [what, undo] =
    beers.length === 1
      ? [`Se retirará ${names}`, 'recuperarla']
      : [
          `Estas cervezas se pagan juntas y se retirarán las ${beers.length}: ${names}`,
          'recuperarlas',
        ];
  return `${what}, de ${competitionName}. No se te cobrará nada. Esta acción no se puede deshacer: no podrás ${undo}, y las plazas quedarán libres.`;
}
