import type { EvaluationDescriptors } from '../../core/offline/db';
import type { DescriptorOption } from './evaluation-descriptor-catalog';
import {
  CLARITY_OPTIONS,
  COLOR_OPTIONS,
  FOAM_OPTIONS,
  INTENSITY_LABELS,
  OFF_FLAVOR_OPTIONS,
} from './evaluation-descriptor-catalog';

export interface DescriptorGroup {
  label: string;
  texts: string[];
}

const optionLabel = (
  options: DescriptorOption[],
  value: string | null | undefined,
  other?: string | null,
) =>
  value === 'Other' && other
    ? other
    : (options.find((option) => option.value === value)?.label ?? value);

const intensity = (value: number | null | undefined) =>
  value === null || value === undefined ? null : (INTENSITY_LABELS[value] ?? `${value}`);

/** A position between two ends, as the judge's bar has it: 0 is the first one and 100 the second. */
const between = (value: number | null | undefined, start: string, end: string) =>
  value === null || value === undefined ? null : `${value} de 100, de ${start} a ${end}`;

/** "Malta: Medio (inapropiado)", or null when the judge left it blank. */
function text(
  label: string,
  value: string | null | undefined,
  inappropriate?: boolean,
): string | null {
  if (value) {
    return `${label}: ${value}${inappropriate ? ' (inapropiado)' : ''}`;
  }
  return inappropriate ? `${label}: inapropiado` : null;
}

/** What the judge filled in of the structured descriptors (FR-063), by section, in the words of the judge's own sheet. */
export function descriptorGroups(descriptors: EvaluationDescriptors | null): DescriptorGroup[] {
  const { appearance, aroma, flavor, mouthfeel, overall, offFlavors } = descriptors ?? {};
  const groups: { label: string; texts: (string | null | undefined)[] }[] = [
    {
      label: 'Apariencia',
      texts: [
        text(
          'Color',
          optionLabel(COLOR_OPTIONS, appearance?.color, appearance?.colorOther),
          appearance?.colorInappropriate,
        ),
        text(
          'Claridad',
          optionLabel(CLARITY_OPTIONS, appearance?.clarity),
          appearance?.clarityInappropriate,
        ),
        text(
          'Espuma',
          optionLabel(FOAM_OPTIONS, appearance?.foam, appearance?.foamOther),
          appearance?.foamInappropriate,
        ),
        text(
          'Retención',
          between(appearance?.retention, 'Baja', 'Alta'),
          appearance?.retentionInappropriate,
        ),
        text('Textura', appearance?.texture),
        text('Otros', appearance?.notes),
      ],
    },
    {
      label: 'Aroma',
      texts: [
        text('Malta', intensity(aroma?.malt), aroma?.maltInappropriate),
        text('Lúpulos', intensity(aroma?.hops), aroma?.hopsInappropriate),
        text('Fermentación', intensity(aroma?.fermentation), aroma?.fermentationInappropriate),
      ],
    },
    {
      label: 'Sabor',
      texts: [
        text('Malta', intensity(flavor?.malt), flavor?.maltInappropriate),
        text('Lúpulos', intensity(flavor?.hops), flavor?.hopsInappropriate),
        text('Amargor', intensity(flavor?.bitterness), flavor?.bitternessInappropriate),
        text('Fermentación', intensity(flavor?.fermentation), flavor?.fermentationInappropriate),
        text(
          'Equilibrio',
          between(flavor?.balance, 'Lupulado', 'Maltoso'),
          flavor?.balanceInappropriate,
        ),
        text(
          'Final / Retrogusto',
          between(flavor?.finish, 'Seco', 'Dulce'),
          flavor?.finishInappropriate,
        ),
      ],
    },
    {
      label: 'Sensación en boca',
      texts: [
        text('Cuerpo', intensity(mouthfeel?.body), mouthfeel?.bodyInappropriate),
        text(
          'Carbonatación',
          intensity(mouthfeel?.carbonation),
          mouthfeel?.carbonationInappropriate,
        ),
        text(
          'Calor alcohólico',
          intensity(mouthfeel?.alcoholWarmth),
          mouthfeel?.alcoholWarmthInappropriate,
        ),
        text('Cremosidad', intensity(mouthfeel?.creaminess), mouthfeel?.creaminessInappropriate),
        text(
          'Astringencia',
          intensity(mouthfeel?.astringency),
          mouthfeel?.astringencyInappropriate,
        ),
        text('Otros', mouthfeel?.notes),
      ],
    },
    {
      label: 'Impresión general',
      texts: [
        text(
          'Fidelidad al estilo',
          between(overall?.classicExample, 'Ejemplo clásico', 'No acorde al estilo'),
          overall?.classicExampleInappropriate,
        ),
        text(
          'Defectos',
          between(overall?.defects, 'Sin defectos', 'Defectos significativos'),
          overall?.defectsInappropriate,
        ),
        text(
          'Vitalidad',
          between(overall?.vitality, 'Maravillosa', 'Sin vida'),
          overall?.vitalityInappropriate,
        ),
      ],
    },
    {
      label: 'Descriptores de defecto detectados',
      texts: [offFlavors?.map((value) => optionLabel(OFF_FLAVOR_OPTIONS, value)).join(', ')],
    },
  ];
  return groups
    .map(({ label, texts }) => ({ label, texts: texts.filter((item): item is string => !!item) }))
    .filter(({ texts }) => texts.length > 0);
}
