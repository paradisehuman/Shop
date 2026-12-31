# Basketry

[![CI](https://github.com/paradisehuman/basketry/actions/workflows/ci.yml/badge.svg?branch=main)](https://github.com/paradisehuman/basketry/actions/workflows/ci.yml)
![.NET 11](https://img.shields.io/badge/.NET-11-512BD4)

Basketry is an e-commerce backend built with ASP.NET Core and Domain-Driven Design, with a small React UI on top. It covers the path from product to purchase:

- **Products** have a price and a stock level. Adding an item to a basket reserves stock, and removing it returns the stock. Two customers can't both get the last item.
- **Customers** register with an email and password. They reach only their own baskets, orders and discounts. A link by email lets them choose a new password, and another one confirms their email. They can shop before that. After it, they also get an email with the items, the prices and the total of every order.
- **Sold-out products** have a button that asks for an email when they are back. Everyone who waits gets one, whether the admin added stock, a basket was abandoned, an order was cancelled or one was returned. It needs a confirmed email.
- **The admin** adds, edits and restocks products, takes them off sale, and sees the total of all discounts. The admin also sees which orders to send, with their addresses, and marks them as shipped or cancels them, and which returns to expect.
- **Baskets** belong to a customer and are locked once purchased. After 30 minutes without changes, a basket's stock goes back on sale. Its items stay, and checkout reserves them again if there is enough stock. A basket holds the price of an item for as long as it holds the stock, so a price change never surprises a customer who is shopping. Taking fewer keeps that price, and adding more moves the whole item to today's price. A basket is deleted 90 days after its last change; orders stay.
- **Checkout** asks for the address and leads to a payment page. Once the payment is made, the shop saves the order and gives the customer 5% off their next purchase. Each discount works once. The order also comes if the customer closes the browser after paying. If it can't be created, the money goes back by itself. The payment page is only a stand-in: no real money moves.
- **While paying**, the basket is locked and keeps its stock and prices. The page works for 15 minutes. The customer can continue later, or stop and change the basket.
- **Orders** are being prepared until the admin marks them as shipped, which can't be undone. Until then, the customer or the admin can cancel them. This puts the items back into stock, sends the full payment back, and takes back the 5% off the next purchase if the order gave it. The customer sees all this with their orders, and gets an email if their address is confirmed.
- **Returns:** a customer can send items of a shipped order back, and has 30 days after shipping to say so. When the parcel arrives, the admin says how many items can be sold again. Those go back into stock, and the customer gets back what they paid for all of them. An order can have several returns. Once everything is back, the 5% off the next purchase goes too, if the order gave it.
- **Domain events**, such as `BasketCompletedEvent`, are saved with the change that caused them, then sent to RabbitMQ and handled by Rebus consumers. If RabbitMQ is down, they wait and are sent later. If one arrives twice, it is handled once.

## Run it

You only need [Docker](https://docs.docker.com/get-docker/):

```bash
docker compose up --build
```

This starts the UI, the API, SQL Server, RabbitMQ, a page that catches the shop's emails, a stand-in for a payment provider and a monitoring dashboard, and creates the database. When the API is up, open:

| What | Where |
| --- | --- |
| Shop UI | http://localhost:3000 |
| Swagger UI | http://localhost:8080/swagger |
| GraphQL editor | http://localhost:8080/graphql |
| RabbitMQ management | http://localhost:15672 (`guest` / `guest`) |
| Emails from the shop | http://localhost:8025 |
| Test payment page | http://localhost:8090, opened by the checkout |
| Monitoring | http://localhost:18888/login?t=local-dashboard |

The shop is empty at first. Sign in as the admin, with `admin@example.com` and `AdminPass@word`, and the UI offers to add sample products. The admin's "Manage" page adds, edits and restocks products and takes them off sale. To choose another password, set `ADMIN_PASSWORD` before the first start. The API uses it only when it creates the admin.

If a port is taken, set `WEB_PORT`, `SHOP_PORT`, `RABBITMQ_UI_PORT`, `MAIL_PORT`, `PAYMENT_PORT` or `DASHBOARD_PORT`. How long a basket keeps its stock, and how often the app checks, are set under `BasketReservation` in [`appsettings.json`](Shop/appsettings.json). When old baskets are deleted is set there under `Cleanup`. The passwords, the dashboard's token and the key for payments (`PAYMENT_KEY`) are defaults for local development only. The containers restart by themselves, also after the computer restarts, until `docker compose down` stops everything. Adding `-v` also deletes the database and the payments.

To see a complete purchase, leave the stack running and use a second terminal:

```bash
./scripts/smoke-test.sh
```

It creates a product as the admin, checks that nobody else can, registers two customers, buys twice and pays like a customer, checks that the customers can't see each other's orders, and checks that the second purchase is 5% cheaper. It confirms an email and chooses a new password with the links from the emails. It changes a price while the product is in a basket and checks that the basket keeps the old one, also after taking fewer. It also sends 15 requests at once for the last item in stock and checks that only one gets it. It checks that an order comes without returning to the shop after paying, that 15 checkouts at once give one payment and one order, and that the basket can still be changed while the payment provider is stopped. It then stops RabbitMQ briefly, buys again, sends each waiting event twice, and checks that the purchase event is handled exactly once after RabbitMQ is back, and that the customer gets one email about the order. It ships that order as the admin and checks that another email arrives, then cancels one more order and checks the stock, the discount, the refund and the email. It also returns the shipped order, and checks the same. While RabbitMQ is down, it also restocks a product that a customer waits for, and checks that one email about it arrives. At the end, it checks that the monitoring dashboard shows a request.

### With Terraform

`infra` describes the same stack for [Terraform](https://developer.hashicorp.com/terraform/install). It uses the Docker provider, so everything runs on your machine and needs no cloud account. Docker Compose is the simpler way to run the project; this version is here to practise infrastructure as code.

Stop the Compose stack first, because both use the same ports. Then:

```bash
cd infra
terraform init
terraform apply
```

`terraform apply` shows what it will create and asks before doing it. After a code change, run it again to rebuild and replace only what changed. It has its own database, separate from the Compose one. `terraform destroy` removes everything it created, including that database.

The admin is the same as with Docker Compose. To use other ports, pass them as variables, for example `terraform apply -var web_port=3001`. The others are in [`variables.tf`](infra/variables.tf). Terraform keeps its state, including the passwords, in plain text in `infra/terraform.tfstate`, which Git ignores.

To run the smoke test against this stack, use `CONTAINER_PREFIX=shop-tf- ./scripts/smoke-test.sh` from the main folder.

## Architecture

```mermaid
flowchart LR
    Browser([Browser]) --> Web["React UI<br/>served by nginx"]
    Web -->|"REST: changes"| Controllers
    Web -->|"GraphQL: reads"| GraphQL
    Client([Other clients]) -->|"REST: changes and simple reads"| Controllers
    Client -->|"GraphQL: reads"| GraphQL

    subgraph API["Shop API (ASP.NET Core, .NET 11)"]
        GraphQL["GraphQL queries"] --> Services
        Controllers --> Services["Application services<br/>Account, Basket, Checkout,<br/>Payment, Purchase, Order,<br/>Product, Discount, Stock reminder"]
        Services --> Domain["Domain<br/>Aggregates, value objects,<br/>domain events"]
        Services --> Repositories["Repositories<br/>EF Core"]
        Outbox["Outbox<br/>background service"]
        Consumers["Rebus<br/>consumers"]
        Inbox["Inbox<br/>skips repeats"]
        Consumers --> Inbox
    end

    GraphQL -->|product queries| SQL
    Repositories -->|"changes and events,<br/>one transaction"| SQL[(SQL Server)]
    SQL -->|waiting events| Outbox
    Outbox -->|publish| MQ[[RabbitMQ]]
    MQ -->|consume| Consumers
    Services -->|"start, ask, give back"| Payments["Test payment<br/>provider"]
    Payments -->|"this one was paid"| Controllers
    Browser -->|pay| Payments
```

The code keeps the project's earlier name, `Shop`.

| Folder | Contents |
| --- | --- |
| `Shop/Controllers` | REST endpoints |
| `Shop/GraphQL` | GraphQL queries and the types they return |
| `Shop/Application` | Services that coordinate each use case |
| `Shop/Domain` | Entities, value objects, events and repository interfaces |
| `Shop/Infrastructure` | EF Core, migrations, repositories, accounts, email, the outbox, the inbox, RabbitMQ, payments, health checks, request limits and monitoring |
| `fake-payments` | The stand-in for a payment provider, an app of its own |
| `Shop.Tests` | Unit, integration and API tests |
| `web` | The React UI |
| `infra` | The same stack as Docker Compose, in Terraform |

The reasons behind the design are in the [architecture decision record](docs/adr/adr.md).

## Running it

`GET /health` tells how the API is doing. It needs no sign-in:

```json
{ "status": "Healthy", "checks": { "database": "Healthy", "events": "Healthy", "email": "Healthy", "payment": "Healthy" } }
```

- **Database:** if the API can't reach it, the status is `Unhealthy` and the status code is `503`.
- **Events:** if one has waited for more than a minute, the status is `Degraded`, still with `200`. This usually means that RabbitMQ is down. The shop goes on selling, and the events are sent later.
- **Email:** if one should have been sent more than five minutes ago, the status is `Degraded` too. This usually means that the email server is down.
- **Payment:** if the payment provider doesn't answer or refuses the key, the status is `Degraded` too. So it is if the time of a payment was over more than five minutes ago and the shop still doesn't know how it ended, or if money has waited that long to go back, also for a return. Without the provider, customers can't buy, but everything else works.

The API starts without RabbitMQ and keeps trying to connect. Without the database it can't start, so Docker restarts it until it can.

One address can sign in, register or ask for a new password 20 times a minute, and one customer can make 600 requests a minute. Visitors share the 600 with everyone at their address. Above that, the API returns `429`, with the seconds to wait in the `Retry-After` header. The numbers are under `RequestLimits` in [`appsettings.json`](Shop/appsettings.json).

nginx tells the API the address of a visitor. The API believes it because `ASPNETCORE_FORWARDEDHEADERS_ENABLED` is set in both stacks, so the API's own port must not be reachable from the internet. Otherwise, a visitor could make up addresses and avoid the limit.

### Payments

`fake-payments` stands in for a payment provider, so nobody needs an account and no real money moves. Its page has no fields for a card. It keeps its payments in a volume, or in the folder `data` without Docker, and learns nothing about the customer.

The shop creates an order only after asking the provider whether the payment was made. It asks when the customer comes back, when the provider sends a message, and when the time for paying is over. If the provider doesn't answer then, the shop keeps the basket locked and asks again.

Cancelling a paid order and receiving a return work while the provider is down too. The money usually goes back within a few seconds. If the provider doesn't answer, the shop tries again after a minute, and then less and less often, but at least once an hour.

To run the API with `dotnet run`, start the provider too:

```bash
dotnet run --project fake-payments
```

The settings are under `Payment` in [`appsettings.json`](Shop/appsettings.json):

| Setting | Meaning |
| --- | --- |
| `Url` | Where the API reaches the provider |
| `Key` | Shows the provider that a request is from the shop. The same as `Key` of the provider |
| `NotifyUrl` | Where the provider reaches the API, to say that a payment was made |
| `TimeLimit` | How long a payment page works |
| `CheckInterval`, `RetryInterval` | How often to look for payments whose time is over and money that has to go back, and how often while the provider doesn't answer |

### Returns

Customers send their parcels to the address under `Returns:Address` in [`appsettings.json`](Shop/appsettings.json). The page with the orders and the email about a return show it. The default is only an example.

### Email

The shop saves each email in its database, and a background job sends it. If the email server is down, the emails wait and are sent later. After a day the job gives up, because the links in them work for one day. A customer gets at most one email with a link of each kind every five minutes.

Every order gets its own email, and another one when it is shipped or cancelled, but only if the customer has confirmed their address. Otherwise, a typo would show the purchase to a stranger. Orders from before that get no email later. A return also gets two: where to send it, and that it has arrived. If a payment gives no order, a customer with a confirmed address gets an email that the money is on its way back.

A customer who waits for a sold-out product gets one email when it is back, and can then ask again. It keeps nothing for them: everyone who waits gets the email, even if only one item is back. If the product is sold out again before the emails are written, they all go on waiting.

In both stacks, [Mailpit](https://mailpit.axllent.org) catches all emails and shows them on http://localhost:8025, so nothing reaches real people. It keeps them in memory only. To send real emails, change the settings under `Email`:

| Setting | Meaning |
| --- | --- |
| `Host`, `Port` | The email server |
| `UserName`, `Password` | Only for a server that needs them. The connection must be encrypted then. |
| `From` | The sender of every email |
| `ShopUrl` | The address of the UI, for the links in emails |

### Monitoring

The [Aspire dashboard](https://aspire.dev/dashboard/overview/) on http://localhost:18888 shows what the API is doing. Its token is `local-dashboard`; set `DASHBOARD_TOKEN` to change it.

- **Traces:** each request with its queries and how long they took. Requests to GraphQL have the name of their query, such as `POST /graphql Products`. Each event has a trace too, from sending to its consumers.
- **Metrics:** how many requests and queries there are, how long they take, how many fail, and more. `shop.events.waiting` is the number of events that are not sent yet; it grows while RabbitMQ is down.
- **Structured logs:** the same logs as in the container, linked to their request.

It leaves out health checks and the queries of background jobs, which would bury everything else, and personal data: no emails, passwords, addresses or values of queries.

The dashboard keeps everything in memory, up to a limit, and starts empty after a restart. The shop works without it. The API uses [OpenTelemetry](https://opentelemetry.io), so another tool can take its place: set its address in `OTEL_EXPORTER_OTLP_ENDPOINT`. Without that setting, for example with `dotnet run`, the API reports nothing.

## API

`POST` and `PUT` take a JSON body. `GET` and `DELETE` take query parameters, unless shown in the path. Creating a product, basket or return gives its ID, for example `{"id":"..."}`, and registering returns the customer's ID.

| Method | Path | Fields or parameters |
| --- | --- | --- |
| `POST` | `/api/Product` (admin only) | `picture`, `title`, `description`, `price`, `stock` |
| `PUT` | `/api/Product/{id}` (admin only) | `picture`, `title`, `description`, `price` |
| `POST` | `/api/Product/{id}/change-stock` (admin only) | `change`: how many to add, or to remove if it is negative |
| `PUT` | `/api/Product/{id}/on-sale` (admin only) | `isOnSale` |
| `PUT` | `/api/Product/{id}/reminder`: an email when the product is back | none |
| `DELETE` | `/api/Product/{id}/reminder` | none |
| `POST` | `/api/Account/register` | `firstName`, `email`, `password` |
| `POST` | `/api/Account/login` | `email`, `password` |
| `POST` | `/api/Account/logout` | none |
| `POST` | `/api/Account/send-confirmation` | none |
| `POST` | `/api/Account/confirm-email` | `accountId`, `token`, both from the emailed link |
| `POST` | `/api/Account/forgot-password` | `email` |
| `POST` | `/api/Account/reset-password` | `accountId`, `token`, both from the emailed link, and `password` |
| `POST` | `/api/Basket` | none |
| `PUT` | `/api/Basket` | `basketId`, `productId`, `quantity` to add |
| `PUT` | `/api/Basket/{basketId}/items/{productId}` | `quantity`, the new number |
| `DELETE` | `/api/Basket` | `basketId`, `productId` |
| `GET` | `/api/Basket/get-basket-total-price` | `basketId` |
| `GET` | `/api/Basket/get-all-discounted-prices` (admin only) | none |
| `POST` | `/checkout` | `basketId`, `address` with `name`, `street`, `postalCode`, `city` and `country`, and optionally `expectedTotal` |
| `POST` | `/api/Payment/{id}/check`: asks how the payment ended | none |
| `POST` | `/api/Payment/{id}/stop`: ends it, unless it was paid | none |
| `GET` | `/api/Order` | none |
| `GET` | `/api/Order/{id}` | none |
| `POST` | `/api/Order/{id}/ship` (admin only) | none |
| `POST` | `/api/Order/{id}/cancel` | none |
| `POST` | `/api/Order/{id}/returns`: will send items back | `items`, each with `productId` and `quantity` |
| `POST` | `/api/Order/{id}/returns/{returnId}/withdraw`: keeps them | none |
| `POST` | `/api/Order/{id}/returns/{returnId}/arrive` (admin only) | `sellable`, how many go back into stock, each with `productId` and `quantity` |
| `POST` | `/api/Order/{id}/returns/{returnId}/close` (admin only): the parcel never came | none |

Registering and signing in set a cookie, which browsers send by themselves. With `curl`, use `-c cookies.txt` to keep it and `-b cookies.txt` to send it. Everything except registering, signing in and out, the emailed links and reading products needs it and returns `401` without it. The admin endpoints return `403` to customers. Asking for a new password always succeeds, so it doesn't tell whether an email has an account. A new password signs out the other devices within a minute. Registering always creates a customer. The API creates the admin at startup from the settings `Admin:Email` and `Admin:Password`, and has no admin without them.

Checkout returns the address of the payment page, for example `{"paymentUrl":"http://localhost:8090/pay/..."}`. The last part is the ID of the payment. The order exists once the customer has paid there and the shop knows it. If the total is zero, `paymentUrl` is `null` and the order is already there. Checking out the same basket again continues the same payment. `check` and `stop` return the `status`: `open`, `notPaid`, `completed`, `returning` or `returned`, where the last two are about money that goes back. `/api/Payment/{id}/notify` is for the provider. It needs no sign-in, because the shop believes only what it then asks the provider itself.

With `expectedTotal`, checkout buys nothing and returns `400` if the total is different, for example because a price has changed. The UI sends the total that is on screen.

Unknown IDs return `404`, and so do the IDs of someone else's basket, payment or order. Invalid values and broken rules, such as buying more than is in stock, return `400`. If two requests change the same product, basket, payment or order at once, one succeeds and the other gets `409` and can try again. If the payment provider doesn't answer, checkout and `stop` return `503`. All of these use the standard [problem details](https://www.rfc-editor.org/rfc/rfc9457) format.

### GraphQL

`/graphql` is for reading only: products, baskets, orders and the account. All changes go through the REST endpoints above.

| Query | Returns |
| --- | --- |
| `products(first, after)` | Products on sale by title, up to 50 per page |
| `product(id)` | One product with its price and stock |
| `allProducts(first, after)` | For the admin: every product, on sale or not |
| `discountTotal` | For the admin: the total of all discounts, without cancelled orders and returned items |
| `ordersToShip(first, after)` | For the admin: the orders that still have to be sent, oldest first |
| `returnsToReceive(first, after)` | For the admin: the returns whose parcel has not arrived, oldest first |
| `returnAddress` | Where customers send their returns |
| `me` | The signed-in customer's first name and email, whether the email is confirmed and whether they are an admin, or null |
| `openBasket` | The basket the customer is filling or paying for, or null |
| `basket(id)` | A basket with its items, discount and total |
| `order(id)` | One order with its returns |
| `orders` | The customer's orders, newest first |
| `payment(id)` | One payment with its status and amount, and whether it became an order |
| `openPayment` | The payment that the customer has not finished, or null |
| `returnedPayments` | Payments of the last 30 days that gave no order, so that their money went back or is on its way |
| `stockReminders` | The IDs of the products that the customer gets an email about when they are back |
| `activeDiscount` | The discount the customer's next checkout will use, if any |

For example, one request can load a page of products and a basket:

```graphql
query {
  products(first: 10) {
    nodes { id title price stock }
    pageInfo { hasNextPage endCursor }
  }
  openBasket {
    totalPrice
    items { quantity product { title } }
  }
}
```

All fields except `products`, `product`, `returnAddress` and `me` need a sign-in, and give an error with the code `NOT_SIGNED_IN` without one. The admin fields give customers the code `NOT_ALLOWED`. An unknown ID gives that field an error with the code `NOT_FOUND`, and the other fields still return their data. The schema can be downloaded from `/graphql?sdl`.

## UI

The UI in `web` has screens for products, the basket, checkout, returning from the payment page, orders, signing in, confirming an email and choosing a new password. The admin also has one for managing products, one for the orders to ship and one for the returns to receive. Visitors can look at the products. When they add one to the basket, they sign in or register first, and the product is then added. It is built with React, TypeScript, Vite and TanStack Query. It reads through GraphQL and makes changes through REST.

To work on it, install [Node.js 26](https://nodejs.org), keep the Docker Compose stack running for the API, and stop its `web` container to free port 3000:

```bash
docker compose stop web
cd web
npm install
npm run dev
```

The TypeScript types are generated from `web/schema.graphql`, so a query that doesn't fit the schema fails the build. An API test fails if that file no longer matches the API. After changing the GraphQL schema, rebuild the stack and update the file:

```bash
curl -f "http://localhost:8080/graphql?sdl" -o web/schema.graphql
```

## Tests

With the [.NET 11 SDK](https://dotnet.microsoft.com/download/dotnet/11.0) installed and Docker running:

```bash
dotnet test
```

- **Unit tests** cover the domain rules for prices, stock, baskets and discounts.
- **Integration tests** run the services and repositories together on EF Core's in-memory database, including the discount on a second purchase.
- **API tests** start the real app and the test payment provider and call their endpoints, with SQL Server, RabbitMQ and an email server in temporary containers ([Testcontainers](https://dotnet.testcontainers.org/)). They cover purchases, payments that end in every way, GraphQL queries, error responses, simultaneous requests, request limits, events, emails, monitoring, the background jobs, and what works while the database, RabbitMQ or the payment provider is down.
- **UI tests** (`npm test` in `web`) go through the screens with a stand-in for the API.
- **The smoke test** (`scripts/smoke-test.sh`) is run separately, against the Docker Compose stack.

To run only the tests that don't need Docker, use `dotnet test --filter "FullyQualifiedName!~Shop.Tests.Api"`.

[GitHub Actions](.github/workflows/ci.yml) runs all of them on every pull request and every push to `main`.

## Current limitations

- Pictures can't be uploaded. A product has the address of its picture.
- Customers can't change their email address.
- Products have no page of their own, so the email about one that is back leads to the list of products.
- Payments are only a test.
- Orders can only be cancelled as a whole.
- A return arrives as a whole too. If something is missing, the admin closes it, and the customer registers what was really sent, with at least 14 more days for it. Damaged items are refunded in full.
- The shop doesn't know when an order is delivered, so the 30 days for returning it start when it is shipped. Orders from before the shop asked for an address count as shipped.
- Most event consumers only log what they receive.

## Tech stack

.NET 11, ASP.NET Core, ASP.NET Core Identity, Hot Chocolate (GraphQL), EF Core 11, SQL Server 2022, RabbitMQ, Rebus, MailKit, Mailpit, xUnit, Moq, AwesomeAssertions, Testcontainers, React, TypeScript, Vite, TanStack Query, Vitest, Docker Compose, Terraform and GitHub Actions.

## License

[MIT](LICENSE)

The GraphQL editor, Nitro, comes with Hot Chocolate and is under the [ChilliCream License](https://chillicream.com/licensing/chillicream-license). It is free to use but not open source.
