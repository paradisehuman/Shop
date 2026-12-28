# Basket Quantities

**Goal:** Customers change how many of an item they want on the basket page.

**Architecture:** `Basket.ChangeQuantity` holds the rules and changes the stock with the item, and `BasketService` saves both at once. The page sends the new number, one request at a time, through `useChange`.

**Spec:** `docs/superpowers/specs/2026-12-28-basket-quantities-design.md`

## Global Constraints

- One save per request, through the basket repository.
- `IsReserved` always matches what was taken out of the stock.
- No GraphQL schema change: the page only reads the product's `price` as well.

## Review Focus

- A request that arrives twice, or several at once, must not take stock twice.
- Quick clicks must not get lost while an earlier one is still being saved.
- After an error, the page must show the saved number again.
- An error for one item must not show up next to another.

### Task 1: The API

**Files:** `Basket.cs`, `BasketItem.cs`, `BasketService.cs`, `BasketController.cs`, `Requests.cs`; tests in `BasketQuantityTests.cs`, `Api/ApiTests.cs`, `Api/AccessTests.cs`

- `Basket.ChangeQuantity(Guid productId, int quantity)` replaces `BasketItem.DecreaseQuantity`, which nothing used.
- `PUT /api/Basket/{basketId}/items/{productId}` with `{ "quantity": 2 }`.

### Task 2: The page

**Files:** `web/src/pages/BasketPage.tsx`, `shop.ts`, `styles.css`; tests in `App.test.tsx`

- A line becomes its own component, so that each has its own number and its own error.

### Task 3: Docs and the smoke test

**Files:** `README.md`, `CLAUDE.md`, `Shop/Shop.http`, `scripts/smoke-test.sh`

- [x] Run all tests, then try the page in the browser against a separate stack
