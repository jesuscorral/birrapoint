import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';

import type { EvaluationRecord } from '../../core/api/monitoring-api.service';
import { descriptorGroups } from './descriptor-texts';
import { evaluationStatusLabel } from './evaluation-status';

const SECTIONS = [
  { key: 'aroma', label: 'Aroma' },
  { key: 'appearance', label: 'Apariencia' },
  { key: 'flavor', label: 'Sabor' },
  { key: 'mouthfeel', label: 'Sensación en boca' },
  { key: 'overall', label: 'Impresión general' },
] as const;

// What a judge wrote about a beer, to read only (FR-385, FR-386, FR-392).
@Component({
  selector: 'app-evaluation-record',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <p class="evaluation-status">Estado: {{ status() }}</p>
    <dl>
      @for (section of sections; track section.key) {
        <dt>{{ section.label }}</dt>
        <dd>{{ evaluation().scores[section.key] }} — {{ evaluation().comments[section.key] }}</dd>
      }
    </dl>
    <p class="evaluation-total">Total: {{ evaluation().total }}</p>
    @if (descriptors().length > 0) {
      <p class="label">Descriptores</p>
      <ul class="descriptors">
        @for (group of descriptors(); track group.label) {
          <li>
            <strong>{{ group.label }}:</strong> {{ group.texts.join('; ') }}
          </li>
        }
      </ul>
    }
    @if (evaluation().feedback; as feedback) {
      <p class="label">Feedback general</p>
      <p class="feedback">{{ feedback }}</p>
    }
  `,
  styles: `
    dl {
      margin: 0;
    }

    dt,
    .evaluation-total,
    .label {
      font-weight: 700;
    }

    dd {
      margin: 0 0 var(--spacing-2);
    }

    dd,
    li,
    .feedback {
      overflow-wrap: anywhere;
    }

    .label {
      margin: var(--spacing-3) 0 var(--spacing-1);
    }

    .descriptors {
      margin: 0;
      padding-left: var(--spacing-4);
      list-style: disc;
    }

    .feedback {
      margin: 0;
      white-space: pre-line;
    }
  `,
})
export class EvaluationRecordComponent {
  readonly evaluation = input.required<EvaluationRecord>();

  protected readonly sections = SECTIONS;
  protected readonly status = computed(() => evaluationStatusLabel(this.evaluation().status));
  protected readonly descriptors = computed(() => descriptorGroups(this.evaluation().descriptors));
}
