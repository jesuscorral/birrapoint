import { expect, type Page } from '@playwright/test';

/**
 * Waits until the Dexie `drafts` store (IndexedDB `birrapoint`, FR-026/SC-003) holds a draft whose
 * serialized comments contain every expected text, i.e. the debounced write has reached storage.
 * This is the observable state behind "the draft is saved", replacing a fixed sleep.
 */
export async function waitForDraftWithComments(
  page: Page,
  expectedComments: string[],
  timeout = 5_000,
): Promise<void> {
  await expect
    .poll(
      () =>
        page.evaluate(
          (expected) =>
            new Promise<boolean>((resolve) => {
              const open = indexedDB.open('birrapoint');
              open.onerror = () => resolve(false);
              open.onsuccess = () => {
                const database = open.result;
                if (!database.objectStoreNames.contains('drafts')) {
                  database.close();
                  resolve(false);
                  return;
                }
                const request = database
                  .transaction('drafts', 'readonly')
                  .objectStore('drafts')
                  .getAll();
                request.onerror = () => {
                  database.close();
                  resolve(false);
                };
                request.onsuccess = () => {
                  database.close();
                  resolve(
                    (request.result as { comments?: unknown }[]).some((row) => {
                      const serialized = JSON.stringify(row.comments ?? {});
                      return expected.every((text) =>
                        serialized.includes(JSON.stringify(text).slice(1, -1)),
                      );
                    }),
                  );
                };
              };
            }),
          expectedComments,
        ),
      { message: 'the evaluation draft never reached IndexedDB', timeout },
    )
    .toBe(true);
}

/**
 * Waits until the Dexie `outbox` store is empty: every submitted evaluation was replayed and
 * acknowledged (R-08), so no further replay attempt can follow.
 */
export async function waitForOutboxEmpty(page: Page, timeout = 10_000): Promise<void> {
  await expect
    .poll(
      () =>
        page.evaluate(
          () =>
            new Promise<number>((resolve) => {
              const open = indexedDB.open('birrapoint');
              open.onerror = () => resolve(-1);
              open.onsuccess = () => {
                const database = open.result;
                if (!database.objectStoreNames.contains('outbox')) {
                  database.close();
                  resolve(0);
                  return;
                }
                const request = database
                  .transaction('outbox', 'readonly')
                  .objectStore('outbox')
                  .count();
                request.onerror = () => {
                  database.close();
                  resolve(-1);
                };
                request.onsuccess = () => {
                  database.close();
                  resolve(request.result);
                };
              };
            }),
        ),
      { message: 'the outbox never drained after reconnecting', timeout },
    )
    .toBe(0);
}
