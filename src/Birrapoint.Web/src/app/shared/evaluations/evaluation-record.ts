export interface EvaluationScores {
  aroma: number;
  appearance: number;
  flavor: number;
  mouthfeel: number;
  overall: number;
}

export interface EvaluationComments {
  aroma: string;
  appearance: string;
  flavor: string;
  mouthfeel: string;
  overall: string;
}

/**
 * Session 2026-09-21 (FR-063): structured tasting-sheet descriptors, additive alongside
 * EvaluationScores/EvaluationComments above — mirrors backend's EvaluationDescriptorsDto
 * (Features/Evaluations/EvaluationDescriptors.cs) field-for-field, camelCase both ways. Every
 * field is optional, both at the top level and within each nested section: a judge fills as many
 * or as few as they like. None of it feeds the score/total. Enum-like fields (color/clarity/foam,
 * offFlavors) use the same English tokens as the backend's closed lists
 * (evaluation-descriptor-catalog.ts) — the Spanish labels shown in the UI are a display-only
 * mapping, never sent on the wire.
 */
export interface EvaluationDescriptors {
  appearance?: AppearanceDescriptors;
  aroma?: AromaDescriptors;
  flavor?: FlavorDescriptors;
  mouthfeel?: MouthfeelDescriptors;
  overall?: OverallDescriptors;
  offFlavors?: string[];
}

export interface AppearanceDescriptors {
  color?: string | null;
  colorOther?: string | null;
  colorInappropriate?: boolean;
  clarity?: string | null;
  clarityInappropriate?: boolean;
  foam?: string | null;
  foamOther?: string | null;
  foamInappropriate?: boolean;
  /** Continuous 0–100 bipolar slider (Baja↔Alta). */
  retention?: number | null;
  retentionInappropriate?: boolean;
  texture?: string | null;
  notes?: string | null;
}

/** Discrete 4-stop intensity sliders (Nada/Bajo/Medio/Alto = 0–3). */
export interface AromaDescriptors {
  malt?: number | null;
  maltInappropriate?: boolean;
  hops?: number | null;
  hopsInappropriate?: boolean;
  fermentation?: number | null;
  fermentationInappropriate?: boolean;
}

export interface FlavorDescriptors {
  malt?: number | null;
  maltInappropriate?: boolean;
  hops?: number | null;
  hopsInappropriate?: boolean;
  bitterness?: number | null;
  bitternessInappropriate?: boolean;
  fermentation?: number | null;
  fermentationInappropriate?: boolean;
  /** Continuous 0–100 bipolar slider, Lupulado↔Maltoso. */
  balance?: number | null;
  balanceInappropriate?: boolean;
  /** Continuous 0–100 bipolar slider, Seco↔Dulce. */
  finish?: number | null;
  finishInappropriate?: boolean;
}

export interface MouthfeelDescriptors {
  body?: number | null;
  bodyInappropriate?: boolean;
  carbonation?: number | null;
  carbonationInappropriate?: boolean;
  alcoholWarmth?: number | null;
  alcoholWarmthInappropriate?: boolean;
  creaminess?: number | null;
  creaminessInappropriate?: boolean;
  astringency?: number | null;
  astringencyInappropriate?: boolean;
  notes?: string | null;
}

/** Three continuous 0–100 bipolar sliders. */
export interface OverallDescriptors {
  classicExample?: number | null;
  classicExampleInappropriate?: boolean;
  defects?: number | null;
  defectsInappropriate?: boolean;
  vitality?: number | null;
  vitalityInappropriate?: boolean;
}

/** What a judge wrote about a beer. */
export interface EvaluationRecord {
  scores: EvaluationScores;
  comments: EvaluationComments;
  total: number;
  status: string;
  descriptors: EvaluationDescriptors | null;
  feedback: string | null;
}
