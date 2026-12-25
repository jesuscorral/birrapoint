import { ChangeDetectionStrategy, Component } from '@angular/core';

// Chrome of the anonymous pages: no identity actions, unlike bp-page-shell. The brand link is a
// plain `href` on purpose: these pages start the app without checking the Keycloak session, and a
// full load of `/` checks it again.
@Component({
  selector: 'bp-public-page',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <header class="public-header">
      <a href="/" class="brand">BirraPoint</a>
    </header>
    <main class="public-main">
      <ng-content />
    </main>
  `,
  styles: `
    :host {
      display: block;
      min-height: 100vh;
      background: var(--color-bp-hueso-50);
      color: var(--color-bp-text);
    }

    .public-header {
      padding: var(--spacing-2) var(--spacing-4);
      background: linear-gradient(
        160deg,
        var(--color-bp-verde-600) 0%,
        var(--color-bp-verde-800) 100%
      );
    }

    .brand {
      display: inline-flex;
      align-items: center;
      min-height: 44px;
      font-family: 'Fraunces', serif;
      font-weight: 700;
      font-size: 1.25rem;
      color: var(--color-bp-text-on-dark);
      text-decoration: none;
    }

    .brand:focus-visible {
      outline: 2px solid var(--color-bp-cobre-300);
      outline-offset: 2px;
    }

    .public-main {
      max-width: 48rem;
      margin: 0 auto;
      padding: var(--spacing-6) var(--spacing-4) var(--spacing-12);
      overflow-wrap: anywhere;
    }
  `,
})
export class BpPublicPageComponent {}
