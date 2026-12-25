import { afterNextRender, DestroyRef, inject, NgZone } from '@angular/core';

// Longer than a frame, so assistive technology has seen the empty live region before it is filled.
const FILL_DELAY_MS = 100;

// Runs `action` once the component has been rendered: a live region only announces changes made
// after it exists (FR-205). Must be called in an injection context.
export function afterLiveRegionRendered(action: () => void): void {
  const zone = inject(NgZone);
  let timer: ReturnType<typeof setTimeout> | undefined;
  inject(DestroyRef).onDestroy(() => clearTimeout(timer));
  // Render hooks run outside the zone; the action may navigate, so it is scheduled back inside it.
  afterNextRender(() => {
    zone.run(() => (timer = setTimeout(action, FILL_DELAY_MS)));
  });
}
