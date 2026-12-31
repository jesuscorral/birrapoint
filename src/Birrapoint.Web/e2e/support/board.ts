import { expect, Locator, Page } from '@playwright/test';

function beerToken(scope: Page | Locator, blindCode: string): Locator {
  return scope.getByRole('button', { name: `Cerveza ${blindCode} — ver detalles`, exact: true });
}

// Angular CDK drag-drop is pointer-event-based, not native HTML5 DnD, so Playwright's dragTo()
// does not trigger it. A manual pointer sequence with several intermediate mousemoves is what
// CDK's pointer tracking needs to recognise a drag and pick the connected drop list. Both ends are
// measured only once their boxes stop moving: a previous drop re-renders the lists.
export async function pointerDrag(page: Page, source: Locator, target: Locator): Promise<void> {
  await source.scrollIntoViewIfNeeded();
  await target.scrollIntoViewIfNeeded();
  await expect(source).toBeVisible();
  await expect(target).toBeVisible();

  let previousLayout = '';
  await expect
    .poll(
      async () => {
        const layout = JSON.stringify([await source.boundingBox(), await target.boundingBox()]);
        const stable = layout === previousLayout;
        previousLayout = layout;
        return stable;
      },
      { intervals: [150] },
    )
    .toBe(true);

  const sourceBox = await source.boundingBox();
  const targetBox = await target.boundingBox();
  if (!sourceBox || !targetBox) {
    throw new Error('Cannot compute a bounding box for the drag source/target.');
  }

  const startX = sourceBox.x + sourceBox.width / 2;
  const startY = sourceBox.y + sourceBox.height / 2;
  const endX = targetBox.x + targetBox.width / 2;
  const endY = targetBox.y + targetBox.height / 2;

  await page.mouse.move(startX, startY);
  await page.mouse.down();
  for (const fraction of [0.25, 0.5, 0.75, 1]) {
    await page.mouse.move(
      startX + (endX - startX) * fraction,
      startY + (endY - startY) * fraction,
      { steps: 8 },
    );
  }
  await page.mouse.move(endX, endY, { steps: 5 }); // settle at the destination before releasing
  await page.mouse.up();
}

/**
 * Drags a beer onto a table's beer list and waits until the move is reflected: the token is in the
 * target and has left its origin list (Unassigned unless `from` says otherwise).
 */
export async function dropBeerOnTable(
  page: Page,
  blindCode: string,
  target: Locator,
  from: Locator = page.locator('#beers-unassigned'),
): Promise<void> {
  await pointerDrag(page, beerToken(from, blindCode), target);
  await expect(beerToken(target, blindCode)).toBeVisible();
  await expect(beerToken(from, blindCode)).toHaveCount(0);
}

/**
 * Waits until the board has finished its initial load (the unassigned beer or judge lists are
 * populated). The initial board load replaces the tables list when it resolves, so a table added
 * earlier would vanish: add tables only after it resolves.
 */
export async function waitForBoardLoaded(page: Page): Promise<void> {
  await expect(
    page.locator('#beers-unassigned, #judges-unassigned').getByRole('button').first(),
  ).toBeVisible();
}

/** Creates a table from the board form once the board has loaded. */
export async function addTable(page: Page, name: string): Promise<void> {
  await waitForBoardLoaded(page);
  await page.getByLabel('Nombre de la mesa').fill(name);
  await page.getByRole('button', { name: 'Añadir mesa' }).click();
}
