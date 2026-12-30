// Shared by the two public pages, so both keep the same headings, badges, links and buttons.
export const PUBLIC_PAGE_STYLES = `
  h1,
  h2 {
    font-family: 'Fraunces', serif;
    font-weight: 600;
    letter-spacing: -0.02em;
  }

  h1 {
    font-size: 1.75rem;
    line-height: 1.2;
    margin: 0 0 var(--spacing-4);
  }

  h2 {
    font-size: 1.25rem;
    margin: 0 0 var(--spacing-2);
  }

  .card {
    background: var(--color-bp-surface);
    border: 1px solid var(--color-bp-border);
    border-radius: var(--radius-lg);
    padding: var(--spacing-4);
    margin-bottom: var(--spacing-4);
  }

  .muted {
    color: var(--color-bp-text-muted);
    margin: 0;
  }

  .state {
    display: inline-block;
    margin: var(--spacing-2) 0 0;
    padding: 3px 10px;
    border-radius: var(--radius-full);
    font-size: 0.8125rem;
    font-weight: 700;
  }

  .state--open {
    background: var(--color-bp-exito-50);
    color: var(--color-bp-exito-800);
  }

  .state--upcoming {
    background: var(--color-bp-info-50);
    color: var(--color-bp-info-800);
  }

  .state--full {
    background: var(--color-bp-cobre-100);
    color: var(--color-bp-cobre-800);
  }

  .state--closed {
    background: var(--color-bp-hueso-200);
    color: var(--color-bp-text);
  }

  .text-link {
    display: inline-flex;
    align-items: center;
    min-height: 44px;
    color: var(--color-bp-cobre-700);
    font-weight: 600;
  }

  a:focus-visible,
  .retry:focus-visible,
  .action:focus-visible {
    outline: 2px solid var(--color-bp-cobre-700);
    outline-offset: 2px;
  }

  .retry,
  .action {
    min-height: 44px;
    padding: 0 var(--spacing-5);
    border-radius: var(--radius-md);
    border: 1.5px solid var(--color-bp-cobre-600);
    font-weight: 600;
    cursor: pointer;
    background: var(--color-bp-cobre-600);
    color: var(--color-bp-text-on-action);
  }

  .error {
    color: var(--color-bp-danger-600);
    background: var(--color-bp-danger-50);
    border: 1px solid var(--color-bp-danger-200);
    border-radius: var(--radius-md);
    padding: var(--spacing-3) var(--spacing-4);
    margin: 0 0 var(--spacing-4);
  }
`;
