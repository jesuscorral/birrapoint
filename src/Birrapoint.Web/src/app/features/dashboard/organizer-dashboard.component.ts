import {
  ChangeDetectionStrategy,
  Component,
  effect,
  inject,
  signal,
  viewChild,
} from '@angular/core';
import type { ElementRef } from '@angular/core';
import { RouterLink } from '@angular/router';

import { ApiError } from '../../core/api/api-error';
import { CompetitionsApiService } from '../../core/api/competitions-api.service';
import type { CompetitionState, CompetitionSummary } from '../../core/api/competitions-api.service';
import { describeMissingForPublication } from '../../core/api/publication-missing';
import { BpPageShellComponent } from '../../core/layout/bp-page-shell/bp-page-shell.component';
import { PAGE_STYLES } from '../../core/layout/bp-page-shell/page.styles';
import {
  BpAlertComponent,
  BpBadgeComponent,
  BpButtonComponent,
  BpConfirmDialogComponent,
} from '../../shared/components';
import {
  competitionStateLabel,
  competitionStateTone,
} from '../../shared/competitions/state-labels';

function toGenericApiError(error: unknown): ApiError {
  return error instanceof ApiError
    ? error
    : new ApiError({ status: 0, title: 'Ha ocurrido un error inesperado.', urn: null });
}

function errorMessage(error: ApiError): string {
  return error.detail ?? error.title;
}

// FR-006 forward-only lifecycle: Draft -> Active -> InEvaluation -> Finalized. Finalized has no
// next state, so no advance control is rendered for it (FR-051).
const NEXT_STATE: Record<CompetitionState, CompetitionState | null> = {
  Draft: 'Active',
  Active: 'InEvaluation',
  InEvaluation: 'Finalized',
  Finalized: null,
};

// Describes what the transition does, not just "Advance" (FR-051).
const ADVANCE_LABEL: Record<CompetitionState, string | null> = {
  Draft: 'Publicar',
  Active: 'Iniciar evaluación',
  InEvaluation: 'Finalizar',
  Finalized: null,
};

