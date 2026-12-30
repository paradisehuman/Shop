# Architecture Decision Record (ADR)

## Project: E-commerce System

### Context and Overview
This project implements an e-commerce system that handles product management, basket management, discount application, and order processing. The project follows **Domain-Driven Design (DDD)** principles to ensure scalability, maintainability, and separation of concerns. Several key design patterns have been employed to structure the business logic and interactions between entities.

### 1. Key Design Decisions

#### 1.1. Repository Pattern
**Decision**: 
- Implement the **Repository Pattern** to abstract the database operations for various entities such as `Product`, `Basket`, and `Discount`.

**Reasoning**:
- The **Repository Pattern** encapsulates data access logic and separates it from business logic, making the codebase easier to maintain and test.
- It hides the underlying database technology (EF Core, SQL, etc.) from the domain layer, promoting loose coupling.

**Impact**:
- Improves testability of services by allowing mocking of repositories.
- Allows easier switching of data access technologies in the future.

#### 1.2. Domain Event Pattern
**Decision**: 
- Utilize the **Domain Event Pattern** to decouple the domain logic from side effects, allowing for more modular and extensible code.

**Reasoning**:
- The **Domain Event Pattern** is used to trigger domain events such as `BasketCompletedEvent`, `DiscountAppliedEvent`, and `ProductStockUpdatedEvent` when significant changes occur in the system. This allows different parts of the system to react to domain changes without tightly coupling the code.
- The **Domain Event Pattern** enables the system to be easily extended by adding new event handlers without modifying existing domain logic.

**Impact**:
- Reduces code duplication and promotes cleaner separation of concerns.
- Allows for side effects like stock updates, notifications, and order creation to be handled separately from core domain logic.

#### 1.3. Dependency Injection Pattern
**Decision**: 
- Leverage the **Dependency Injection (DI) Pattern** for injecting services, repositories, and event handlers across the application.

**Reasoning**:
- Using **DI** promotes loose coupling between components, making the system more modular and testable. It also makes it easier to configure and swap dependencies (such as different repository implementations) without modifying the business logic.

**Impact**:
- Enhances the testability of the system by allowing mock dependencies in unit tests.
- Simplifies the configuration of event consumers, repositories, and services.

### 2. Architectural Patterns

#### 2.1. Domain-Driven Design (DDD)
**Decision**: 
- Use **Domain-Driven Design (DDD)** principles to model the business logic of the e-commerce system, focusing on entities such as `Product`, `Basket`, `Discount`, and `Order`.

**Reasoning**:
- DDD ensures that the domain logic is at the center of the design and helps align the software architecture with the business needs. It facilitates better communication between developers and business stakeholders.

**Impact**:
- Promotes a deep understanding of the domain and models complex business rules effectively.
- Ensures the code remains flexible and extensible as new business requirements emerge.

### 3. Technologies and Frameworks

