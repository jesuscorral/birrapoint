export type RegistrationState = 'Upcoming' | 'Open' | 'Full' | 'Closed';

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

// The API sends instants in UTC; the day shown is the viewer's own.
const INSTANT_FORMAT = new Intl.DateTimeFormat('es-ES', {
  day: 'numeric',
  month: 'long',
  year: 'numeric',
});

export function formatInstantDate(isoInstant: string): string {
  return INSTANT_FORMAT.format(new Date(isoInstant));
}

const INSTANT_TIME_FORMAT = new Intl.DateTimeFormat('es-ES', {
  day: 'numeric',
  month: 'long',
  hour: '2-digit',
  minute: '2-digit',
});

// Day and time for the viewer, for limits that are minutes away.
export function formatInstant(isoInstant: string): string {
  return INSTANT_TIME_FORMAT.format(new Date(isoInstant));
}

export const NO_REGISTRATION_DATES = 'Sin fechas de inscripción';

export function formatDate(isoDate: string): string {
  return DATE_FORMAT.format(new Date(`${isoDate}T00:00:00Z`));
}

export function formatDateRange(start: string, end: string): string {
  return start === end ? formatDate(start) : `Del ${formatDate(start)} al ${formatDate(end)}`;
}

export function formatRegistrationWindow(start: string | null, end: string | null): string {
  return start && end ? `${formatDate(start)} – ${formatDate(end)}` : NO_REGISTRATION_DATES;
}

// Why registration is, or is not, possible (FR-189).
export function registrationMessage(
  state: RegistrationState,
  start: string | null,
  end: string | null,
): string {
  switch (state) {
    case 'Open':
      return end
        ? `La inscripción está abierta hasta el ${formatDate(end)}.`
        : 'La inscripción está abierta.';
    case 'Upcoming':
      return start
        ? `La inscripción se abre el ${formatDate(start)}.`
        : 'La inscripción todavía no está abierta.';
    case 'Full':
      return 'No se admiten más cervezas.';
    default:
      return 'La inscripción está cerrada.';
  }
}