// US13: post-login ORGANIZER landing — every competition the caller has created
// (contracts/rest-api.md GET /competitions), so they can resume or start work without knowing or
// typing an internal address. Selecting a Draft *or* Active competition reopens the six-step setup
// wizard (Active previously opened the standalone table board directly, which read as "the
// wizard lost its steps"; the wizard's step 6 embeds that same board); InEvaluation and Finalized
// go to the live monitoring dashboard (US9) — there's nothing left to set up once evaluation
// has started.
//
// FR-051: the advance-state action lives as a sibling of the navigation `<a>`, never nested
// inside it — a `<button>` inside an `<a>` is invalid HTML and an accessibility hazard (nested
// interactive controls). The transition is irreversible and forward-only, so it goes through the
// same explicit-confirm pattern as judge-table-order.component.ts's "Fix order": `alertdialog` +
// `cdkTrapFocus`. On success the list is refetched (not locally mutated) so the badge and
// available actions reconcile against the server, same convention as the rest of the codebase.
@Component({
  selector: 'app-organizer-dashboard',
  imports: [
    RouterLink,
    BpPageShellComponent,
    BpAlertComponent,
    BpBadgeComponent,
    BpButtonComponent,
    BpConfirmDialogComponent,
  ],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <bp-page-shell>
      <h1>Competiciones</h1>

      @if (loadError(); as message) {
        <bp-alert type="error">{{ message }}</bp-alert>
      }
      @if (advanceError(); as message) {
        <p #advanceOutcome role="alert" tabindex="-1">{{ message }}</p>
      }
      @if (advanceSuccessMessage(); as message) {
        <p #advanceOutcome role="status" tabindex="-1">{{ message }}</p>
      }

      <a routerLink="/organizer/competitions/new" class="new-competition-action"
        >Nueva competición</a
      >
      <a routerLink="/organizer/payments" class="payments-link">Cobros</a>

      @if (!loadError()) {
        @if (competitions().length === 0) {
          <div class="empty-state">
            <h2>Todavía no hay competiciones</h2>
            <p>Crea la primera para empezar.</p>
          </div>
        } @else {
          <ul class="competition-list">
            @for (competition of competitions(); track competition.id) {
              <li class="competition-list-row">
                <a
                  [routerLink]="destination(competition).commands"
                  [queryParams]="destination(competition).queryParams"
                  class="competition-list-item"
                >
                  <span class="competition-name">{{ competition.name }}</span>
                  <span class="competition-venue">{{ competition.venue }}</span>
                  <span class="competition-dates"
                    >{{ competition.startDate }} – {{ competition.endDate }}</span
                  >
                  <bp-badge
                    [class]="badgeClass(competition.state)"
                    [tone]="stateTone(competition.state)"
                    >{{ stateLabel(competition.state) }}</bp-badge
                  >
                </a>
                @if (advanceLabel(competition.state); as label) {
                  <bp-button
                    variant="secondary"
                    [label]="label"
                    (clicked)="onRequestAdvance(competition)"
                  />
                }
                @if (competition.slug; as slug) {
                  <div
                    class="public-link flex basis-full flex-wrap items-center gap-3 pl-4 text-sm"
                  >
                    <a
                      class="break-all text-bp-cobre-700 underline"
                      [href]="'/concursos/' + slug"
                      [attr.aria-label]="publicPageName(competition.name, slug)"
                    >
                      {{ publicUrl(slug) }}
                    </a>
                    <button
                      type="button"
                      class="min-h-10 cursor-pointer rounded-md border border-bp-border-strong bg-bp-surface px-4 font-semibold"
                      [attr.aria-label]="'Copiar enlace público de ' + competition.name"
                      (click)="onCopyLink(competition.id, slug)"
                    >
                      Copiar enlace
                    </button>
                    <!-- Always present, so the change is announced. -->
                    <span
                      class="font-semibold"
                      [class.text-bp-exito-600]="!copyFeedback()?.failed"
                      [class.text-bp-danger-600]="copyFeedback()?.failed"
                      role="status"
                      >{{
                        copyFeedback()?.id === competition.id ? copyFeedback()?.message : ''
                      }}</span
                    >
                  </div>
                }
              </li>
            }
          </ul>
        }
      }

      @if (confirmingAdvance(); as target) {
        <bp-confirm-dialog
          name="Confirmar cambio de estado"
          [heading]="advanceLabel(target.state)!"
          confirmLabel="Confirmar"
          [message]="advanceMessage(target)"
          [busy]="advancing()"
          (confirmed)="onConfirmAdvance()"
          (cancelled)="onCancelAdvanceConfirm()"
        >
          @if (target.state === 'Draft') {
            <p>
              La competición será visible públicamente: cualquier persona podrá verla sin iniciar
              sesión.
            </p>
          }
        </bp-confirm-dialog>
      }
    </bp-page-shell>
  `,
  styles: [
    PAGE_STYLES,
    `
      .new-competition-action {
        display: inline-flex;
        align-items: center;
        min-height: 44px;
        margin: var(--spacing-2) 0 var(--spacing-6);
        padding: 0 var(--spacing-5);
        border-radius: var(--radius-md);
        /* cobre-500 (#d07a4c) under white is 3.19:1 — the axe sweep flags it as soon as the gate
         runs again. cobre-600 is 4.55:1, cobre-700 6.16:1. */
        background: var(--color-bp-cobre-600);
        color: var(--color-bp-text-on-action);
        text-decoration: none;
        font-weight: 600;
        box-shadow: var(--shadow-sm);
        transition: background 0.15s ease;
      }

      .new-competition-action:hover {
        background: var(--color-bp-cobre-700);
      }

      .new-competition-action:focus-visible {
        outline: none;
        box-shadow:
          0 0 0 3px var(--color-bp-hueso-50),
          0 0 0 5px var(--color-bp-cobre-500);
      }

      .empty-state {
        padding: var(--spacing-12) var(--spacing-4);
        text-align: center;
        color: var(--color-bp-text-muted);
        background: var(--color-bp-surface);
        border: 1px solid var(--color-bp-border);
        border-radius: var(--radius-lg);
      }

      .empty-state h2 {
        font-family: 'Fraunces', serif;
        color: var(--color-bp-text);
        margin: 0 0 var(--spacing-2);
      }

      .payments-link {
        display: inline-flex;
        align-items: center;
        min-height: 44px;
        margin-left: var(--spacing-4);
        font-weight: 600;
        color: var(--color-bp-cobre-700);
      }

      .payments-link:focus-visible {
        outline: 2px solid var(--color-bp-cobre-700);
        outline-offset: 2px;
      }

      .competition-list {
        list-style: none;
        margin: var(--spacing-4) 0 0;
        padding: 0;
        display: flex;
        flex-direction: column;
        gap: var(--spacing-3);
      }

      .competition-list-row {
        display: flex;
        flex-wrap: wrap;
        align-items: center;
        gap: var(--spacing-3);
      }

      /* Basis 0: a long name wraps inside the card instead of pushing the button to the next line. */
      .competition-list-item {
        flex: 1 1 0;
        min-width: 0;
        display: flex;
        flex-wrap: wrap;
        align-items: center;
        gap: var(--spacing-3);
        padding: var(--spacing-4);
        background: var(--color-bp-surface);
        border: 1px solid var(--color-bp-border);
        border-radius: var(--radius-lg);
        text-decoration: none;
        color: inherit;
        transition:
          border-color 0.15s ease,
          box-shadow 0.15s ease;
      }

      .competition-list-item:hover {
        border-color: var(--color-bp-cobre-400);
        box-shadow: var(--shadow-sm);
      }

      .competition-list-item:focus-visible {
        outline: none;
        box-shadow:
          0 0 0 3px var(--color-bp-hueso-50),
          0 0 0 5px var(--color-bp-cobre-500);
      }

      .competition-name {
        font-weight: 700;
        color: var(--color-bp-text);
      }

      .competition-venue,
      .competition-dates {
        color: var(--color-bp-text-muted);
        font-size: 0.9375rem;
      }

      .badge {
        margin-left: auto;
      }

      p[role='alert'] {
        color: var(--color-bp-danger-600);
        background: var(--color-bp-danger-50);
        border: 1px solid var(--color-bp-danger-200);
        border-radius: var(--radius-md);
        padding: var(--spacing-3) var(--spacing-4);
        margin-bottom: var(--spacing-4);
      }

      p[role='status'] {
        color: var(--color-bp-exito-600);
        background: var(--color-bp-exito-50);
        border: 1px solid var(--color-bp-exito-200);
        border-radius: var(--radius-md);
        padding: var(--spacing-3) var(--spacing-4);
        margin-bottom: var(--spacing-4);
      }
    `,
  ],
})
export class OrganizerDashboardComponent {
  private readonly api = inject(CompetitionsApiService);
  protected readonly competitions = signal<CompetitionSummary[]>([]);
  protected readonly loadError = signal<string | null>(null);

  protected readonly confirmingAdvance = signal<CompetitionSummary | null>(null);
  protected readonly advancing = signal(false);
  protected readonly advanceError = signal<string | null>(null);
  protected readonly advanceSuccessMessage = signal<string | null>(null);

  protected readonly copyFeedback = signal<{
    id: string;
    message: string;
    failed: boolean;
  } | null>(null);

  // The error or success message of an advance renders at the top of the page, possibly far above
  // the button that was pressed. Runs once it is rendered, after the dialog has given focus back.
  private readonly advanceOutcome = viewChild<ElementRef<HTMLElement>>('advanceOutcome');

  constructor() {
    this.loadCompetitions();
    effect(() => {
      const element = this.advanceOutcome()?.nativeElement;
      if (element) {
        const reduced = window.matchMedia?.('(prefers-reduced-motion: reduce)').matches;
        element.focus({ preventScroll: true });
        element.scrollIntoView?.({ block: 'nearest', behavior: reduced ? 'auto' : 'smooth' });
      }
    });
  }

  private loadCompetitions(): void {
    this.loadError.set(null);
    this.api.list().subscribe({
      next: (competitions) => this.competitions.set(competitions),
      error: (error: unknown) => this.loadError.set(errorMessage(toGenericApiError(error))),
    });
  }

  // FR-061: the wizard is now reachable in every competition state (all 6 steps always
  // visible, read-only once evaluation starts), so Draft and Active both resolve to the wizard
  // route — Active jumps straight to step 6 (tables), its natural next step, via the query param
  // the wizard itself reads on deep link. InEvaluation/Finalized still go to the live monitor,
  // which is not part of the wizard.
  protected destination(competition: CompetitionSummary): {
    commands: unknown[];
    queryParams: Record<string, unknown>;
  } {
    if (competition.state === 'InEvaluation' || competition.state === 'Finalized') {
      return {
        commands: ['/organizer', 'competitions', competition.id, 'monitor'],
        queryParams: {},
      };
    }
    return {
      commands: ['/organizer', 'competitions', competition.id],
      queryParams: competition.state === 'Active' ? { step: 6 } : {},
    };
  }

  protected publicUrl(slug: string): string {
    return `${window.location.origin}/concursos/${slug}`;
  }

  // The accessible name has to contain the visible address (WCAG 2.5.3).
  protected publicPageName(name: string, slug: string): string {
    return `Página pública de ${name}: ${this.publicUrl(slug)}`;
  }

  // FR-186. The clipboard is missing outside secure contexts and can be refused; both end up in
  // the same message, and the link stays on screen to be copied by hand.
  protected async onCopyLink(id: string, slug: string): Promise<void> {
    this.copyFeedback.set(null);
    try {
      await navigator.clipboard.writeText(this.publicUrl(slug));
      this.copyFeedback.set({ id, message: 'Enlace copiado', failed: false });
    } catch {
      this.copyFeedback.set({
        id,
        message: 'No se ha podido copiar el enlace. Cópialo a mano.',
        failed: true,
      });
    }
  }

  protected badgeClass(state: CompetitionState): string {
    return `badge badge--${state.toLowerCase()}`;
  }

  protected readonly stateLabel = competitionStateLabel;
  protected readonly stateTone = competitionStateTone;

  protected advanceMessage(target: CompetitionSummary): string {
    const next = competitionStateLabel(this.nextState(target.state)!);
    return `"${target.name}" pasará al estado «${next}» y no se puede deshacer. ¿Continuar?`;
  }

  protected nextState(state: CompetitionState): CompetitionState | null {
    return NEXT_STATE[state];
  }

  protected advanceLabel(state: CompetitionState): string | null {
    return ADVANCE_LABEL[state];
  }

  protected onRequestAdvance(competition: CompetitionSummary): void {
    this.advanceError.set(null);
    this.advanceSuccessMessage.set(null);
    this.confirmingAdvance.set(competition);
  }

  protected onCancelAdvanceConfirm(): void {
    this.confirmingAdvance.set(null);
  }

  protected onConfirmAdvance(): void {
    const target = this.confirmingAdvance();
    const targetState = target ? this.nextState(target.state) : null;
    if (!target || !targetState || this.advancing()) {
      return;
    }

    this.advancing.set(true);
    this.advanceError.set(null);
    this.advanceSuccessMessage.set(null);

    this.api.changeState(target.id, targetState).subscribe({
      next: () => {
        this.advancing.set(false);
        this.confirmingAdvance.set(null);
        this.advanceSuccessMessage.set(
          `"${target.name}" ha pasado al estado «${competitionStateLabel(targetState)}».`,
        );
        this.loadCompetitions();
      },
      error: (error: unknown) => {
        this.advancing.set(false);
        this.confirmingAdvance.set(null);
        this.handleAdvanceError(error, target.name);
      },
    });
  }

  private handleAdvanceError(error: unknown, name: string): void {
    const apiError = toGenericApiError(error);

    if (apiError.urn === 'urn:birrapoint:publication-incomplete') {
      this.advanceError.set(
        `No se puede publicar "${name}". Falta: ${describeMissingForPublication(apiError)}.`,
      );
      return;
    }

    if (apiError.urn === 'urn:birrapoint:payment-account-required') {
      this.advanceError.set(
        `No se puede publicar "${name}": tiene un precio y tu cuenta de Stripe no puede cobrar. Revísala en «Cobros».`,
      );
      return;
    }

    if (apiError.urn === 'urn:birrapoint:tables-still-open') {
      const openTableIds = apiError.extensions['openTableIds'];
      const count = Array.isArray(openTableIds) ? openTableIds.length : null;
      this.advanceError.set(
        count !== null
          ? `Mesas sin cerrar: ${count}. Ciérralas antes de finalizar.`
          : 'Quedan mesas sin cerrar. Ciérralas antes de finalizar.',
      );
      return;
    }

    if (apiError.urn === 'urn:birrapoint:invalid-state-transition') {
      this.advanceError.set(
        'El estado de esta competición ya ha cambiado en otro sitio. La lista se ha actualizado.',
      );
      this.loadCompetitions();
      return;
    }

    this.advanceError.set(errorMessage(apiError));
  }
}
