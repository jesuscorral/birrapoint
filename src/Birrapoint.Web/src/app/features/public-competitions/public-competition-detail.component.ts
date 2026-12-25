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
import { CompetitionLogoComponent } from './competition-logo.component';
import {
  formatDate,
  formatDateRange,
  formatRegistrationWindow,
  REGISTRATION_STATE_LABEL,
} from './public-competition-format';
import { PublicCompetitionsApiService } from './public-competitions-api.service';
import type { PublicCompetitionDetail } from './public-competitions-api.service';
import { PublicPageComponent } from './public-page.component';
import { PUBLIC_PAGE_STYLES } from './public-page.styles';

// Longer than a frame, so the emptied live region is rendered before it is filled again.
const NOTICE_DELAY_MS = 100;

// US48: the page behind a competition's public link. A slug that does not exist and one of an
// unpublished competition get the same 404, so both show the same "not found".
@Component({
  selector: 'app-public-competition-detail',
  imports: [RouterLink, PublicPageComponent, CompetitionLogoComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { lang: 'es' },
  template: `
    <app-public-page>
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
              <button type="button" class="action" (click)="onRegistrationAction()">
                Inscribirme como juez
              </button>
              @if (item.registrationState === 'Open') {
                <button type="button" class="action" (click)="onRegistrationAction()">
                  Inscribir cervezas
                </button>
              }
            </div>
          }
          <!-- Always in the DOM: a live region only announces changes made after it exists. -->
          <p class="notice" role="status">{{ notice() }}</p>
        </section>

        <section class="card">
          <dl>
            <dt>Lugar</dt>
            <dd>{{ item.venue }}</dd>
            <dt>Fechas</dt>
            <dd>{{ dates() }}</dd>
            <dt>Plazo de inscripción</dt>
            <dd>{{ registrationWindow() }}</dd>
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
    </app-public-page>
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

      .notice:not(:empty) {
        margin: var(--spacing-3) 0 0;
        padding: var(--spacing-3) var(--spacing-4);
        border-radius: var(--radius-md);
        background: var(--color-bp-info-50);
        color: #22536b;
      }

      .notice:empty {
        margin: 0;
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
  private readonly slug = inject(ActivatedRoute).snapshot.paramMap.get('slug') ?? '';

  protected readonly competition = signal<PublicCompetitionDetail | null>(null);
  protected readonly notFound = signal(false);
  protected readonly failed = signal(false);
  protected readonly notice = signal('');
  protected readonly stateLabel = REGISTRATION_STATE_LABEL;

  private noticeTimer: ReturnType<typeof setTimeout> | undefined;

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
    switch (item?.registrationState) {
      case 'Open':
        return item.registrationEnd
          ? `La inscripción está abierta hasta el ${formatDate(item.registrationEnd)}.`
          : 'La inscripción está abierta.';
      case 'Upcoming':
        return item.registrationStart
          ? `La inscripción se abre el ${formatDate(item.registrationStart)}.`
          : 'La inscripción todavía no está abierta.';
      case 'Full':
        return 'No se admiten más cervezas.';
      default:
        return 'La inscripción está cerrada.';
    }
  });

  constructor() {
    const previousTitle = this.title.getTitle();
    this.destroyRef.onDestroy(() => this.title.setTitle(previousTitle));
    this.destroyRef.onDestroy(() => clearTimeout(this.noticeTimer));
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

  protected onRegistrationAction(): void {
    // A live region only announces changes, so every press empties it and fills it again (FR-194).
    clearTimeout(this.noticeTimer);
    this.notice.set('');
    this.noticeTimer = setTimeout(
      () => this.notice.set('La inscripción en línea estará disponible pronto.'),
      NOTICE_DELAY_MS,
    );
  }
}
