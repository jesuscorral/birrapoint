import {
  ChangeDetectionStrategy,
  Component,
  computed,
  DestroyRef,
  inject,
  signal,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { Title } from '@angular/platform-browser';
import { ActivatedRoute, RouterLink } from '@angular/router';

import { ApiError } from '../../core/api/api-error';
import { SignUpPathService } from '../../core/auth/signup-path.service';
import { CompetitionLogoComponent } from './competition-logo.component';
import {
  formatDateRange,
  formatRegistrationWindow,
  REGISTRATION_STATE_LABEL,
  registrationMessage,
} from '../../shared/competitions/public-competition-format';
import { formatCents } from '../../shared/competitions/price';
import { PublicCompetitionsApiService } from '../../core/api/public-competitions-api.service';
import type { PublicCompetitionDetail } from '../../core/api/public-competitions-api.service';
import { BpPublicPageComponent } from '../../shared/components/bp-public-page/bp-public-page.component';
import { PUBLIC_PAGE_STYLES } from '../../shared/components/bp-public-page/bp-public-page.styles';

// US48: the page behind a competition's public link. A slug that does not exist and one of an
// unpublished competition get the same 404, so both show the same "not found".
@Component({
  selector: 'app-public-competition-detail',
  imports: [RouterLink, BpPublicPageComponent, CompetitionLogoComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { lang: 'es' },
  template: `
    <bp-public-page>
      <a routerLink="/concursos" class="text-link">Todos los concursos</a>

      @if (notFound()) {
        <h1>Concurso no encontrado</h1>
        <p class="muted">Revisa el enlace o busca el concurso en el listado.</p>
      } @else if (failed()) {
        <p class="error" role="alert">
          No se ha podido cargar el concurso. Comprueba tu conexión e inténtalo de nuevo.
        </p>
        <button type="button" class="retry" (click)="load()">Reintentar</button>
      } @else if (competition(); as item) {
        <div class="heading">
          <app-competition-logo [url]="item.logoUrl" />
          <h1>{{ item.name }}</h1>
        </div>

        <section class="card" aria-labelledby="registration-title">
          <h2 id="registration-title">Inscripción</h2>
          <p class="muted">{{ registrationMessage() }}</p>
          <p [class]="'state state--' + item.registrationState.toLowerCase()">
            {{ stateLabel[item.registrationState] }}
          </p>

          @if (canApplyAsJudge()) {
            <div class="actions">
              <button type="button" class="action" (click)="startSignUp('judge')">
                Inscribirme como juez
              </button>
              @if (item.registrationState === 'Open') {
                <button type="button" class="action" (click)="startSignUp('brewer')">
                  Inscribir cervezas
                </button>
              }
            </div>
          }
        </section>

        <section class="card">
          <dl>
            <dt>Lugar</dt>
            <dd>{{ item.venue }}</dd>
            <dt>Fechas</dt>
            <dd>{{ dates() }}</dd>
            <dt>Plazo de inscripción</dt>
            <dd>{{ registrationWindow() }}</dd>
            <dt>Precio por cerveza</dt>
            <dd>{{ item.pricePerBeerCents ? cents(item.pricePerBeerCents) : 'Gratis' }}</dd>
            @if (item.entryLimit !== null) {
              <dt>Máximo de cervezas</dt>
              <dd>{{ item.entryLimit }}</dd>
            }
          </dl>
          @if (item.description) {
            <p class="description">{{ item.description }}</p>
          }
        </section>

        <section class="card" aria-labelledby="categories-title">
          <h2 id="categories-title">Categorías y estilos</h2>
          @for (category of item.categories; track category.name) {
            <h3>{{ category.name }}</h3>
            <ul>
              @for (style of category.styles; track style.code) {
                <li>
                  <strong>{{ style.code }}</strong> {{ style.name }}
                </li>
              }
            </ul>
          }
        </section>
      } @else {
        <p class="muted" role="status">Cargando concurso…</p>
      }
    </bp-public-page>
  `,
  styles: [
    PUBLIC_PAGE_STYLES,
    `
      .heading {
        display: flex;
        align-items: center;
        gap: var(--spacing-4);
        margin-bottom: var(--spacing-4);
      }

      .heading h1 {
        margin: 0;
        min-width: 0;
      }

      .actions {
        display: flex;
        flex-wrap: wrap;
        gap: var(--spacing-3);
        margin-top: var(--spacing-4);
      }

      .action {
        flex: 1 1 14rem;
      }

      dt {
        font-weight: 700;
      }

      dd {
        margin: 0 0 var(--spacing-3);
        color: var(--color-bp-text-muted);
      }

      .description {
        margin: 0;
        white-space: pre-line;
      }

      h3 {
        font-weight: 700;
        font-size: 1rem;
        margin: var(--spacing-4) 0 var(--spacing-2);
      }

      ul {
        margin: 0;
        padding-left: var(--spacing-5);
        list-style: disc;
      }
    `,
  ],
})
export class PublicCompetitionDetailComponent {
  private readonly api = inject(PublicCompetitionsApiService);
  private readonly destroyRef = inject(DestroyRef);
  private readonly title = inject(Title);
  private readonly signUp = inject(SignUpPathService);
  private readonly slug = inject(ActivatedRoute).snapshot.paramMap.get('slug') ?? '';

  protected readonly competition = signal<PublicCompetitionDetail | null>(null);
  protected readonly notFound = signal(false);
  protected readonly failed = signal(false);
  protected readonly cents = formatCents;
  protected readonly stateLabel = REGISTRATION_STATE_LABEL;

  // The entry limit counts beers, so a full competition still takes judges (FR-194).
  protected readonly canApplyAsJudge = computed(() => {
    const state = this.competition()?.registrationState;
    return state === 'Open' || state === 'Full';
  });

  protected readonly dates = computed(() => {
    const item = this.competition();
    return item ? formatDateRange(item.startDate, item.endDate) : '';
  });

  protected readonly registrationWindow = computed(() => {
    const item = this.competition();
    return item ? formatRegistrationWindow(item.registrationStart, item.registrationEnd) : '';
  });

  protected readonly registrationMessage = computed(() => {
    const item = this.competition();
    return item
      ? registrationMessage(item.registrationState, item.registrationStart, item.registrationEnd)
      : '';
  });

  constructor() {
    const previousTitle = this.title.getTitle();
    this.destroyRef.onDestroy(() => this.title.setTitle(previousTitle));
    this.load();
  }

  protected load(): void {
    this.failed.set(false);
    this.notFound.set(false);
    this.competition.set(null);
    this.api
      .getBySlug(this.slug)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (competition) => {
          this.competition.set(competition);
          this.title.setTitle(`${competition.name} · BirraPoint`);
        },
        error: (error: unknown) => {
          if (error instanceof ApiError && error.status === 404) {
            this.notFound.set(true);
            this.title.setTitle('Concurso no encontrado · BirraPoint');
          } else {
            this.failed.set(true);
          }
        },
      });
  }

  protected startSignUp(intent: 'judge' | 'brewer'): void {
    this.signUp.start({ intent, competition: this.slug });
  }
}
