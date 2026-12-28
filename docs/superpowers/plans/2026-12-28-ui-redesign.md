# A New Look for the UI

**Goal:** The UI looks like a cheerful home and stationery shop and does everything it did before.

**Architecture:** The colours are custom properties at the top of `styles.css`, each with a light and a dark value. `tileOf(title)` in the new `tile.ts` picks one of five backgrounds for a product, and only `ProductPicture` uses it, so a product looks the same on every page. The basket and the checkout share one two-column layout.

**Spec:** `docs/superpowers/specs/2026-12-28-ui-redesign-design.md`

## Global Constraints

- Button names, messages and page headings stay the same. The welcome banner is the only new text.
- The existing tests pass unchanged.
- Blue (`--accent`) is only for things you can click.
- Text has a contrast of at least 4.5:1, in light and dark mode.
- No new packages, no web fonts, no API changes.

## Review Focus

- A product without a picture shows its initial, which must be readable on every background, in dark mode too.
- A long title or a price of a million must not break a card, a row or the summary.
- A photo with its own background must look right on a coloured one.
- A phone that is 320 pixels wide must not scroll sideways.
- An empty shop must not show the welcome banner above "The shop has no products yet."

### Task 1: Colours, drawings and the top of the page

**Files:** `web/src/tile.ts`, `web/src/tile.test.ts`, `ui.tsx`, `styles.css`, `App.tsx`, `web/public`; tests in `App.test.tsx`

- `tileOf(title: string): number` returns 0 to 4: marigold, coral, sky, mint, lilac. Test: always the same for one title, in range for an empty title and an emoji, and the six samples use all five.
- `ProductPicture` puts it in `data-tile`. Test: a product has the same one in the shop and in the basket.
- The six drawings with navy outlines around every shape, so that they work on any background.
- A new `favicon.svg`, also shown next to "Shop" in the header. The link is still called "Shop".
- The current page is a filled pill in the menu. The number of items in the basket is marigold.

### Task 2: The pages

**Files:** `web/src/pages/*.tsx`, `styles.css`; tests in `App.test.tsx`

- **Products:** the banner and the new cards. Test: the banner shows with products and not in an empty shop.
- **Basket and checkout:** the lines on the left and the card on the right, which stays in view. One column below 52rem.
- **Orders:** receipts in a grid.
- **Sign in and register:** a centred card.
- **Manage:** columns for the picture, title, price, stock and buttons. "Off sale" as a label. The buttons in the rows have no border.

### Task 3: Docs and checks

**Files:** `CLAUDE.md`

- [x] Run the UI tests and the build
- [x] Look at every page in the browser against a separate stack: light, dark, and 320 and 375 pixels wide, with the cases under "Review Focus"
- [x] Measure the contrast of the text on every page
