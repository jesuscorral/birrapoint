import type { RegistrationState } from './public-competitions-api.service';

export const REGISTRATION_STATE_LABEL: Record<RegistrationState, string> = {
  Upcoming: 'Próximamente',
  Open: 'Inscripción abierta',
  Full: 'Cupo completo',
  Closed: 'Inscripción cerrada',
};

// The API sends calendar dates ("YYYY-MM-DD"); formatting in UTC keeps the day unchanged.
const DATE_FORMAT = new Intl.DateTimeFormat('es-ES', {
  day: 'numeric',
  month: 'long',
  year: 'numeric',
  timeZone: 'UTC',
});

export function formatDate(isoDate: string): string {
  return DATE_FORMAT.format(new Date(`${isoDate}T00:00:00Z`));
}

export function formatDateRange(start: string, end: string): string {
  return start === end ? formatDate(start) : `Del ${formatDate(start)} al ${formatDate(end)}`;
}
