# Order confirmations by email

**Goal:** After a purchase, the customer gets an email with the items, the prices and what they paid.

**Architecture:** `Order` raises `OrderCreatedEvent`, which is saved with the purchase. Its consumer calls `OrderEmails`, which reads the order and writes the email into the `Emails` table. `EmailSender` sends it like the others.

**Spec:** `docs/superpowers/specs/2026-12-28-email-design.md`, part 2

## Global Constraints

- Checkout stays one save, and never waits for RabbitMQ or the email server.
- Only a confirmed address gets the email. A typo would show the purchase to a stranger.
- The email shows the same order number, lines, discount and total as the Orders page.
- No migration and no change to the API.

## Review Focus

- An event that arrives twice must send one email.
- Several purchases within five minutes must send one email each: the pause is only for links.
- Prices must look the same whatever language the server uses.
- An older order must keep its prices after the product changes.

### Task 1: The event and the email

**Files:** `Domain/Entities/Order.cs`, `Domain/Events/Order/OrderCreatedEvent.cs`, `OrderCreatedEventConsumer.cs`, `Domain/Contracts/IOrderEmails.cs`, `Infrastructure/Email/OrderEmails.cs`, `EventBus.cs`, `Program.cs`; tests in `OutboxTests.cs`, `OrderEmailTests.cs`, `Api/OrderEmailTests.cs`

### Task 2: The note about confirming

**Files:** `web/src/ConfirmEmailNote.tsx`; test in `App.test.tsx`

### Task 3: Docs and the smoke test

**Files:** `README.md`, `CLAUDE.md`, `docs/adr/adr.md`, `scripts/smoke-test.sh`

- [x] Run all tests, buy something by hand and read the email, and run the smoke test on both stacks
