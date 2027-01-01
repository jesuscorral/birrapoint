const EVALUATION_STATUSES: Record<string, string> = {
  Submitted: 'Enviada',
  Confirmed: 'Enviada',
  PendingConsensus: 'Pendiente de consenso',
};

/** The state of a submitted evaluation in Spanish. */
export function evaluationStatusLabel(status: string): string {
  return EVALUATION_STATUSES[status] ?? status;
}

/** What to say of an evaluation that has not arrived: nobody waits for the one of a removed judge. */
export function missingLabel(judgeRemoved: boolean): string {
  return judgeRemoved ? 'No enviada' : 'Pendiente';
}
