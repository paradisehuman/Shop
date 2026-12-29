# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

Shop is an e-commerce backend (ASP.NET Core, .NET 11, EF Core, SQL Server, RabbitMQ via Rebus) built with Domain-Driven Design, with a small React UI in `web`. The README has the endpoint list and known limitations; `docs/adr/adr.md` has the reasons behind the design.

## Commands

```bash
dotnet build Shop.sln
dotnet test                                                     # everything; needs Docker running
dotnet test --filter "FullyQualifiedName!~Shop.Tests.Api"       # only tests that don't need Docker
dotnet test --filter "FullyQualifiedName~OutboxTests.FailedSave_Should_StoreNothing"   # a single test

docker compose up --build            # UI on :3000, API on :8080 (/swagger), RabbitMQ UI on :15672, emails on :8025, monitoring on :18888
./scripts/smoke-test.sh              # end-to-end check; the compose stack must already be running

dotnet ef migrations add <Name> --project Shop                  # goes to Infrastructure/DataAccess/Migrations
dotnet ef migrations has-pending-model-changes --project Shop

cd web && npm run dev                # UI on :3000 with the API from compose; SHOP_API sets another address
cd web && npm test                   # UI tests, no Docker needed
cd web && npm run build              # also checks the types

cd infra && terraform init && terraform apply   # the compose stack in Terraform, same ports; destroy deletes its database
cd infra && terraform fmt -check && terraform validate
CONTAINER_PREFIX=shop-tf- ./scripts/smoke-test.sh   # smoke test against the Terraform stack
```

There is no separate lint step. CI builds in Release, runs all tests, builds and tests the UI, checks the Terraform files, and runs the smoke test against the compose stack.

`compose.yaml` does not publish the SQL Server or RabbitMQ (5672) ports, so running the API with `dotnet run` needs its own instances on `localhost:1433` and `localhost:5672`. Migrations run at startup only when `Database:MigrateOnStartup` is true, which compose and the API tests set.

## Architecture

One project, `Shop`, layered by folder: `Controllers` → `Application/Services` → `Domain`, with `Infrastructure` implementing the interfaces in `Domain/Contracts`. `GraphQL` sits beside `Controllers` and is read-only. All dependency injection is in `Program.cs`, and the Rebus setup in `EventBus`.

### One request, one save

The scoped `ShopDbContext` is the unit of work. Repository `SaveAsync` methods save *everything* tracked, not just their argument, while `Add` methods (orders, discounts) only track. Use cases rely on this to be atomic:

- Adding, changing or removing a basket item changes the basket and the product's stock, then saves once through the basket repository.
- Checkout takes the stock of released items again, applies the customer's active discount, adds the order, completes the basket and creates the next 5% discount, all saved by the one `SaveAsync` in `BasketService.CompletePurchase`.

An extra save in the middle of a use case would break this.

`Product`, `Basket`, `Discount` and `Order` have a shadow `RowVersion` for optimistic concurrency. `BasketRepository.SaveAsync` deliberately marks the basket as modified so that changes to its items are guarded too.

### Abandoned baskets

`BasketReleaseBackgroundService` returns the stock of baskets with no changes for `BasketReservation:Duration`, one scope and one save per basket. The items stay in the basket with `IsReserved` false until the customer adds more of them or checks out.

Change the stock of a basket item only through `BasketItem.Reserve` and `Release`, which keep `IsReserved` in step, and its quantity through `Basket.ChangeQuantity`. Returning the stock of a released item directly would count it twice.

### Cleanup

`CleanupBackgroundService` runs `OldDataCleaner` every hour. It deletes baskets, bought or not, 90 days after their last change, and inbox rows after 30 days. The times are under `Cleanup` in `appsettings.json`.

