# Cancelling

**Goal:** The customer or the admin can cancel an order until it is shipped.

**Architecture:** `Order.Cancel()` sets `CancelledAt` and raises `OrderCancelledEvent`, whose consumer writes an email with `OrderEmails`. `OrderService.CancelAsync` also returns the stock and takes back the waiting discount, all in one save. Both pages call `POST /api/Order/{id}/cancel`.

**Spec:** `docs/superpowers/specs/2026-12-28-order-progress-design.md`, part 2

## Global Constraints

- One request, one save: the order, the stock and the discount change together or not at all.
- Someone else's order looks like an unknown one, except to the admin.
- The event carries only the order's ID.

## Decisions

- An order remembers whether it used a discount. The prices can't tell: 5% of a few cents rounds to nothing.
- A discount that is taken back gets a status of its own and is not deleted, so it stays clear what happened to it.
- The customer reads that the discount goes too before they confirm, and again in the email, because the admin may be the one who cancels.

## Review Focus

- Cancelling and shipping at once: only one of them succeeds.
- Several clicks at once return the stock once and send one email.
- Whatever is bought and cancelled in whatever order, nobody ends up with a discount without a purchase, or loses one they earned.
- Products that are off sale get their stock back too.

### Task 1: Cancelling in the domain, the database and the API

**Files:** `Order.cs`, `Discount.cs`, `DiscountStatus.cs`, `OrderService.cs`, `OrderRepository.cs`, `OrderController.cs`, `Query.cs`, `Views.cs`, a migration

### Task 2: The email

**Files:** `OrderCancelledEvent.cs` and its consumer, `OrderEmails.cs`, `EventBus.cs`

### Task 3: The UI

**Files:** new `orders.tsx`, `OrdersPage.tsx`, `OrdersToShipPage.tsx`, `shop.ts`, `styles.css`

### Task 4: Docs and the smoke test

- [x] Run all tests, go through the pages by hand, and run the smoke test on both stacks
