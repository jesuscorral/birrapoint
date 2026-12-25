import {
  ChangeDetectionStrategy,
  Component,
  computed,
  DestroyRef,
  inject,
  signal,
} from '@angular/core';
import type { OnInit } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { ActivatedRoute, RouterLink } from '@angular/router';

import { ApiError } from '../../core/api/api-error';
import { PublicCompetitionsApiService } from '../../core/api/public-competitions-api.service';
import type { PublicCompetitionDetail } from '../../core/api/public-competitions-api.service';
import { afterLiveRegionRendered } from '../../shared/a11y/after-live-region-rendered';
import { registrationMessage } from '../../shared/competitions/public-competition-format';
import { BpPublicPageComponent } from '../../shared/components/bp-public-page/bp-public-page.component';
import { PUBLIC_PAGE_STYLES } from '../../shared/components/bp-public-page/bp-public-page.styles';

// Stands at the definitive address of a competition's judge and beer registration until their forms
// exist (FR-202). Which of the two comes from the route data.
@Component({
  selector: 'app-registration-placeholder',
  imports: [RouterLink, BpPublicPageComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { lang: 'es' },
  template: `
    <bp-public-page>
      <h1>{{ title }}</h1>

      <div [class.card]="competition()">
        @if (competition(); as item) {
          <h2>{{ item.name }}</h2>
        }
        <!-- Always in the DOM and empty at first: a live region only announces later changes. -->
        <p class="muted" role="status">{{ status() }}</p>
      </div>

      @if (notFound()) {
        <p><a routerLink="/concursos" class="text-link">Ver concursos publicados</a></p>
      } @else if (failed()) {
        <p class="error" role="alert">
          No se ha podido cargar el concurso. Comprueba tu conexión e inténtalo de nuevo.
        </p>
        <button type="button" class="retry" (click)="load()">Reintentar</button>
      } @else if (competition()) {
        <a [routerLink]="['/concursos', slug]" class="text-link">Ver el concurso</a>
      }
    </bp-public-page>
  `,
  styles: [PUBLIC_PAGE_STYLES],
})
export class RegistrationPlaceholderComponent implements OnInit {
  private readonly api = inject(PublicCompetitionsApiService);
  private readonly destroyRef = inject(DestroyRef);
  private readonly route = inject(ActivatedRoute).snapshot;
  private readonly forBrewer = this.route.data['registration'] === 'brewer';

  protected readonly slug = this.route.paramMap.get('slug') ?? '';
  protected readonly title = this.forBrewer ? 'Inscripción de cervezas' : 'Inscripción como juez';
  protected readonly competition = signal<PublicCompetitionDetail | null>(null);
  protected readonly notFound = signal(false);
  protected readonly failed = signal(false);

  private readonly rendered = signal(false);

  // The entry limit counts beers, so a full competition still takes judges (FR-194).
  private readonly message = computed(() => {
    const item = this.competition();
    if (!item) {
      return '';
    }
    const state = item.registrationState;
    return state === 'Open' || (state === 'Full' && !this.forBrewer)
      ? 'El formulario estará disponible pronto.'
      : registrationMessage(state, item.registrationStart, item.registrationEnd);
  });

  protected readonly status = computed(() => {
    if (!this.rendered() || this.failed()) {
      return '';
    }
    if (this.notFound()) {
      return 'Este concurso ya no está disponible.';
    }
    return this.competition() ? this.message() : 'Cargando concurso…';
  });

  constructor() {
    afterLiveRegionRendered(() => this.rendered.set(true));
  }

  ngOnInit(): void {
    this.load();
  }

  protected load(): void {
    this.failed.set(false);
    this.api
      .getBySlug(this.slug)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (competition) => this.competition.set(competition),
        error: (error: unknown) => {
          if (error instanceof ApiError && error.status === 404) {
            this.notFound.set(true);
          } else {
            this.failed.set(true);
          }
        },
      });
  }
}
