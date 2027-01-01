import type { Signal, WritableSignal } from '@angular/core';
import { signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import type { Observable } from 'rxjs';
import { catchError, map, of, startWith, switchMap } from 'rxjs';

import { ApiError } from '../../core/api/api-error';
import { errorMessage } from '../../core/api/error-messages';

export interface Reloadable<T> {
  /** The last data loaded; a later load that fails keeps it. */
  data: WritableSignal<T | null>;
  /** Why the last load failed, or null. */
  error: Signal<string | null>;
}

/** Loads now and on every `reload$`, dropping an answer that a newer request has made old. Call it in an injection context. */
export function reloadable<T>(
  reload$: Observable<unknown>,
  load: () => Observable<T>,
  notFound?: string,
): Reloadable<T> {
  const data = signal<T | null>(null);
  const error = signal<string | null>(null);

  reload$
    .pipe(
      startWith(null),
      switchMap(() =>
        load().pipe(
          map((value) => () => {
            data.set(value);
            error.set(null);
          }),
          catchError((failure: unknown) =>
            of(() =>
              error.set(
                notFound && failure instanceof ApiError && failure.status === 404
                  ? notFound
                  : errorMessage(failure),
              ),
            ),
          ),
        ),
      ),
      takeUntilDestroyed(),
    )
    .subscribe((apply) => apply());

  return { data, error: error.asReadonly() };
}
