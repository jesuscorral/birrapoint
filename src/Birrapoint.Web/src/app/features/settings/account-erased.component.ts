import { ChangeDetectionStrategy, Component } from '@angular/core';

import { BpPublicPageComponent } from '../../shared/components/bp-public-page/bp-public-page.component';

// The last page of an erasure (US81). It opens after signing out, so it knows nothing of the person.
@Component({
  selector: 'app-account-erased',
  imports: [BpPublicPageComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { lang: 'es' },
  template: `
    <bp-public-page>
      <h1>Hemos borrado tus datos</h1>
      <p>Tus datos de juez y de cervecero ya no están en BirraPoint, y hemos cerrado tu sesión.</p>
      <p>
        Si también organizas concursos, tu cuenta sigue abierta para eso. Si no, la cuenta se borra
        en unos minutos.
      </p>
      <p><a href="/">Ir al inicio</a></p>
    </bp-public-page>
  `,
  styles: `
    h1 {
      margin: 0 0 var(--spacing-4);
      font-family: 'Fraunces', serif;
      font-size: 1.75rem;
      font-weight: 600;
    }

    p {
      margin: 0 0 var(--spacing-3);
      line-height: 1.5;
    }

    a {
      display: inline-flex;
      align-items: center;
      min-height: 44px;
      font-weight: 600;
      color: var(--color-bp-verde-600);
      text-decoration: underline;
      text-underline-offset: 3px;
    }

    a:focus-visible {
      outline: 2px solid var(--color-bp-cobre-500);
      outline-offset: 2px;
    }
  `,
})
export class AccountErasedComponent {}
