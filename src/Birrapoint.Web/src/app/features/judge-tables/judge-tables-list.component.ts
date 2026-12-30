import { ChangeDetectionStrategy, Component, inject, signal } from '@angular/core';
import { RouterLink } from '@angular/router';

import { ApiError } from '../../core/api/api-error';
import { BpPageShellComponent } from '../../core/layout/bp-page-shell/bp-page-shell.component';
import { PAGE_STYLES } from '../../core/layout/bp-page-shell/page.styles';
import { BpAlertComponent, BpBadgeComponent, BpButtonComponent } from '../../shared/components';
import { competitionStateLabel, tableStateLabel } from '../../shared/competitions/state-labels';
import { TastingOrderApiService } from './tasting-order-api.service';
import type { JudgeTableSummary } from './tasting-order-api.service';

interface EjectionNavigationState {
  ejected?: boolean;
  tableName?: string;
}

function readEjectionNotice(): { tableName: string | null } | null {
  const state = history.state as EjectionNavigationState | null;
  if (!state?.ejected) {
    return null;
  }
  return { tableName: state.tableName ?? null };
}

function toGenericApiError(error: unknown): ApiError {
  return error instanceof ApiError
    ? error
    : new ApiError({ status: 0, title: 'Ha ocurrido un error inesperado.', urn: null });
}

function errorMessage(error: ApiError): string {
  return error.detail ?? error.title;
}

// US6: post-login JUDGE landing — every table the caller is actively assigned to, across
// every competition that has left Draft (contracts/rest-api.md GET /me/tables). Selecting a
// table navigates into its blind sample/order view.
//
// Session 2026-09-20: wrapped in bp-page-shell (Ajustes/Cerrar sesión/Cambiar rol now fixed here
// too, not just on the organizer dashboard) — the standalone "Cambiar rol" button this screen
// used to carry its own copy of moved into BpPageShellComponent itself.
@Component({
  selector: 'app-judge-tables-list',
  imports: [
    RouterLink,
    BpPageShellComponent,
    BpAlertComponent,
    BpBadgeComponent,
    BpButtonComponent,
  ],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <bp-page-shell homeLink="/judge/tables">
      <h1>Mis mesas</h1>
      <a routerLink="/judge/applications" class="page-link">Mis solicitudes</a>

      @if (ejectionNotice(); as notice) {
        <p role="status" class="ejection-banner">
          El organizador te ha eliminado de {{ notice.tableName ?? 'una mesa' }}.
          <bp-button label="Descartar" variant="secondary" (clicked)="dismissEjectionNotice()" />
        </p>
      }

      @if (loadError(); as message) {
        <bp-alert type="error">{{ message }}</bp-alert>
      }

      @if (loading()) {
        <p role="status">Cargando…</p>
      } @else if (!loadError() && tables().length === 0) {
        <p>Todavía no tienes mesas asignadas.</p>
      }

      <ul class="table-list">
        @for (table of tables(); track table.tableId) {
          <li>
            <a [routerLink]="['/judge', 'tables', table.tableId]" class="table-list-item">
              <span class="table-name">{{ table.name }}</span>
              <span class="table-state">{{ stateText(table) }}</span>
              @if (table.orderFixed) {
                <bp-badge tone="success">
                  Orden fijado{{ table.orderFixedBy ? ' por ' + table.orderFixedBy : '' }}
                </bp-badge>
              } @else {
                <bp-badge tone="warning">Orden sin fijar</bp-badge>
              }
            </a>
          </li>
        }
      </ul>
    </bp-page-shell>
  `,
  styles: [
    PAGE_STYLES,
    `
      .ejection-banner {
        background: var(--color-bp-aviso-50);
        color: var(--color-bp-aviso-800);
        border: 1px solid var(--color-bp-aviso-200);
        padding: var(--spacing-3) var(--spacing-4);
        border-radius: var(--radius-md);
        font-weight: 600;
        display: flex;
        flex-wrap: wrap;
        align-items: center;
        gap: var(--spacing-3);
      }

      .table-list {
        list-style: none;
        margin: var(--spacing-4) 0 0;
        padding: 0;
        display: flex;
        flex-direction: column;
        gap: var(--spacing-3);
      }

      .table-list-item {
        display: flex;
        flex-wrap: wrap;
        align-items: center;
        gap: var(--spacing-3);
        min-height: 44px;
        padding: var(--spacing-4);
        background: var(--color-bp-surface);
        border: 1px solid var(--color-bp-border);
        border-radius: var(--radius-lg);
        text-decoration: none;
        color: inherit;
      }

      .table-list-item:hover {
        border-color: var(--color-bp-cobre-400);
      }

      .table-list-item:focus-visible {
        outline: 2px solid var(--color-bp-cobre-700);
        outline-offset: 2px;
      }

      .table-name {
        font-weight: 700;
        color: var(--color-bp-text);
      }

      .table-state {
        color: var(--color-bp-text-muted);
      }

      .table-list-item bp-badge {
        margin-left: auto;
      }
    `,
  ],
})
export class JudgeTablesListComponent {
  private readonly api = inject(TastingOrderApiService);

  protected readonly tables = signal<JudgeTableSummary[]>([]);
  protected readonly loadError = signal<string | null>(null);
  protected readonly loading = signal(true);

  // US12: a one-time notice read off `history.state`, set by a component that redirected
  // here after this judge was live-removed from a table (judge-table-order.component.ts,
  // evaluation-sheet.component.ts). Doesn't need to survive a reload — read once at construction.
  protected readonly ejectionNotice = signal(readEjectionNotice());

  protected stateText(table: JudgeTableSummary): string {
    const tableState = tableStateLabel(table.tableState).toLowerCase();
    return `${competitionStateLabel(table.competitionState)} · Mesa ${tableState}`;
  }

  constructor() {
    this.loadTables();
  }

  protected dismissEjectionNotice(): void {
    this.ejectionNotice.set(null);
  }

  private loadTables(): void {
    this.loadError.set(null);
    this.loading.set(true);
    this.api.getMyTables().subscribe({
      next: (tables) => {
        this.tables.set(tables);
        this.loading.set(false);
      },
      error: (error: unknown) => {
        this.loadError.set(errorMessage(toGenericApiError(error)));
        this.loading.set(false);
      },
    });
  }
}
