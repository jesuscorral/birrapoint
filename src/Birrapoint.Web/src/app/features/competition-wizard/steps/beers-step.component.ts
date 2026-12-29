import {
  ChangeDetectionStrategy,
  Component,
  DestroyRef,
  inject,
  input,
  output,
  signal,
} from '@angular/core';
import type { OnInit } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';

import type { CompetitionState } from '../../../core/api/competitions-api.service';
import { EntriesApiService } from '../../../core/api/entries-api.service';
import type { EntryListItem } from '../../../core/api/entries-api.service';
import { BpButtonComponent } from '../../../shared/components/bp-button/bp-button.component';
import { BpStepActionsComponent } from '../../../shared/components/bp-step-actions/bp-step-actions.component';
import { ShareLinkComponent } from './share-link.component';

// Brewers register their own beers on the public page, so the organizer only shares its address and
// reads what has been registered (FR-331 to FR-334). Nothing here blocks moving on.
@Component({
  selector: 'app-beers-step',
  imports: [BpButtonComponent, BpStepActionsComponent, ShareLinkComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { lang: 'es' },
  template: `
    @if (state() === 'Draft') {
      <p class="step-lead">
        Los cerveceros podrán inscribir sus cervezas cuando publiques la competición. Entonces verás
        aquí el enlace público para compartirlo con ellos.
      </p>
    }
    <app-share-link heading="Enlace para los cerveceros" [state]="state()" [slug]="slug()">
      Compártelo con quien quieras que participe: cada cervecero inscribe sus cervezas desde esa
      página mientras el plazo de inscripción está abierto.
    </app-share-link>

    <section class="beers" aria-labelledby="beers-title">
      <h2 id="beers-title">
        Cervezas inscritas
        @if (beers(); as list) {
          ({{ list.length }})
        }
      </h2>

      @if (loadFailed()) {
        <p class="error" role="alert">No se han podido cargar las cervezas.</p>
        <bp-button label="Reintentar" variant="secondary" (clicked)="load()" />
      } @else if (beers(); as list) {
        @if (list.length === 0) {
          <p class="muted">Todavía no hay cervezas inscritas.</p>
        } @else {
          <div class="table-scroll" role="group" aria-labelledby="beers-title" tabindex="0">
            <table>
              <caption class="sr-only">
                Cervezas inscritas
              </caption>
              <thead>
                <tr>
                  <th scope="col">Código ciego</th>
                  <th scope="col">Nombre</th>
                  <th scope="col">Categoría</th>
                  <th scope="col">Estilo</th>
                </tr>
              </thead>
              <tbody>
                @for (beer of list; track beer.id) {
                  <tr>
                    <th scope="row">{{ beer.blindCode }}</th>
                    <td>{{ beer.beerName || '—' }}</td>
                    <td>{{ beer.competitionCategoryName || '—' }}</td>
                    <td>{{ beer.styleCode }} — {{ beer.styleName }}</td>
                  </tr>
                }
              </tbody>
            </table>
          </div>
        }
      } @else {
        <p class="muted" role="status">Cargando cervezas…</p>
      }
    </section>

    <bp-step-actions (back)="back.emit()" (next)="saved.emit()" />
  `,
  styles: `
    .step-lead {
      margin: 0 auto var(--spacing-6);
      color: var(--color-bp-text-muted);
      font-size: 0.9375rem;
      max-width: 40rem;
    }

    .beers {
      margin-bottom: var(--spacing-8);
    }

    h2 {
      font-family: 'Fraunces', serif;
      font-size: 1.25rem;
      font-weight: 600;
      margin: 0 0 var(--spacing-3);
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
      overflow-wrap: anywhere;
    }

    .muted {
      color: var(--color-bp-text-muted);
    }

    .error {
      color: #7b1e17;
      font-weight: 600;
    }
  `,
})
export class BeersStepComponent implements OnInit {
  readonly competitionId = input.required<string>();
  readonly state = input.required<CompetitionState>();
  readonly slug = input<string | null>(null);

  readonly saved = output<void>();
  readonly back = output<void>();
  readonly statusChange = output<'complete' | 'partial'>();

  private readonly api = inject(EntriesApiService);
  private readonly destroyRef = inject(DestroyRef);

  // null until the first load; only registered beers come back.
  protected readonly beers = signal<EntryListItem[] | null>(null);
  protected readonly loadFailed = signal(false);

  ngOnInit(): void {
    this.load();
  }

  protected load(): void {
    this.loadFailed.set(false);
    this.beers.set(null);
    this.api
      .getEntries(this.competitionId())
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (beers) => {
          this.beers.set(beers);
          this.statusChange.emit(beers.length > 0 ? 'complete' : 'partial');
        },
        error: () => this.loadFailed.set(true),
      });
  }
}
