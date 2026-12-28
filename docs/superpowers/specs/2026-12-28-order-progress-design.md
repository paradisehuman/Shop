# Order progress

Approved on 2026-12-28, without payment.

## Why

An order is final the moment it is bought. The shop never asks where to send it, the admin can't see any orders, and nobody can cancel one.

## Design

Two pull requests: shipping, then cancelling.

### 1. Shipping

- **Address:** checkout asks for name, street, postal code, city and country, filled in from the last order. The order keeps its own copy, and the confirmation email shows it.
- **For the admin:** a page with the orders to send, the oldest first, with their items and address. A button marks an order as shipped. This can't be undone.
- **For the customer:** the Orders page shows "Preparing", or "Shipped" with the date. An email says when an order is shipped, if their email is confirmed.
- **Existing orders** have no address, so they count as shipped on the day they were bought. Nobody gets an email about them.
- **API:** `/checkout` needs an `address`.

### 2. Cancelling

- The customer or the admin can cancel until the order is shipped, after a second click to confirm. If one cancels while the other ships, only the first one succeeds.
- All items go back into stock, also for products that are off sale.
- Every purchase gives 5% off the next one. Cancelling an order that was bought without a discount takes the waiting discount back, or people could buy and cancel just to get it. If the order used a discount, the customer keeps the waiting one in its place.
- The order stays in the list as "Cancelled", no longer counts in the total of all discounts, and the customer gets an email.

## Not included

- **Payment.** Checkout goes on saying that it is a demo. Both parts work without it, and it can be added later.
- "Delivered" and tracking numbers. The shop has no connection to a carrier.
- Returns after shipping, and cancelling single items.

## Approaches

- **Without payment (chosen):** orders can be sent and cancelled without an account at a payment provider.
- **With a provider's test mode:** closer to a real shop, but it brings unpaid orders that hold stock, refunds, and an account that everyone who runs the project would need.
- **A "Paid" status without a payment:** easy, but it would say something that isn't true.
