// Shared by the brewer's two pages.
export const BREWER_PAGE_STYLES = `
  .content {
    width: 100%;
    max-width: 40rem;
    margin: 0 auto;
    overflow-wrap: anywhere;
  }

  h1,
  h2 {
    font-family: 'Fraunces', serif;
    font-weight: 600;
    color: var(--color-bp-text);
  }

  h1 {
    font-size: 1.75rem;
    margin: 0 0 var(--spacing-4);
  }

  h2 {
    font-size: 1.25rem;
    margin: var(--spacing-6) 0 var(--spacing-2);
  }

  h3 {
    font-size: 1.125rem;
    font-weight: 600;
    margin: 0 0 var(--spacing-2);
  }

  h1:focus-visible,
  h3:focus-visible,
  a:focus-visible,
  .summary:focus-visible,
  .summary-link:focus-visible {
    outline: 2px solid var(--color-bp-cobre-700);
    outline-offset: 2px;
  }

  .text-link {
    display: inline-flex;
    align-items: center;
    min-height: 44px;
    min-width: 44px;
    font-weight: 600;
    color: var(--color-bp-cobre-700);
  }

  .card {
    min-width: 0;
    background: var(--color-bp-surface);
    border: 1px solid var(--color-bp-border);
    border-radius: var(--radius-lg);
    padding: var(--spacing-4);
    margin: 0 0 var(--spacing-3);
  }

  .card p {
    margin: 0 0 var(--spacing-2);
  }

  .actions {
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    gap: var(--spacing-4);
  }

  .muted {
    color: var(--color-bp-text-muted);
  }

  .announcement:not(:empty) {
    margin: 0 0 var(--spacing-3);
  }

  .error {
    color: var(--color-bp-danger-600);
    background: var(--color-bp-danger-50);
    border-radius: var(--radius-md);
    padding: var(--spacing-3) var(--spacing-4);
    margin: 0 0 var(--spacing-3);
  }
`;
