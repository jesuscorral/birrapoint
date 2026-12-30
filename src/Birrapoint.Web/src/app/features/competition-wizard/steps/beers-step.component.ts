import {
  ChangeDetectionStrategy,
  Component,
  computed,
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
import type { Registration } from '../../../core/api/entries-api.service';
import { BpButtonComponent } from '../../../shared/components/bp-button/bp-button.component';
import { BpStepActionsComponent } from '../../../shared/components/bp-step-actions/bp-step-actions.component';
import { RegistrationsListComponent } from './registrations-list.component';
import { ShareLinkComponent } from './share-link.component';

// Brewers register their own beers on the public page, so the organizer only shares its address and
// reads what has been registered (FR-331 to FR-341). Nothing here blocks moving on.
@Component({
  selector: 'app-beers-step',
  imports: [
    BpButtonComponent,
    BpStepActionsComponent,
    RegistrationsListComponent,
    ShareLinkComponent,
  ],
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
        @if (beers()) {
          ({{ registered() }})
        }
      </h2>

      @if (loadFailed()) {
        <p class="error" role="alert">No se han podido cargar las cervezas.</p>
        <bp-button label="Reintentar" variant="secondary" (clicked)="load()" />
      } @else if (beers(); as list) {
        @if (list.length === 0) {
          <p class="muted">Todavía no hay cervezas inscritas.</p>
        } @else {
          <app-registrations-list [competitionId]="competitionId()" [registrations]="list" />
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

    .muted {
      color: var(--color-bp-text-muted);
    }

    .error {
      color: var(--color-bp-danger-800);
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

  // null until the first load; every entry comes back, whatever its status.
  protected readonly beers = signal<Registration[] | null>(null);
  protected readonly registered = computed(
    () => this.beers()?.filter((beer) => beer.status === 'Registered').length ?? 0,
  );
  protected readonly loadFailed = signal(false);

  ngOnInit(): void {
    this.load();
  }

  protected load(): void {
    this.loadFailed.set(false);
    this.beers.set(null);
    this.api
      .getRegistrations(this.competitionId())
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (beers) => {
          this.beers.set(beers);
          this.statusChange.emit(this.registered() > 0 ? 'complete' : 'partial');
        },
        error: () => this.loadFailed.set(true),
      });
  }
}
