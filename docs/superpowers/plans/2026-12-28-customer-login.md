# Customer Login Implementation Plan

**Goal:** Customers register and sign in, and reach only their own baskets, orders and discounts.

**Architecture:** ASP.NET Core Identity stores accounts in `ShopDbContext`. Each `Account` belongs to one `Customer`, and the sign-in cookie carries the customer's ID as a claim. Controllers and GraphQL read the ID from there and pass it to the services, which check who owns what.

**Spec:** `docs/superpowers/specs/2026-12-28-login-design.md` (the "Customer login" part)

## Global Constraints

- One use case is one save: registering saves the account and the customer together.
- GraphQL stays read-only. Registering, signing in and signing out are REST.
- No customer ID in any request.

## Review Focus

- Two registrations with the same email at once: one account, and a clear message for the other.
- A failed registration must leave no customer behind.
- A wrong password and an unknown email give the same answer.
- After signing out, nothing of the last customer stays on screen.
- A sign-in that ends while a page is open leads to the sign-in page.

### Task 1: Accounts

**Files:** `Shop/Infrastructure/Identity/*`, `IAccountService.cs`, `AccountController.cs`, `ShopDbContext.cs`, `Program.cs`, migration `AddAccounts`; `Shop.Tests/Api/AccountTests.cs`. `CustomerController` and `CustomerService` go away.

- `POST /api/Account/register` (`firstName`, `email`, `password`) returns the customer's ID and signs in.
- `POST /api/Account/login` (`email`, `password`) and `POST /api/Account/logout`.
- GraphQL `me: Account` with `firstName` and `email`, null when signed out.

### Task 2: Own data only

**Files:** `BasketService.cs`, `OrderService.cs`, `CheckoutService.cs`, the controllers, `Query.cs`, `GraphQLErrorFilter.cs`; `Shop.Tests/Api/AccessTests.cs`

- Services take `customerId` and throw `NotFoundException` for someone else's data.
- GraphQL `openBasket: Basket`; `orders` and `activeDiscount` lose their argument.
- Not signed in: `401` in REST, the code `NOT_SIGNED_IN` in GraphQL.

### Task 3: UI

**Files:** `SignInPage.tsx`, `App.tsx`, `shop.ts`, `api.ts`, the pages, `App.test.tsx`. `session.ts` goes away.

### Task 4: Smoke test and docs

**Files:** `scripts/smoke-test.sh`, `Shop.http`, `README.md`, `docs/adr/adr.md`, `CLAUDE.md`

- [x] Run all tests, then the smoke test on a separate stack upgraded from `main`.
- [x] Check that a sign-in survives replacing the API container.
