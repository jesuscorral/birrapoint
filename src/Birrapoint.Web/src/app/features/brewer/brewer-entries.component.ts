import { ChangeDetectionStrategy, Component } from '@angular/core';
import { RouterLink } from '@angular/router';

import { BpPageShellComponent } from '../../core/layout/bp-page-shell/bp-page-shell.component';

// The brewer workspace: an empty state until the brewer's entries are listed.
@Component({
  selector: 'app-brewer-entries',
  imports: [BpPageShellComponent, RouterLink],
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { lang: 'es' },
  template: `
    <bp-page-shell homeLink="/brewer/entries">
      <h1>Mis cervezas</h1>
      <p>Todavía no tienes cervezas inscritas.</p>
      <a routerLink="/concursos">Ver concursos publicados</a>
    </bp-page-shell>
  `,
  styles: `
    h1 {
      font-family: 'Fraunces', serif;
      font-size: 1.75rem;
      font-weight: 600;
      letter-spacing: -0.02em;
      color: var(--color-bp-text);
      margin: 0 0 var(--spacing-4);
    }

    p {
      color: var(--color-bp-text-muted);
      margin: 0 0 var(--spacing-2);
    }

    a {
      display: inline-flex;
      align-items: center;
      min-height: 44px;
      color: var(--color-bp-cobre-700);
      font-weight: 600;
    }

    a:focus-visible {
      outline: 2px solid var(--color-bp-cobre-700);
      outline-offset: 2px;
    }
  `,
})
export class BrewerEntriesComponent {}
