# Back-in-stock emails

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:executing-plans to implement this plan task-by-task.

**Goal:** Customers can ask for an email when a sold-out product is back.

**Architecture:** A `StockReminder` row says who waits for which product. `Product` raises `ProductAvailableEvent` when it changes from not available to available. The event's consumer writes one email per waiting customer and deletes their rows, in the transaction of the inbox.

**Tech Stack:** as it is; no new packages

**Spec:** `docs/superpowers/specs/2026-12-29-back-in-stock-design.md`

## Global Constraints

- One request, one save. No email is sent from a request.
- The event carries only the product's ID. No email address gets into an event, log or trace.
- Stock returns only through `Product.ReturnStock` or `Product.ChangeStock`, never through `Stock.IncreaseStock` from outside `Product`.
- The customer's ID comes only from `User.GetCustomerId()`.
- Only confirmed addresses get the email.
- The repository keeps a feature in one commit, so there are no commits per task.

## Review Focus

- A restock at the same moment as a request: the customer must not wait for something that already happened (Task 2).
- Two quick clicks, or two devices: one request, and no 500. Many customers at once must not refuse each other (Task 2).
- The item is taken again before the event arrives: everyone keeps waiting (Task 2).
- Stock that returns while the product is off sale: no email until it is on sale (Task 1).
- A long product title must not break the email, whose subject holds 200 characters: the title is only in the body (Task 2).

### Task 1: The event

**Files:** create `Domain/Events/Product/ProductAvailableEvent.cs`; modify `Domain/Entities/Product.cs`, `BasketItem.cs`, `Application/Services/OrderService.cs`; tests in `ProductAvailableTests.cs`, `OutboxTests.cs`

**Produces:** `Product.IsAvailable` (`[JsonIgnore]`, on sale and in stock), `Product.ReturnStock(int quantity)`, `ProductAvailableEvent.ProductId`

- [x] Failing tests: adding stock, putting on sale, releasing, taking fewer and cancelling each raise one event from "not available"; a product that already had stock, or is off sale, raises none; the event survives JSON
- [x] Implement, and run the tests that need no Docker

### Task 2: Asking, stopping and the email

**Files:** create `Domain/Entities/StockReminder.cs`, `Domain/Contracts/IStockReminderRepository.cs`, `IStockReminderEmails.cs`, `Application/Contracts/IStockReminderService.cs`, `Application/Services/StockReminderService.cs`, `Infrastructure/Repositories/StockReminderRepository.cs`, `Infrastructure/Email/StockReminderEmails.cs`, `Domain/Events/Product/ProductAvailableEventConsumer.cs`, `Controllers/StockReminderController.cs`, the migration `AddStockReminders`; modify `ShopDbContext.cs`, `ICustomerRepository.cs`, `CustomerRepository.cs`, `IProductRepository.cs`, `ProductRepository.cs`, `EventBus.cs`, `Program.cs`, `GraphQL/Query.cs`; tests in `StockReminderTests.cs`, `Api/StockReminderTests.cs`

**Consumes:** Task 1

**Produces:**

- `PUT` and `DELETE /api/Product/{productId}/reminder`, for signed-in customers. Repeating either one succeeds.
- GraphQL `stockReminders: [UUID!]`, the IDs of the products the customer waits for
- `400` with "{Title} is no longer on sale.", "{Title} is in stock." or "Please confirm your email first. Then we can write to you.", and `404` for an unknown product

The key of `StockReminder` is `(ProductId, CustomerId)`. After saving one, `AskAsync` reads from the database whether the product is available, and if so deletes it again and answers "{Title} is in stock."

The email, with the subject "A product you wanted is back":

```text
Hello,

Lamp is back in stock. We can't keep one for you, so it may sell out again.

You can find it here:
http://localhost:3000

We only write once. If you miss it, you can ask for another email there.
```

- [x] Failing tests without Docker: each refusal, the exact email, everyone gets one, unconfirmed gets none, and nobody is forgotten if it sold out again
- [x] Implement, and add the migration
- [x] API tests: each of the ways back into stock sends the email, once; `401`; other customers' requests stay private; the two cases at the same moment

### Task 3: The UI

**Files:** `web/schema.graphql`, `web/src/shop.ts`, `pages/ProductsPage.tsx`, `pages/SignInPage.tsx`, `styles.css`; tests in `App.test.tsx`

- [x] Failing tests: asking and stopping; signing in first; the message for an unconfirmed email; a product in stock has no such button
- [x] Implement with `useMine` and `useChange`

### Task 4: Docs and the smoke test

**Files:** `README.md`, `CLAUDE.md`, `docs/adr/adr.md`, `scripts/smoke-test.sh`

- [x] Run all tests, try it by hand in the browser, and run the smoke test
