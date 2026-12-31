import { TestBed } from '@angular/core/testing';

import type { EvaluationRecord } from '../../core/api/monitoring-api.service';
import { EvaluationRecordComponent } from './evaluation-record.component';

const RECORD: EvaluationRecord = {
  scores: { aroma: 10, appearance: 3, flavor: 18, mouthfeel: 4, overall: 9 },
  comments: {
    aroma: 'Malta limpia',
    appearance: 'Dorada y clara',
    flavor: 'Equilibrada',
    mouthfeel: 'Cuerpo medio',
    overall: 'Buen ejemplo',
  },
  total: 44,
  status: 'PendingConsensus',
  descriptors: null,
  feedback: null,
};

function render(record: Partial<EvaluationRecord> = {}): HTMLElement {
  const fixture = TestBed.createComponent(EvaluationRecordComponent);
  fixture.componentRef.setInput('evaluation', { ...RECORD, ...record });
  fixture.detectChanges();
  return fixture.nativeElement as HTMLElement;
}

describe('EvaluationRecordComponent', () => {
  it('shows the state, the score and comment of each section, and the total', () => {
    const element = render();

    expect(element.textContent).toContain('Estado: Pendiente de consenso');
    const sections = [...element.querySelectorAll('dt')].map((dt) => [
      dt.textContent?.trim(),
      dt.nextElementSibling?.textContent?.trim(),
    ]);
    expect(sections).toEqual([
      ['Aroma', '10 — Malta limpia'],
      ['Apariencia', '3 — Dorada y clara'],
      ['Sabor', '18 — Equilibrada'],
      ['Sensación en boca', '4 — Cuerpo medio'],
      ['Impresión general', '9 — Buen ejemplo'],
    ]);
    expect(element.textContent).toContain('Total: 44');
    expect(element.querySelector('input, textarea, select, button')).toBeNull();
  });

  it('leaves out what the judge did not fill in', () => {
    const element = render({ descriptors: { aroma: { malt: null, maltInappropriate: false } } });

    expect(element.textContent).not.toContain('Descriptores');
    expect(element.textContent).not.toContain('Feedback general');
  });

  it('shows the descriptors and the feedback in Spanish (FR-392)', () => {
    const element = render({
      descriptors: {
        appearance: {
          color: 'Other',
          colorOther: 'Rubí',
          clarity: 'Hazy',
          clarityInappropriate: true,
          retention: 80,
          notes: 'Burbuja fina',
        },
        aroma: { malt: 0, hops: 2, hopsInappropriate: true },
        flavor: { balance: 70 },
        overall: { defectsInappropriate: true },
        offFlavors: ['Smoky', 'Metallic'],
      },
      feedback: 'Muy bien hecha.',
    });

    const items = [...element.querySelectorAll('.descriptors li')].map((li) =>
      li.textContent?.replace(/\s+/g, ' ').trim(),
    );
    expect(items).toEqual([
      'Apariencia: Color: Rubí; Claridad: Turbia (inapropiado); Retención: 80 de 100, de Baja a Alta; Otros: Burbuja fina',
      'Aroma: Malta: Nada; Lúpulos: Medio (inapropiado)',
      'Sabor: Equilibrio: 70 de 100, de Lupulado a Maltoso',
      'Impresión general: Defectos: inapropiado',
      'Descriptores de defecto detectados: Ahumado, Metálico',
    ]);
    expect(element.textContent).toContain('Muy bien hecha.');
  });
});
