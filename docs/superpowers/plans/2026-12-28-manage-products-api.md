# Managing Products, Part 1: Price Rule and API

**Goal:** Prices, stock and availability can change without surprising a customer who is shopping.

**Architecture:** `BasketItem.UnitPrice` is the one price that totals, orders and views use: the item's own price while it is reserved, and the product's otherwise. `Product` gets `IsOnSale`. Changes are REST endpoints for the admin, and GraphQL gets two fields that only the admin can read.

**Spec:** `docs/superpowers/specs/2026-12-28-manage-products-design.md` (everything except "The page")

## Global Constraints

- One use case is one save.
- GraphQL stays read-only and returns views.
- Existing products are on sale after the upgrade.

## Review Focus

- Events carry the basket as JSON, so a held price must survive the round trip.
- An event that was stored before the upgrade has no `IsOnSale`.
- The preview of the total in the UI and the API's check must round alike.
- A stock change while a customer buys must not lose either.
- Off-sale products must not be reachable by visitors, but baskets that contain them still show them.

### Task 1: Prices in baskets

**Files:** `BasketItem.cs`, `Basket.cs`, `OrderItem.cs`, `Product.cs`, `CheckoutService.cs`, `Requests.cs`; `Shop.Tests/PriceChangeTests.cs`, `OutboxTests.cs`

- `BasketItem.UnitPrice`; `Reserve` and `IncreaseQuantity` take today's price.
- `POST /checkout` takes an optional `expectedTotal` and refuses the purchase if the total is different.

### Task 2: API

**Files:** `ProductService.cs`, `ProductController.cs`, `Query.cs`, `Views.cs`, `CustomerClaim.cs`, `ApiExceptionHandler.cs`, `GraphQLErrorFilter.cs`, migration `AddProductIsOnSale`; `Shop.Tests/Api/ManageProductsTests.cs`

- `PUT /api/Product/{id}`: `picture`, `title`, `description`, `price`.
- `POST /api/Product/{id}/change-stock`: `change`.
- `PUT /api/Product/{id}/on-sale`: `isOnSale`.
- GraphQL `allProducts` and `discountTotal`, for the admin. `products` and `product` show only what is on sale, except that the admin can read any `product`.
- Signed in but not an admin: `403` in REST, the code `NOT_ALLOWED` in GraphQL.

### Task 3: UI, smoke test and docs

**Files:** `BasketPage.tsx`, `CheckoutPage.tsx`, `shop.ts`, `App.test.tsx`, `schema.graphql`, `scripts/smoke-test.sh`, `README.md`, `docs/adr/adr.md`, `CLAUDE.md`

- [x] Run all tests, then the smoke test on a separate stack upgraded from `main`.
