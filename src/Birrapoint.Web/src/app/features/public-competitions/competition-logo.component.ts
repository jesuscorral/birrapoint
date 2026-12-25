import { ChangeDetectionStrategy, Component, computed, input, signal } from '@angular/core';

// The logo is an external address typed by the organizer: anything that is not https, or that
// does not load, gets the placeholder. Decorative, since the name is always next to it.
@Component({
  selector: 'app-competition-logo',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    @if (source(); as src) {
      <img [src]="src" alt="" referrerpolicy="no-referrer" (error)="failed.set(true)" />
    } @else {
      <span class="logo-placeholder" aria-hidden="true">
        <svg
          width="28"
          height="28"
          viewBox="0 0 24 24"
          fill="none"
          stroke="currentColor"
          stroke-width="1.8"
          stroke-linecap="round"
          stroke-linejoin="round"
        >
          <path d="M7 8h9v11a2 2 0 0 1-2 2H9a2 2 0 0 1-2-2z" />
          <path d="M16 10h2a2 2 0 0 1 2 2v3a2 2 0 0 1-2 2h-2" />
          <path
            d="M7 8a2.5 2.5 0 0 1 .6-3.6A2.5 2.5 0 0 1 11.5 5a2.5 2.5 0 0 1 4.4 1.2A2 2 0 0 1 16 8"
          />
        </svg>
      </span>
    }
  `,
  styles: `
    :host {
      display: block;
      flex: none;
      width: 4rem;
      height: 4rem;
    }

    img,
    .logo-placeholder {
      width: 100%;
      height: 100%;
      border-radius: var(--radius-md);
    }

    img {
      object-fit: contain;
    }

    .logo-placeholder {
      display: grid;
      place-items: center;
      background: var(--color-bp-cobre-100);
      color: var(--color-bp-cobre-700);
    }
  `,
})
export class CompetitionLogoComponent {
  readonly url = input<string | null>(null);
  protected readonly failed = signal(false);
  protected readonly source = computed(() => {
    const url = this.url();
    return !this.failed() && url?.toLowerCase().startsWith('https://') ? url : null;
  });
}
