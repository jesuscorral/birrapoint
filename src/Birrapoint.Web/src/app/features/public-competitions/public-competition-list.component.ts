import { ChangeDetectionStrategy, Component, DestroyRef, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { Title } from '@angular/platform-browser';
import { RouterLink } from '@angular/router';

import { CompetitionLogoComponent } from './competition-logo.component';
import {
  formatDateRange,
  formatRegistrationWindow,
  NO_REGISTRATION_DATES,
  REGISTRATION_STATE_LABEL,
} from '../../shared/competitions/public-competition-format';
import { PublicCompetitionsApiService } from '../../core/api/public-competitions-api.service';
import type { PublicCompetitionSummary } from '../../core/api/public-competitions-api.service';
import { BpPublicPageComponent } from '../../shared/components/bp-public-page/bp-public-page.component';
import { PUBLIC_PAGE_STYLES } from '../../shared/components/bp-public-page/bp-public-page.styles';

// US47: published competitions, visible without signing in. The API already orders them.
@Component({
  selector: 'app-public-competition-list',
  imports: [RouterLink, BpPublicPageComponent, CompetitionLogoComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { lang: 'es' },
  template: `
    <bp-public-page>
      <h1>Concursos</h1>

      @if (failed()) {
        <p class="error" role="alert">
          No se han podido cargar los concursos. Comprueba tu conexión e inténtalo de nuevo.
        </p>
        <button type="button" class="retry" (click)="load()">Reintentar</button>
      } @else if (competitions(); as items) {
        @if (items.length === 0) {
          <p class="card muted">Todavía no hay concursos publicados.</p>
        } @else {
          <ul class="competitions">
            @for (competition of items; track competition.slug) {
              <li class="card competition">
                <app-competition-logo [url]="competition.logoUrl" />
                <div class="competition__body">
                  <h2>
                    <a [routerLink]="['/concursos', competition.slug]">{{ competition.name }}</a>
                  </h2>
                  <p class="muted">{{ competition.venue }}</p>
                  <p class="muted">{{ dates(competition) }}</p>
                  <p class="muted">{{ registrationWindow(competition) }}</p>
                  <p [class]="'state state--' + competition.registrationState.toLowerCase()">
                    {{ stateLabel[competition.registrationState] }}
                  </p>
                </div>
              </li>
            }
          </ul>
        }
      } @else {
        <p class="muted" role="status">Cargando concursos…</p>
      }
    </bp-public-page>
  `,
  styles: [
    PUBLIC_PAGE_STYLES,
    `
      .competitions {
        list-style: none;
        margin: 0;
        padding: 0;
      }

      .competition {
        position: relative;
        display: flex;
        align-items: flex-start;
        gap: var(--spacing-4);
      }

      .competition:hover {
        border-color: var(--color-bp-cobre-400);
      }

      .competition__body {
        min-width: 0;
      }

      h2 a {
        color: var(--color-bp-text);
      }

      /* The whole card is the touch target; the link keeps the name as its accessible name. */
      h2 a::after {
        content: '';
        position: absolute;
        inset: 0;
      }
    `,
  ],
})
export class PublicCompetitionListComponent {
  private readonly api = inject(PublicCompetitionsApiService);
  private readonly destroyRef = inject(DestroyRef);

  protected readonly competitions = signal<PublicCompetitionSummary[] | null>(null);
  protected readonly failed = signal(false);
  protected readonly stateLabel = REGISTRATION_STATE_LABEL;

  constructor() {
    const title = inject(Title);
    const previousTitle = title.getTitle();
    title.setTitle('Concursos · BirraPoint');
    this.destroyRef.onDestroy(() => title.setTitle(previousTitle));
    this.load();
  }

  protected load(): void {
    this.failed.set(false);
    this.competitions.set(null);
    this.api
      .list()
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (competitions) => this.competitions.set(competitions),
        error: () => this.failed.set(true),
      });
  }

  protected dates(competition: PublicCompetitionSummary): string {
    return formatDateRange(competition.startDate, competition.endDate);
  }

  protected registrationWindow(competition: PublicCompetitionSummary): string {
    const window = formatRegistrationWindow(
      competition.registrationStart,
      competition.registrationEnd,
    );
    return window === NO_REGISTRATION_DATES ? window : `Inscripción: ${window}`;
  }
}
