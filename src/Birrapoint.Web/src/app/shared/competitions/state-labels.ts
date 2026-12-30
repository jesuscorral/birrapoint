import type { CompetitionState } from '../../core/api/competitions-api.service';
import type { BadgeTone } from '../components/bp-badge/bp-badge.component';

const COMPETITION_STATES: Record<CompetitionState, { label: string; tone: BadgeTone }> = {
  Draft: { label: 'Borrador', tone: 'accent' },
  Active: { label: 'Activa', tone: 'success' },
  InEvaluation: { label: 'En evaluación', tone: 'info' },
  Finalized: { label: 'Finalizada', tone: 'neutral' },
};

const TABLE_STATES: Record<string, string> = { Open: 'Abierta', Closed: 'Cerrada' };

/** The state of a competition in Spanish. */
export function competitionStateLabel(state: string): string {
  return COMPETITION_STATES[state as CompetitionState]?.label ?? state;
}

export function competitionStateTone(state: CompetitionState): BadgeTone {
  return COMPETITION_STATES[state].tone;
}

/** The state of a tasting table in Spanish. */
export function tableStateLabel(state: string): string {
  return TABLE_STATES[state] ?? state;
}
