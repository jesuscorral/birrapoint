import type { EntryStatus, LockedReason, MyEntry } from '../../core/api/brewer-entries-api.service';

export const ENTRY_STATUS: Record<EntryStatus, string> = {
  Registered: 'Inscrita',
  Withdrawn: 'Retirada',
  PendingPayment: 'Pendiente de pago',
  Expired: 'Caducada',
};

// Why a beer can no longer be changed (FR-262, FR-265).
export const LOCKED_REASON: Record<LockedReason, string> = {
  'registration-closed': 'La inscripción está cerrada: ya no se puede cambiar.',
  'at-table': 'Ya está asignada a una mesa.',
  withdrawn: 'La has retirado del concurso.',
  expired: 'El plazo para pagarla terminó y su plaza quedó libre.',
};

// Beers from the retired import may have no name; every mention of one goes through here.
export function beerTitle(entry: Pick<MyEntry, 'beerName'>): string {
  return entry.beerName || 'Cerveza sin nombre';
}

export function lockedMessage(reason: unknown): string {
  return LOCKED_REASON[reason as LockedReason] ?? 'Ya no se puede cambiar.';
}