- Bought baskets disappear, so read what was sold from the orders. The total of all discounts is the full price of the ordered items minus what was paid, without cancelled orders.
- An open basket that still holds stock must never be deleted, or the stock is lost.
- Reads go ahead of writes in this database, so the statement that deletes has to check the age again, and not only the search before it.
- The first run is one interval after the start, so that the inbox can skip repeats that waited while the app was down.
- An item always belongs to a basket: removing it from `Basket.Items` deletes its row.

### Sold-out products

A `StockReminder` says that a customer waits for a product. `Product` raises `ProductAvailableEvent` when it changes from not available to available (on sale and in stock), and `StockReminderEmails` then writes the emails and deletes the reminders in one save.

- Stock comes back only through `Product.ReturnStock` or `ChangeStock`. `Stock.IncreaseStock` directly would tell nobody.
- `StockReminderService.AskAsync` checks the stock again after it has saved. Without that, a restock at the same moment would leave the customer waiting for nothing.
- Don't guard it with the product's `RowVersion` instead: customers who ask at the same time would refuse each other.

### Prices

A basket holds an item's price for as long as it holds its stock. Calculate with `BasketItem.UnitPrice`, never with `BasketItem.Price` or `Product.Price`: it is the held price while the item is reserved, and the product's price otherwise. Products are taken off sale and never deleted. Lists for customers must filter on `IsOnSale`.

### Orders

- What was bought never changes. Only `Order.Ship` and `Order.Cancel` change an order. They exclude each other, and `RowVersion` lets only one of several requests succeed.
- `OrderService.CancelAsync` cancels, returns the stock and takes back the waiting discount in one save. A discount waits exactly if one purchase without a discount is left, and `CancellingTests` checks this for many sequences.
- Use `Order.UsedDiscount` to ask whether an order had a discount, never the prices: 5% of a few cents rounds to nothing.
- Leave out cancelled orders wherever sales or discounts are added up.
- `Address` is personal data. Events about orders carry only the ID, so that it gets into no event, log or trace.
- Orders from before the shop asked for an address have none, and count as shipped.
- `ordersToShip` is the only place that shows other customers' orders, and only to the admin.

### Accounts

ASP.NET Core Identity, in `Infrastructure/Identity`. An `Account` belongs to one `Customer`, and the domain knows only the customer.

- The customer's ID comes only from `User.GetCustomerId()`, which reads the sign-in cookie. Never take it from a request.
- Services get that ID and throw `NotFoundException` for someone else's basket or order, with the same message as for an unknown one.
- Controllers for customers' own data need `[Authorize]`. GraphQL has no such attribute: a field that calls `GetCustomerId()` gives the error `NOT_SIGNED_IN` by itself, and one for the admin calls `RequireAdmin()`.
- `[Authorize(Roles = Roles.Admin)]` is for managing the shop. `AdminSetup` creates the admin at startup from `Admin:Email` and `Admin:Password`, which only `compose.yaml` and `infra` set. Never make an admin of an existing account: anyone can register an email that isn't theirs.
- `AccountService.RegisterAsync` saves the account, the customer and its events in the one save inside `UserManager.CreateAsync`.
- `ShopDbContext` also stores the keys that protect the cookie. Without them, every new API container would sign everyone out.

### Email

An email is a row in `Emails`, saved with the change it belongs to. `EmailBackgroundService` runs `EmailSender`, which sends it and deletes the row. Never send one directly from a request or a consumer: the email server may be down.

- `StockReminderEmails` writes the ones about products that are back, only to confirmed addresses. The title is only in the body: a subject has room for 200 characters.
- `OrderEmails` writes one for every order and another when it is shipped or cancelled, and only to a confirmed address. It must show the same number, items, discount and total as the page with the orders.
- `AccountEmails` writes the emails with links. `TakeTurnAsync` allows one of each kind every five minutes, also for requests at the same time. Only it may change `ConfirmationWrittenAt` and `PasswordResetWrittenAt`, and `SaveChanges` ignores them, because Identity always saves the whole account.
- Links use `Email:ShopUrl`, never the host of the request, and carry their token after a `#`, which no server sees.
- Emails to an unconfirmed address must not contain anything that a visitor typed, such as the first name, and nothing private.
- Log neither addresses nor the answers of the email server, which repeat them.
- `/forgot-password` must answer the same whether the account exists or not.
- `EmailSender` moves `NextTryOn` before it sends. This keeps other copies of the API away, and is the wait if the server refuses the email.
- A confirmed email is never needed for shopping. Check `Account.EmailConfirmed` before sending anything about a purchase.

