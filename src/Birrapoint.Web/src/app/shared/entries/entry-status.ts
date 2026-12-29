// How the state of an entry and of its payment is called, for its brewer and for the organizer.

export const ENTRY_STATUS = {
  Registered: 'Inscrita',
  Withdrawn: 'Retirada',
  PendingPayment: 'Pendiente de pago',
  Expired: 'Caducada',
} as const;

// The API writes the same names in the organizer's file.
export const ORGANIZER_PAYMENT_STATUS = {
  Free: 'Gratis',
  Pending: 'Pendiente',
  Paid: 'Pagado',
  Expired: 'Caducado',
  Cancelled: 'Cancelado',
  RefundDue: 'Pendiente de devolver',
} as const;