- **ASP.NET Core**: The primary framework used for building the web API.
- **Entity Framework Core (EF Core)**: Used for data persistence and managing the database with migrations.
- **Rebus**: Handles messaging for domain events and RabbitMQ integration. It replaced MassTransit, which needs a commercial license from version 9.
- **Transactional outbox**: Events are saved in the same database transaction as the change that raised them, and a background service sends them to RabbitMQ. Events are not lost when RabbitMQ is down, but one can be delivered twice, so consumers use an inbox.
- **Inbox**: Each consumer records the ID of every event it handles, in the same transaction as its own database changes. A repeated event is found there and skipped. Effects outside the database are not covered by that transaction, so a consumer saves an email there instead of sending it.
- **Email**: An email is saved in the database, and a background job sends it with MailKit. Sending it during the request would make the page wait for the email server, and lose the email if that fails. Sending it from an event consumer would lose it too: Rebus tries five times within a moment and then puts the event into an error queue that nothing reads. The saved email contains its link until it is sent, so whoever can read the database could use it, but they could forge a sign-in as well. An email can arrive twice if the app stops right after sending it. Shopping works before an email is confirmed, because an extra step before the first purchase would cost customers. The confirmation is written by the consumer of `CustomerCreatedEvent`, so registering stays one save, and it arrives late if RabbitMQ is down. In the same way, the consumer of `OrderCreatedEvent` writes the email about an order, so checkout never waits for it. The event carries only the ID, because what was bought never changes and an order is never deleted. This also keeps the address out of RabbitMQ.
- **Optimistic concurrency**: Products, baskets, discounts, orders and payments have a `rowversion` column, and each operation is saved in one transaction. When two requests change the same row, the second save fails and the API returns 409. This avoids holding locks, at the cost of an occasional retry for very popular products.
- **Working without RabbitMQ**: The API connects to RabbitMQ in the background, for as long as it takes, and events wait in the outbox. Restarting the API until RabbitMQ is back would need no code of our own, but the shop would be closed meanwhile. For the same reason, the health check reports waiting events without calling the API unhealthy.
- **Request limits**: The API limits sign-ins and registrations for each address, because each one hashes a password and costs much more than other requests, and all requests for each customer. nginx could refuse them earlier, but it knows only addresses, and customers who share one would share a limit. The API counts in memory, so with several API containers, each would count on its own.
- **Monitoring with OpenTelemetry**: The API reports traces, metrics and logs in a format that many tools understand, and the Aspire dashboard shows them. It is one container without any configuration of its own, but it keeps everything in memory and sends no alerts. Prometheus and Grafana can do that, but are two more services with dashboards to maintain, and show no single requests. Because of the common format, they can take over later without a change to the code.
- **Expiring reservations**: A basket takes its stock when an item is added, so two customers can't both get the last one. A background job returns the stock of baskets that have been inactive for too long, and the items stay in the basket. Checkout takes the stock again, in the same save as the purchase. Opening the basket does not, because an open or refreshed page could then keep holding stock. The cost is that an item can sell out while a returning customer is looking at it.
- **Held prices**: While a basket holds the stock of an item, it also holds its price. After that, the item follows the product's price until checkout reserves it again. Applying new prices at once would be simpler, but a price could change while a customer is shopping. Holding them until the purchase would let someone buy an old basket at an old price. The UI sends the total on screen with the checkout, and the API refuses if it has changed.
- **Cleanup**: Every hour, the app deletes baskets that have not changed for 90 days, and what the inbox knows about events from more than 30 days ago. Orders hold everything about a purchase, so bought baskets can go too. It deletes directly in the database, because nothing has to react to it, and loading each basket first would be slower. A scheduled job outside the app would be one more service to run in both stacks. The cost is that an event which is repeated after more than 30 days would be handled again.
- **Shipping without a carrier**: The admin marks an order as shipped, and that is all the shop knows. "Delivered" and tracking numbers need a connection to a carrier. The address is copied into each order and not kept with the customer, so an old order still says where it went, and the next checkout suggests the last one.
- **Cancelling and discounts**: Every purchase gives 5% off the next one, so cancelling must take that back, or people could buy and cancel just to get it. If the cancelled order used a discount itself, the customer keeps the waiting one in its place. This way nothing has to change in later orders, whose prices stay as they were paid.
- **Emails about products that are back**: The product raises an event when customers can buy it again, and its consumer writes the emails. A background job that looks for such products every minute could not miss a way back into stock, but it would be slower and ask the database even when nobody waits. Everyone who waits gets the email. Writing only to as many customers as there are items would leave the others waiting if those don't buy. A customer could ask at the very moment of a restock and miss its emails, so the stock is checked again after the request is saved.
- **Our own payment provider**: A small app of our own stands in for a payment provider, in its own container. It needs no account, works offline, and tests can stop it or make it slow. It proves nothing about how a real provider behaves. Stripe's test mode would, but everyone who runs the project would need an account. Its ready-made fake keeps nothing between requests. The shop reaches the provider through one interface, so a real one needs one new class.
- **The order comes after the payment**: Checkout locks the basket, and the order is created once it is paid. So every new order is a paid one, and shipping, emails and totals stay as they were. An order that waits for its payment is common in real shops, but unpaid ones would hold stock, need cleaning up and have to be left out of every list and total. The cost is that a basket can't be changed while its customer pays, and that every client of the API has to follow the payment link.
- **Asking the provider**: The provider's message, the returning customer and a background job all do the same: ask the provider, and act on its answer. The message alone is not believed, so it needs no signature, and a lost one does no harm. The shop saves a payment before it asks for its page. Otherwise, a customer could pay for something that the shop knows nothing about. If the shop can't reach the provider, it keeps the basket locked, because the customer may have paid.
- **Money that goes back**: If a payment can't become an order, or a paid order is cancelled, the shop saves that the money has to go back, and a background job asks the provider until it has done it. The provider gives it back only once, however often it is asked. Calling the provider while the customer cancels would be faster, but then nobody could cancel while it is down, and the money could go back for an order that was not cancelled after all. For a new payment, a broken rule leads to this, and an ordinary failure, such as a database that is down, never does.
- **Returns**: The money goes back when the parcel arrives. Sending it as soon as a return is registered would be faster for customers, but the shop would pay for parcels that never come. A return is part of its order, because only the order knows what was bought, what was paid and what else came back. The cost is that every change of a return also writes the row of the order, so that two requests can't return the same item. The amount is the paid share of everything that has arrived, minus what earlier returns gave. Rounding each return by itself could add up to a cent more or less than was paid. The payment stays completed, and each return has its own refund, whose ID keeps the provider from paying twice.
- **Off sale instead of deleted**: Baskets refer to their products, so a product is hidden and never deleted. Orders have their own copy of the title and price.
- **ASP.NET Core Identity**: Stores accounts and hashed passwords in the shop's own database, so registering saves the account and its customer together. Signing in sets a cookie that page scripts can't read and other sites can't send. It carries the customer's ID, so no request says which customer it is for, and someone else's basket or order looks like an unknown one. The keys that protect the cookie are in the database too, so sign-ins survive a new API container. They are not encrypted there, so whoever can read the database could forge a sign-in. Five wrong passwords block an account for five minutes, which also lets someone block a customer whose email they know. That customer can choose a new password by email, which unblocks the account at once. Each sign-in is checked against the database every minute and not only every 30, which costs a query but lets a new password sign out other devices soon. A separate login server, such as Keycloak, would be one more service to run in both stacks. Tokens kept in the browser would be readable by page scripts.
- **Admin**: One admin is enough for this shop, so an account is an admin or not, and there are no other roles. The API creates the admin at startup from its settings, which only the local stacks fill in, so the app has no built-in password. There is no endpoint that creates an admin. If a customer already has the admin's email, the API logs a warning and leaves the account alone, because anyone can register an email that isn't theirs. The sign-in cookie carries the role and is checked against the database every minute, so an admin who is removed there can act for up to that long.
- **GraphQL (Hot Chocolate)**: Used for reading only, so a client can load exactly the data a screen needs in one request. Changes stay in the REST endpoints, because each use case must be one save. A GraphQL request can contain several mutations, and if they shared a `DbContext`, one save could store what a failed mutation left behind. The cost is that a client uses two API styles. Hot Chocolate is MIT-licensed, but it includes the Nitro editor, which is free to use and not open source. GraphQL.NET is fully MIT but needs more code for the same result.
- **React UI**: A small single-page app that reads through GraphQL and makes changes through REST. After each change it reloads what is on screen, so it never has to work out stock or basket contents itself. It uses TanStack Query, which works with both API styles, while Apollo Client is built around GraphQL. nginx serves the app and forwards `/backend` to the API, so the browser sees one origin and the API needs no CORS.
- **Terraform**: `infra` runs the same stack as `compose.yaml` through Terraform's Docker provider, as practice in infrastructure as code. Docker Compose stays the main way to run the project, because it is simpler for local use, so a change to the stack has to be made in both places. There is no cloud deployment. Terraform is free to use here, but since version 1.6 its license is not open source.
- **RabbitMQ**: Used for event-driven communication between different parts of the system, particularly for domain events.

