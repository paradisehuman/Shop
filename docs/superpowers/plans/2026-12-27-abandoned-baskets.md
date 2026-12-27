# Abandoned Baskets Implementation Plan

**Goal:** Stock in abandoned baskets goes back on sale, and the items stay in the basket.

**Architecture:** Each basket line knows if it is reserved. `BasketItem.Reserve` and `Release` change the line and the product's stock together, so stock can't be counted twice. A background service releases each inactive basket in its own scope and save.

**Spec:** `docs/superpowers/specs/2026-12-27-abandoned-baskets-design.md`

## Global Constraints

- One use case is one save.
- Defaults: `BasketReservation:Duration` is `00:30:00`, `BasketReservation:CheckInterval` is `00:01:00`.
- Dates are `DateTimeOffset` in UTC.

## Review Focus

- Adding a zero or negative quantity to a released line must not change it.
- Removing a released line must not return its stock a second time.
- A basket that changed between the job's search and its save must be left alone.
- One basket that fails must not stop the others.
- Checkout racing with the job must keep the stock count right.

### Task 1: Reservations in the domain and services

**Files:** `Basket.cs`, `BasketItem.cs`, `BasketService.cs`, `CheckoutService.cs`, `IBasketService.cs`; tests in `Shop.Tests/BasketReservationTests.cs`

- `bool BasketItem.IsReserved`, `void Reserve()`, `void Release()`
- `DateTimeOffset Basket.LastChangedAt`, `BasketItem Basket.AddItem(Product, int)`, `void Basket.ReleaseItems()`, `void Basket.ReserveItems()`
- `void IBasketService.ReserveItems(Guid basketId)`, `Task ReleaseInactiveBasketAsync(Guid basketId, DateTimeOffset inactiveSince)`

- [ ] Write the failing tests, then implement.

### Task 2: Background job, event, migration and GraphQL

**Files:** `BasketItemsReleasedEvent` and its consumer, `BasketReservationOptions.cs`, `BasketReleaseBackgroundService.cs`, `IBasketRepository.GetInactiveIdsAsync(DateTimeOffset)`, `Program.cs`, `appsettings.json`, migration `AddBasketReservations`, `Views.cs`; tests in `Shop.Tests/Api/BasketReleaseTests.cs`, `OutboxTests.cs`, `GraphQLTests.cs`

- [ ] Test the job through the running app, with SQL Server: release, purchase afterwards, and the race with checkout.
- [ ] Check the upgrade on a database with a basket in it.

### Task 3: Basket page and docs

**Files:** `shop.ts`, `BasketPage.tsx`, `styles.css`, `App.test.tsx`, `schema.graphql`, `README.md`, `docs/adr/adr.md`, `CLAUDE.md`

- [ ] Write the failing UI tests, then implement.
- [ ] Run all tests, then the smoke test on a separate stack.
