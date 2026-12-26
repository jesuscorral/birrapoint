import {
  afterNextRender,
  ChangeDetectionStrategy,
  Component,
  computed,
  DestroyRef,
  ElementRef,
  inject,
  Injector,
  signal,
} from '@angular/core';
import type { OnInit } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { RouterLink } from '@angular/router';

import { ApiError } from '../../core/api/api-error';
import { BrewerEntriesApiService } from '../../core/api/brewer-entries-api.service';
import type { MyCompetition, MyEntry } from '../../core/api/brewer-entries-api.service';
import { BpPageShellComponent } from '../../core/layout/bp-page-shell/bp-page-shell.component';
import { afterLiveRegionRendered } from '../../shared/a11y/after-live-region-rendered';
import { BpButtonComponent } from '../../shared/components/bp-button/bp-button.component';
import { BpConfirmDialogComponent } from '../../shared/components/bp-confirm-dialog/bp-confirm-dialog.component';
import { beerTitle, LOCKED_REASON, lockedMessage } from './brewer-format';
import { BREWER_PAGE_STYLES } from './brewer.styles';
import { SavedEntryNotice } from './saved-entry-notice';

interface Withdrawal {
  entry: MyEntry;
  competitionName: string;
}

// "Mis cervezas": every beer of the signed-in brewer, by competition (US62, US64).
@Component({
  selector: 'app-brewer-entries',
  imports: [RouterLink, BpPageShellComponent, BpButtonComponent, BpConfirmDialogComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { lang: 'es' },
  template: `
    <bp-page-shell homeLink="/brewer/entries">
      <div class="content">
        <h1 tabindex="-1">Mis cervezas</h1>

        <!-- Stays in view: the focus moves to a beer, which may be far down the page. -->
        <div class="notices">
          <!-- Always in the DOM and empty at first: a live region only announces later changes. -->
          <p class="announcement" role="status">{{ status() }}</p>
          <div role="alert">
            @if (actionError(); as message) {
              <p class="error">{{ message }}</p>
            }
          </div>
        </div>

        @if (loadFailed()) {
          <p class="error" role="alert">
            No se han podido cargar tus cervezas. Comprueba tu conexión e inténtalo de nuevo.
          </p>
          <bp-button label="Reintentar" (clicked)="retry()" />
        } @else if (items(); as list) {
          @if (list.length === 0) {
            <p>Todavía no tienes cervezas inscritas.</p>
            <a routerLink="/concursos" class="text-link">Ver concursos publicados</a>
          }
          @for (item of list; track item.competitionId) {
            <section [attr.aria-labelledby]="'competition-' + item.competitionId">
              <h2 [id]="'competition-' + item.competitionId">{{ item.competitionName }}</h2>
              <p>
                <a [routerLink]="['/concursos', item.competitionSlug]" class="text-link"
                  >Ver el concurso</a
                >
              </p>
              @for (entry of item.entries; track entry.id) {
                <article class="card">
                  <h3 [id]="'entry-' + entry.id" tabindex="-1">{{ beerTitle(entry) }}</h3>
                  <p>{{ entry.styleCode }} — {{ entry.styleName }}</p>
                  @if (entry.categoryName) {
                    <p class="muted">Categoría: {{ entry.categoryName }}</p>
                  }
                  <p>
                    Estado:
                    <strong>{{ entry.status === 'Withdrawn' ? 'Retirada' : 'Inscrita' }}</strong>
                  </p>
                  @if (entry.lockedReason) {
                    <p class="muted">{{ reason[entry.lockedReason] }}</p>
                  }
                  <div class="actions">
                    <a
                      class="text-link"
                      [routerLink]="['/brewer/entries', entry.id]"
                      [attr.aria-label]="
                        (entry.lockedReason ? 'Ver datos de ' : 'Editar ') + beerTitle(entry)
                      "
                      >{{ entry.lockedReason ? 'Ver datos' : 'Editar' }}</a
                    >
                    @if (!entry.lockedReason) {
                      <bp-button
                        label="Retirar"
                        variant="secondary"
                        [ariaLabel]="'Retirar ' + beerTitle(entry)"
                        [loading]="busyId() === entry.id"
                        [disabled]="busyId() !== null"
                        (clicked)="confirming.set({ entry, competitionName: item.competitionName })"
                      />
                    }
                  </div>
                </article>
              }
              @if (item.canAdd) {
                <a
                  class="text-link"
                  [routerLink]="['/concursos', item.competitionSlug, 'cervezas']"
                  [attr.aria-label]="'Añadir cerveza a ' + item.competitionName"
                  >Añadir cerveza</a
                >
              }
            </section>
          }
        }
      </div>
    </bp-page-shell>

    @if (confirming(); as target) {
      <bp-confirm-dialog
        heading="Retirar cerveza"
        [message]="
          '¿Retirar «' +
          beerTitle(target.entry) +
          '» de ' +
          target.competitionName +
          '? Esta acción no se puede deshacer: no podrás recuperarla ni cambiarla, y su plaza quedará libre.'
        "
        confirmLabel="Retirar cerveza"
        (confirmed)="withdraw(target.entry)"
        (cancelled)="confirming.set(null)"
      />
    }
  `,
  styles: [
    BREWER_PAGE_STYLES,
    `
      .notices {
        position: sticky;
        top: 0;
        z-index: 1;
        background: var(--color-bp-hueso-50);
      }

      .announcement:not(:empty) {
        margin: 0;
        padding: var(--spacing-2) 0;
        font-weight: 600;
      }

      h3 {
        scroll-margin-top: 6rem;
      }
    `,
  ],
})
export class BrewerEntriesComponent implements OnInit {
  private readonly api = inject(BrewerEntriesApiService);
  private readonly destroyRef = inject(DestroyRef);
  private readonly injector = inject(Injector);
  private readonly host: HTMLElement = inject(ElementRef).nativeElement;

  protected readonly reason = LOCKED_REASON;
  protected readonly beerTitle = beerTitle;
  protected readonly items = signal<MyCompetition[] | null>(null);
  protected readonly loadFailed = signal(false);
  protected readonly actionError = signal<string | null>(null);
  protected readonly busyId = signal<string | null>(null);
  protected readonly confirming = signal<Withdrawal | null>(null);

  // Set when the brewer comes back from saving a change.
  private readonly savedId = inject(SavedEntryNotice).take();
  private readonly announcement = signal(this.savedId ? 'Se han guardado los cambios.' : '');
  private readonly rendered = signal(false);

  protected readonly status = computed(() => {
    if (!this.rendered()) {
      return '';
    }
    // A withdrawal is still announced when the list cannot be reloaded after it.
    return this.items() || this.loadFailed() ? this.announcement() : 'Cargando tus cervezas…';
  });

  constructor() {
    afterLiveRegionRendered(() => this.rendered.set(true));
  }

  ngOnInit(): void {
    this.load();
  }

  // The button goes away with the error, so the focus needs a new place.
  protected retry(): void {
    this.load(() => this.focusAfterRender('h1'));
  }

  protected load(loaded?: () => void): void {
    this.loadFailed.set(false);
    this.api
      .listMine()
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (items) => {
          this.items.set(items);
          loaded?.();
          if (this.savedId) {
            this.focusEntry(this.savedId);
          }
        },
        error: () => this.loadFailed.set(true),
      });
  }

  protected withdraw(entry: MyEntry): void {
    this.confirming.set(null);
    if (this.busyId()) {
      return;
    }
    this.busyId.set(entry.id);
    // The buttons are disabled meanwhile, which would drop the focus.
    this.focusEntry(entry.id);
    this.announcement.set('');
    this.actionError.set(null);
    this.api
      .withdraw(entry.id)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: () => {
          this.announcement.set(`Has retirado ${beerTitle(entry)}.`);
          this.reload(entry.id);
        },
        error: (error: unknown) => {
          const locked =
            error instanceof ApiError && error.urn === 'urn:birrapoint:entry-locked'
              ? ` ${lockedMessage(error.extensions['reason'])}`
              : ' Inténtalo de nuevo.';
          this.actionError.set(`No se ha podido retirar ${beerTitle(entry)}.${locked}`);
          this.reload(entry.id);
        },
      });
  }

  // The state of the other beers and the room to add more may have changed too.
  private reload(focusId: string): void {
    this.api
      .listMine()
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (items) => {
          this.busyId.set(null);
          this.items.set(items);
          this.focusEntry(focusId);
        },
        error: () => {
          this.busyId.set(null);
          // What is listed is out of date now.
          this.items.set(null);
          this.loadFailed.set(true);
          this.focusAfterRender('h1');
        },
      });
  }

  private focusEntry(id: string): void {
    this.focusAfterRender(`#entry-${id}`);
  }

  private focusAfterRender(selector: string): void {
    afterNextRender(() => this.host.querySelector<HTMLElement>(selector)?.focus(), {
      injector: this.injector,
    });
  }
}