### Domain events: outbox and inbox

1. Entities raise events into `DomainEvents` (`IHasDomainEvents`).
2. `ShopDbContext.SaveChanges` moves them into `OutboxMessages`, in the same transaction as the change.
3. `OutboxBackgroundService` polls every second; `OutboxProcessor` publishes to RabbitMQ and deletes each sent row. Delivery is at least once.
4. Rebus delivers to consumers in the same app (queue `shop-events`). Consumers extend `IdempotentConsumer<TEvent>`, whose inbox records `(EventId, consumer class name)` in the same transaction as the handler's database changes, so repeats are skipped.

To add an event: derive from `DomainEvent`, raise it from the entity, add a consumer that extends `IdempotentConsumer<TEvent>`, and add a `bus.Subscribe<T>()` line in `EventBus`. Consumers are registered automatically, but subscriptions are not.

`EventBus` connects to RabbitMQ in the background, so the shop opens without it. Don't go back to Rebus's `AddRebus`: it holds up the start of the app, and stops it after a minute without RabbitMQ.

A background service must end without an error when the app stops, whatever exception it gets then: SQL Server sometimes answers a cancelled query with an ordinary one. `BackgroundServiceTests` checks this.

Pitfalls:

- Events carry whole entities as JSON, so entities must survive a System.Text.Json round trip. Properties with private setters that no constructor parameter covers need `[JsonInclude]`, or consumers silently read default values. `OutboxTests.Events_Should_KeepAllData_When_StoredAndReadBack` checks this for the basket and discount events; add new events there.
- EF Core sets an entity's ID when it is added to the context, not in the constructor. An event that copies the ID when it is raised, like `BasketCreatedEvent`, needs the constructor to set it (see `Basket` and `Order`).
- The outbox stores the event's full type name and the inbox stores the consumer's class name. Renaming or moving an event makes waiting messages unreadable, and renaming a consumer makes it treat old events as new.

### Health and request limits

- `/health` returns 503 only for what the shop can't sell without. Trouble with events or emails is `Degraded`, which is still 200. The `HEALTHCHECK` in `Shop/Dockerfile` reads it, and both stacks start the UI after it.
- `RequestLimits` has the limits: `[EnableRateLimiting(RequestLimits.SignIns)]` for endpoints that hash a password or send an email to anyone, and one for all requests of a customer or address. `UseRateLimiter` must stay after `UseAuthentication`, or customers would be limited by address.
- The address comes from nginx in `X-Forwarded-For`. `ASPNETCORE_FORWARDEDHEADERS_ENABLED` makes the API believe it and is set only in `compose.yaml` and `infra`.
- `ShopApiFactory` sets limits that the tests can't reach. `RequestLimitTests` starts its own app with low ones.

### Monitoring

`ShopMonitoring` sets up OpenTelemetry, only when `OTEL_EXPORTER_OTLP_ENDPOINT` is set, as both stacks do. The Aspire dashboard shows the result. The shop must never depend on it.

- Report no personal data: no emails, passwords, visitors' addresses or values of queries. `MonitoringTests` looks for them, also in the logs.
- A query that belongs to no request or event comes from a background job, and its trace is dropped. Otherwise the outbox, which asks every second, would bury the requests.
- `RabbitMqDomainEventDispatcher` starts a span because Rebus reports sending only inside another one.
- Our own spans and metrics use `ShopMonitoring.SourceName`.

### Errors