### 4. Key Modules and Components

#### 4.1. Product Module
- **Responsibilities**: Manage product catalog, stock levels, and pricing.
- **Key Entities**: `Product`
- **Key Patterns**: Repository Pattern, Domain Event Pattern

#### 4.2. Basket Module
- **Responsibilities**: Manage customer shopping baskets, handle adding/removing items, apply discounts.
- **Key Entities**: `Basket`, `BasketItem`
- **Key Patterns**: Repository Pattern, Domain Event Pattern

#### 4.3. Discount Module
- **Responsibilities**: Apply and manage customer-specific discounts, track discount usage, and handle discount rules (e.g., 5% off next purchase).
- **Key Entities**: `Discount`
- **Key Patterns**: Repository Pattern, Domain Event Pattern

#### 4.4. Order Module
- **Responsibilities**: Process orders, create order records from baskets, and handle stock updates, and take items back.
- **Key Entities**: `Order`, `OrderReturn`
- **Key Patterns**: Repository Pattern, Domain Event Pattern

#### 4.5. Payment Module
- **Responsibilities**: Start payments at the provider, find out how they ended, create the order, or send the money back.
- **Key Entities**: `Payment`
- **Key Patterns**: Repository Pattern, Domain Event Pattern

### 5. Future Considerations

#### 5.1. Eventual Consistency
In the future, the system might benefit from **eventual consistency** using messaging to ensure that changes propagate across different microservices or external systems without requiring immediate consistency.

#### 5.2. CQRS Pattern
As the system grows, consider implementing the **Command Query Responsibility Segregation (CQRS)** pattern to separate the read and write concerns, especially for complex querying and reporting needs.

### 6. Conclusion
This document outlines the key design decisions made for this e-commerce system and explains the reasoning behind each choice. The use of well-known design patterns such as **Repository**, **Domain Events**, and **Dependency Injection** ensures that the system is modular, scalable, and maintainable over time.

---

### Author: Ahmad Khojasteh
### Date: 10-22-2024
