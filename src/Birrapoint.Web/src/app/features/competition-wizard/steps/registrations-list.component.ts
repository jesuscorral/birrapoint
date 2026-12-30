import {
  ChangeDetectionStrategy,
  Component,
  computed,
  DestroyRef,
  ElementRef,
  inject,
  input,
  signal,
  viewChild,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';

import { EntriesApiService } from '../../../core/api/entries-api.service';
import type { Registration } from '../../../core/api/entries-api.service';
import { BpButtonComponent } from '../../../shared/components/bp-button/bp-button.component';
import { downloadBlob } from '../../../shared/download-blob';
import { ENTRY_STATUS, ORGANIZER_PAYMENT_STATUS } from '../../../shared/entries/entry-status';

interface Filters {
  text: string;
  category: string;
  style: string;
  status: string;
  payment: string;
}

type Choice = Exclude<keyof Filters, 'text'>;

interface Option {
  value: string;
  label: string;
}

// An empty value filters nothing.
const NO_FILTERS: Filters = { text: '', category: '', style: '', status: '', payment: '' };

const plain = (text: string): string =>
  text
    .normalize('NFD')
    .replace(/\p{Diacritic}/gu, '')
    .toLowerCase();

const options = (names: Record<string, string>): Option[] =>
  Object.entries(names).map(([value, label]) => ({ value, label }));

const byLabel = (a: Option, b: Option): number => a.label.localeCompare(b.label, 'es');

// Every entry of the competition for its organizer, with filters and the file (US79, US80).
@Component({
  selector: 'app-registrations-list',
  imports: [BpButtonComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { lang: 'es' },
  template: `
    <div class="filters" role="group" aria-label="Filtros de las cervezas">
      <div class="filter filter--text">
        <label for="registrations-text">Buscar</label>
        <input
          #search
          id="registrations-text"
          type="search"
          autocomplete="off"
          aria-describedby="registrations-text-hint"
          [value]="filters().text"
          (input)="set('text', search.value)"
        />
        <span id="registrations-text-hint" class="muted">Código, cervecero o cerveza</span>
      </div>
      @for (choice of choices(); track choice.key) {
        <div class="filter">
          <label [for]="'registrations-' + choice.key">{{ choice.label }}</label>
          <select
            #select
            [id]="'registrations-' + choice.key"
            (change)="set(choice.key, select.value)"
          >
            <option value="" [selected]="!filters()[choice.key]">{{ choice.all }}</option>
            @for (option of choice.options; track option.value) {
              <option [value]="option.value" [selected]="option.value === filters()[choice.key]">
                {{ option.label }}
              </option>
            }
          </select>
        </div>
      }
      @if (filtering()) {
        <bp-button label="Quitar filtros" variant="ghost" (clicked)="clear()" />
      }
    </div>

    <p class="count" role="status">
      Se muestran {{ shown().length }} de {{ registrations().length }} cervezas.
    </p>

    @if (shown().length === 0) {
      <p class="muted">Ninguna cerveza cumple los filtros.</p>
    } @else {
      <div class="table-scroll" role="group" aria-label="Lista de cervezas" tabindex="0">
        <table>
          <caption class="sr-only">
            Cervezas con su cervecero, estado y pago
          </caption>
          <thead>
            <tr>
              <th scope="col">Código ciego</th>
              <th scope="col">Cervecero</th>
              <th scope="col">Cerveza</th>
              <th scope="col">Categoría</th>
              <th scope="col">Estilo</th>
              <th scope="col">Estado</th>
              <th scope="col">Pago</th>
            </tr>
          </thead>
          <tbody>
            @for (item of shown(); track item.id) {
              <tr>
                <th scope="row">{{ item.blindCode }}</th>
                <td>
                  {{ item.brewerName }} <span class="email">{{ item.brewerEmail }}</span>
                </td>
                <td>{{ item.beerName || '—' }}</td>
                <td>{{ item.categoryName || '—' }}</td>
                <td>{{ item.styleCode }} — {{ item.styleName }}</td>
                <td>{{ statusName[item.status] }}</td>
                <td [class.owed]="item.paymentStatus === 'RefundDue'">
                  {{ paymentName[item.paymentStatus] }}
                </td>
              </tr>
            }
          </tbody>
        </table>
      </div>
    }

    <div class="export">
      <bp-button
        label="Descargar todas en Excel"
        variant="secondary"
        [loading]="downloading()"
        (clicked)="download()"
      />
      <p class="muted">
        El fichero lleva todas las cervezas, también las que ocultan los filtros. Une cada código
        ciego con su cervecero: no debe llegar a los jueces.
      </p>
      <div role="alert">
        @if (downloadFailed()) {
          <p class="error">No se ha podido descargar el fichero. Inténtalo de nuevo.</p>
        }
      </div>
    </div>
  `,
  styles: `
    .filters {
      display: flex;
      flex-wrap: wrap;
      gap: var(--spacing-3) var(--spacing-4);
      align-items: flex-start;
    }

    .filters bp-button {
      align-self: center;
    }

    .filter {
      flex: 1 1 11rem;
      min-width: 0;
    }

    .filter--text {
      flex-grow: 2;
    }

    label {
      display: block;
      font-size: 0.875rem;
      font-weight: 600;
      margin-bottom: var(--spacing-1);
    }

    input,
    select {
      width: 100%;
      min-height: 44px;
      padding: 0 var(--spacing-3);
      border: 1px solid var(--color-bp-border-strong);
      border-radius: var(--radius-md);
      background: var(--color-bp-surface);
      color: var(--color-bp-text);
      font: inherit;
    }

    input:focus-visible,
    select:focus-visible {
      outline: 2px solid var(--color-bp-cobre-700);
      outline-offset: 2px;
    }

    .count {
      margin: var(--spacing-3) 0;
      font-weight: 600;
      font-size: 0.875rem;
    }

    .table-scroll {
      overflow-x: auto;
    }

    table {
      width: 100%;
      border-collapse: collapse;
      font-size: 0.875rem;
    }

    th,
    td {
      padding: var(--spacing-2) var(--spacing-3);
      border-bottom: 1px solid var(--color-bp-border);
      text-align: left;
      vertical-align: top;
      overflow-wrap: anywhere;
    }

    .email {
      display: block;
      color: var(--color-bp-text-muted);
      font-size: 0.8125rem;
    }

    .muted {
      color: var(--color-bp-text-muted);
      font-size: 0.8125rem;
    }

    .owed {
      font-weight: 700;
    }

    .export {
      margin-top: var(--spacing-4);
    }

    .error {
      color: var(--color-bp-danger-800);
      font-weight: 600;
    }
  `,
})
export class RegistrationsListComponent {
  readonly competitionId = input.required<string>();
  readonly registrations = input.required<Registration[]>();

  private readonly api = inject(EntriesApiService);
  private readonly destroyRef = inject(DestroyRef);
  private readonly search = viewChild.required<ElementRef<HTMLInputElement>>('search');

  protected readonly statusName = ENTRY_STATUS;
  protected readonly paymentName = ORGANIZER_PAYMENT_STATUS;

  protected readonly filters = signal(NO_FILTERS);
  protected readonly filtering = computed(() =>
    Object.values(this.filters()).some((v) => v !== ''),
  );
  protected readonly downloading = signal(false);
  protected readonly downloadFailed = signal(false);

  protected readonly choices = computed(() => {
    const all = this.registrations();
    const categories = new Set(all.flatMap((r) => r.categoryName ?? []));
    const styles = new Map(all.map((r) => [r.styleCode, `${r.styleCode} — ${r.styleName}`]));
    const choices: { key: Choice; label: string; all: string; options: Option[] }[] = [
      {
        key: 'category',
        label: 'Categoría',
        all: 'Todas',
        options: [...categories].map((name) => ({ value: name, label: name })).sort(byLabel),
      },
      {
        key: 'style',
        label: 'Estilo',
        all: 'Todos',
        options: options(Object.fromEntries(styles)).sort(byLabel),
      },
      { key: 'status', label: 'Estado', all: 'Todos', options: options(ENTRY_STATUS) },
      { key: 'payment', label: 'Pago', all: 'Todos', options: options(ORGANIZER_PAYMENT_STATUS) },
    ];
    return choices;
  });

  protected readonly shown = computed(() => {
    const { text, category, style, status, payment } = this.filters();
    const wanted = plain(text.trim());
    return this.registrations().filter(
      (r) =>
        (!category || r.categoryName === category) &&
        (!style || r.styleCode === style) &&
        (!status || r.status === status) &&
        (!payment || r.paymentStatus === payment) &&
        [r.blindCode, r.brewerName, r.brewerEmail, r.beerName ?? ''].some((value) =>
          plain(value).includes(wanted),
        ),
    );
  });

  protected set(key: keyof Filters, value: string): void {
    this.filters.update((filters) => ({ ...filters, [key]: value }));
  }

  // The button goes away with the filters, and the focus with it.
  protected clear(): void {
    this.filters.set(NO_FILTERS);
    this.search().nativeElement.focus();
  }

  protected download(): void {
    if (this.downloading()) {
      return;
    }
    this.downloading.set(true);
    this.downloadFailed.set(false);
    this.api
      .exportRegistrations(this.competitionId())
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (file) => {
          this.downloading.set(false);
          downloadBlob(file, 'inscripciones.xlsx');
        },
        error: () => {
          this.downloading.set(false);
          this.downloadFailed.set(true);
        },
      });
  }
}