Throw `NotFoundException` (404) or `BusinessRuleException` (400) from the domain or services. `NotSignedInException` (401) comes from `GetCustomerId()`, and `NotAllowedException` (403) from `RequireAdmin()`. `ApiExceptionHandler` turns all of these, and `DbUpdateConcurrencyException` (409), into problem details. Any other exception is a 500. Controllers don't catch exceptions.

### GraphQL

`/graphql` (Hot Chocolate) only has queries. Don't add mutations: see "One request, one save" and the ADR.

- Return the records in `GraphQL/Views.cs`, never entities.
- Fields resolve in parallel, each with its own `ShopDbContext`. Take services as method parameters, not in the constructor of `Query`.
- Root fields are nullable, so one unknown ID doesn't null the whole response.
- Exceptions go through `GraphQLErrorFilter`, not `ApiExceptionHandler`.
- Hot Chocolate has its own service container. What its own parts need, such as the error filter's logger, must be passed on with `AddApplicationService<T>()`.

### UI

`web` is React, TypeScript, Vite and TanStack Query. All queries and changes are hooks in `web/src/shop.ts`, on top of `api.ts` (`query` for GraphQL, `change` for REST).

- After changing the GraphQL schema, update `web/schema.graphql` from `/graphql?sdl` (command in the README), or `Schema_Should_MatchTheCopyInTheWebProject` fails. `web/src/gql` is generated from it and not committed.
- Changes go through `useChange`, which runs them one at a time and then reloads everything on screen.
- Hooks for a customer's own data use `useMine`, which puts the email in the query key, so a customer never sees the last one's data. Pages that need a sign-in go inside `SignedInOnly` in `App.tsx`, and pages for the admin inside `AdminOnly` too.
- The browser calls `/backend/...`, which Vite (development) and nginx (compose) forward to the API without the prefix. The prefix keeps the UI's `/checkout` page apart from the API's `/checkout`.
- The admin's changes to products all go through `useChangeProduct`, so the "Manage" page has one result to show at a time.
- On the page with the products, only the last change shows its result, whether it was an item for the basket or a reminder (`last` in `ProductsPage`).
- Each `BasketLine` has its own `useChangeQuantity`, so that quick clicks add up and an error shows next to its item. It sends the new number, never a change.
- Pages behind an emailed link read it with `useEmailedLink` and act only after a click, because some email programs open links by themselves.
- An order changes only through `useChangeOrder`, one per page. `CancelOrder` in `orders.tsx` asks before it cancels, and says so if the waiting discount goes too.
- The checkout form keeps the typed address in `Checkout`, because the form is hidden while a purchase runs and must come back filled in.
- `afterDiscount` in `money.ts` must round like the stored order total.
- The colours are at the top of `styles.css`, each with a light and a dark value. `--accent` is only for things people can click.
- A product's background comes from its title (`tileOf` in `tile.ts`) and has navy on top in dark mode too. Show products with `ProductPicture`, so that they look the same everywhere.

### Terraform

`infra` describes the same stack as `compose.yaml`, using only the local Docker engine. Change both when a service, port or environment variable changes.

- Image rebuilds are triggered by a hash of the source files (`api_files` and `web_files` in `main.tf`). Files outside those patterns don't cause a rebuild.
- A replaced RabbitMQ container starts empty, and the API creates its exchange and queue only at startup. `replace_triggered_by` on the API covers this; without it, events stop arriving.
- Don't set `platform` on the SQL Server container. Docker reports it differently, so every apply would replace the container. The image sets it.

## Tests

The kind of test decides the database:

- Service and outbox tests use EF Core's in-memory provider, which has no transactions or row versions.
- `InboxTests` uses in-memory SQLite because it needs real transactions.
- `Shop.Tests/Api` runs the real app through `ShopApiFactory`, with SQL Server, RabbitMQ and Mailpit in Testcontainers. `ReadEmailsAsync` reads what really arrived. Test concurrency and event delivery here.

Assertions use AwesomeAssertions, and messaging uses Rebus. They replaced FluentAssertions and MassTransit for licensing reasons, so don't bring those back.
