# Back-in-stock emails

Approved on 2026-12-29.

## Why

A sold-out product is a dead end: the customer has to come back and look. Its stock often returns by itself, when a basket is abandoned or an order is cancelled, and nobody hears about it. It also gives the domain events more to do than writing a log line.

## Design

- **Asking:** a sold-out product has the button "Email me when it's back". After that it says "We'll email you when it's back", with a "Stop" button.
- **Signing in:** visitors sign in or register first, and their request is then saved, like an item they add to the basket.
- **Confirmed email:** asking needs one. Without it, the shop says so and saves nothing. This includes someone who has just registered: they confirm their email and ask again.
- **When:** a product is available if it is on sale and has stock. The emails are written when it becomes available, whatever the reason: the admin adds stock or puts it back on sale, a customer removes an item or takes fewer, a basket is released, or an order is cancelled.
- **Who:** everyone who is waiting, even if only one item is back. The email says that the item isn't reserved.
- **Once:** each request gives one email and is then deleted. Customers can ask again.
- **Sold out again:** if the product isn't available any more when the emails are written, everyone keeps waiting.
- **Link:** the email links to the list of products, because a product has no page of its own.

## Rules for building it

- `Product` raises the event, with only its ID, when it changes from not available to available. Stock therefore returns through `Product`, and never directly through `Stock`.
- The consumer writes the emails and deletes the requests in the transaction of the inbox, so a repeated event sends nothing twice.
- A request and a restock at the same moment must not miss each other. After a request is saved, the stock is read once more: if the product is back by then, the request is deleted and the customer is told. Checking the product's `RowVersion` instead would make customers who ask at the same time refuse each other.
- Asking twice is the same as asking once.
- The customer comes from the sign-in, and the event and the logs contain no email address.

## Not included

Product pages, asking from the basket page, showing the admin how many are waiting, and emails about lower prices.

## Approaches

- **An event (chosen):** emails go out within seconds, and the outbox and inbox already make sure that nothing is lost or sent twice. Every way back into stock has to raise the event.
- **A background job that looks every minute:** can't miss a way back into stock, but is slower, and asks the database even when nobody is waiting.

Who gets the email:

- **Everyone who is waiting (chosen):** simple and fair, but some will come too late.
- **Only as many as there are items:** if those customers don't buy, the others never hear about it.
