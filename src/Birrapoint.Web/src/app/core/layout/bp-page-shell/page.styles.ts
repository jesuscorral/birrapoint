// Titles, back link and cards of the pages inside bp-page-shell. The shell projects its content,
// so its own styles do not reach it: each page adds these to its `styles`.
export const PAGE_STYLES = `
  h1 {
    font-family: 'Fraunces', serif;
    font-size: 1.75rem;
    font-weight: 600;
    letter-spacing: -0.02em;
    color: var(--color-bp-text);
    margin: 0 0 var(--spacing-4);
    overflow-wrap: anywhere;
  }

  h2 {
    font-family: 'Fraunces', serif;
    font-size: 1.25rem;
    font-weight: 600;
    color: var(--color-bp-text);
    margin: 0 0 var(--spacing-3);
  }

  .page-link {
    display: inline-flex;
    align-items: center;
    min-height: 44px;
    font-weight: 600;
    color: var(--color-bp-cobre-700);
  }

  .page-link:hover {
    text-decoration: underline;
  }

  .page-link:focus-visible {
    outline: 2px solid var(--color-bp-cobre-700);
    outline-offset: 2px;
  }

  .card {
    background: var(--color-bp-surface);
    border: 1px solid var(--color-bp-border);
    border-radius: var(--radius-lg);
    padding: var(--spacing-4);
  }
`;
