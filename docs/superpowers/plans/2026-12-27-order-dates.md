# Order Dates Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Every order records when it was placed, and customers see their newest order first.

**Architecture:** `Order` sets its own date when checkout creates it. The repository sorts, so REST and GraphQL return the same order. The UI only formats the date.

**Tech Stack:** .NET 10, EF Core 10, SQL Server, Hot Chocolate, React, Vitest

**Spec:** `docs/superpowers/specs/2026-12-27-order-dates-design.md`

## Global Constraints

- The field is `CreatedAt` (`createdAt` in REST and GraphQL), a required `DateTimeOffset` in UTC.
- Newest first, then by ID.
- Existing orders get the time of the database upgrade.
- No extra save in checkout: one request, one save.
- No date filter and no paging.

## Review Focus

- A visitor outside UTC sees their own local time: Task 2, `dates.test.ts`.
- The date reads back from SQL Server with its offset: Task 1, `ApiTests`.
- A database with orders in it upgrades without a year-0001 date: Task 1, step 5.
- One order and the list give the same date: Task 1, `ApiTests` and `GraphQLTests`.

---

### Task 1: Date and sorting in the API

**Files:**
- Modify: `Shop/Domain/Entities/Order.cs`, `Shop/Infrastructure/Repositories/OrderRepository.cs`, `Shop/Controllers/OrderResponse.cs`, `Shop/GraphQL/Views.cs`, `web/schema.graphql`
- Create: migration `AddOrderCreatedAt`
- Test: `Shop.Tests/CheckoutDiscountTests.cs`, `Shop.Tests/Api/ApiTests.cs`, `Shop.Tests/Api/GraphQLTests.cs`

**Interfaces:**
- Produces: `DateTimeOffset Order.CreatedAt { get; private set; }`; `DateTimeOffset CreatedAt` after `CustomerId` in `OrderResponse` and `OrderView`; `createdAt: DateTime!` on the GraphQL `Order`.

- [ ] **Step 1: Write the failing tests**
  - `CheckoutDiscountTests.Checkout_Should_SaveOrder`: `order.CreatedAt` is between the times just before and after the purchase, and its offset is zero.
  - `CheckoutDiscountTests.CustomerOrders_Should_ShowTheNewestFirst`: buy 1, 2, then 3 of a product; the quantities come back as `3, 2, 1`.
  - `ApiTests.Purchase_Should_CreateReadableOrders_And_DiscountTheSecond`: totals `.Should().Equal(190m, 100m)`; `createdAt` is recent and has offset zero.
  - `GraphQLTests.Orders_Should_BeReadable_OneByOneAndByCustomer`: ask for `createdAt`; totals `.Should().Equal(190m, 100m)`.
- [ ] **Step 2: Run them.** `dotnet test --filter "FullyQualifiedName~CheckoutDiscountTests"`. Expected: FAIL.
- [ ] **Step 3: Implement.** Set `CreatedAt = DateTimeOffset.UtcNow` in the public `Order` constructor. Sort in `GetByCustomerIdAsync`. Add the field to both responses.
- [ ] **Step 4: Add the migration.** `dotnet ef migrations add AddOrderCreatedAt --project Shop`. Replace the generated year-0001 default with `defaultValueSql: "TODATETIMEOFFSET(SYSUTCDATETIME(), 0)"`.
- [ ] **Step 5: Check the upgrade** on a throwaway SQL Server: migrate to `AddInbox`, insert an order, migrate to the latest. Expected: the order has the current UTC time.
- [ ] **Step 6: Update `web/schema.graphql`** from `/graphql?sdl`.
- [ ] **Step 7: Run everything.** `dotnet test`. Expected: PASS, including `Schema_Should_MatchTheCopyInTheWebProject`.

### Task 2: Date on the orders page

**Files:**
- Create: `web/src/dates.ts`, `web/src/dates.test.ts`
- Modify: `web/codegen.ts`, `web/src/shop.ts`, `web/src/pages/OrdersPage.tsx`, `web/src/App.test.tsx`, `README.md`

**Interfaces:**
- Consumes: `createdAt: DateTime!` from Task 1.
- Produces: `dateTime(iso: string): string`

- [ ] **Step 1: Write the failing tests**
  - `dates.test.ts`: in the time zone `America/New_York`, `dateTime('2026-12-27T19:15:00Z')` is `Dec 27, 2026, 2:15 PM`.
  - `App.test.tsx`: the fake API returns `createdAt`, newest first; after two purchases the page shows `$95.00` before `$100.00`, each with its date.
- [ ] **Step 2: Run them.** `cd web && npm test`. Expected: FAIL.
- [ ] **Step 3: Implement.** Map the `DateTime` scalar to `string`, ask for `createdAt`, and show it in a `<time>` element under the order number.
- [ ] **Step 4: Update the README.** Remove the limitation and say that `orders(customerId)` returns the newest first.
- [ ] **Step 5: Run** `npm test` and `npm run build`. Expected: PASS.
- [ ] **Step 6: Check the real app** in a separate stack, so the existing `shop_sqldata` database is left alone, and run the smoke test against it.
